// MonRAG.Orchestrator/Services/PipelineService.cs
//
// FLUX CHAT  : Guardrail(input) → Embed → Retrieve → Rerank → LLM(Azure) → Guardrail(output)
// FLUX INGEST: Extract → Split → LateChunk(embed inclus) → [retour Qdrant via IngestionService]
//
// Tous les paramètres dynamiques (topK, topN, seuils, prompts, guardrails…)
// sont lus depuis PipelineConfigClient → MonRAG.Admin.

using Azure;
using Azure.AI.OpenAI;
using Microsoft.Extensions.Options;
using MonRAG.Shared.HttpClients;
using MonRAG.Shared.Models;
using OpenAI.Chat;
using System.ClientModel;
using System.Runtime.CompilerServices;
using OpenAIChatMessage = OpenAI.Chat.ChatMessage;

namespace MonRAG.Orchestrator.Services;

// ── Interfaces & événements ───────────────────────────────────────────────────

public interface ILowConfidenceNotifier
{
    Task NotifyAsync(LowConfidenceEvent evt, CancellationToken ct = default);
}

public record LowConfidenceEvent
{
    public required string Question { get; init; }
    public required string Collection { get; init; }
    public required double MaxScore { get; init; }
    public required double Threshold { get; init; }
    public int SourceCount { get; init; }
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string? Answer { get; init; }
    public string? ConversationId { get; init; }
    public string? ConversationUrl { get; init; }
}

// ── Résultats intermédiaires ──────────────────────────────────────────────────

/// <summary>Résultat de PrepareAsync : sources reranked + contexte LLM.</summary>
public record PrepareResult(
    List<RerankedDoc> Sources,
    string Context,
    string? Error);

/// <summary>Résultat d'IngestionPrepareAsync : chunks LateChunk prêts pour Qdrant.</summary>
public record IngestionPrepareResult(
    List<LateChunkResult> Chunks,
    string Filename,
    string? Error);

// ── GuardrailBlockedException ────────────────────────────────────────────────

public sealed class GuardrailBlockedException : Exception
{
    public string? Scanner { get; }
    public string Phase { get; }
    public GuardrailBlockedException(string phase, string? reason, string? scanner)
        : base($"[{phase}] Guardrail déclenché : {reason ?? "contenu non autorisé"}")
    {
        Phase = phase;
        Scanner = scanner;
    }
}

// ═════════════════════════════════════════════════════════════════════════════
// PipelineService
// ═════════════════════════════════════════════════════════════════════════════

public class PipelineService
{
    private readonly IntelAIClient _intel;
    private readonly AzureOpenAIClient _azureOpenAI;
    private readonly AzureOpenAIConfig _azureConfig;
    private readonly PipelineConfigClient _configClient;
    private readonly ILowConfidenceNotifier _notifier;
    private readonly ILogger<PipelineService> _logger;

    private static string CleanToken(string t) =>
        t.Normalize(System.Text.NormalizationForm.FormC);

    public PipelineService(
        IntelAIClient intel,
        IOptions<AzureOpenAIConfig> azureOptions,
        PipelineConfigClient configClient,
        ILowConfidenceNotifier notifier,
        ILogger<PipelineService> logger)
    {
        _intel = intel ?? throw new ArgumentNullException(nameof(intel));
        _azureConfig = azureOptions?.Value ?? throw new ArgumentNullException(nameof(azureOptions));
        _configClient = configClient ?? throw new ArgumentNullException(nameof(configClient));
        _notifier = notifier ?? throw new ArgumentNullException(nameof(notifier));
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_azureConfig.Endpoint) ||
            string.IsNullOrWhiteSpace(_azureConfig.ApiKey))
            throw new ArgumentException("Configuration AzureOpenAI incomplète.");

        _azureOpenAI = new AzureOpenAIClient(
            new Uri(_azureConfig.Endpoint),
            new ApiKeyCredential(_azureConfig.ApiKey));
    }

    // ═════════════════════════════════════════════════════════════════════════
    // FLUX CHAT — Phase 1 : Guardrail(in) → Embed → Retrieve → Rerank
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Exécute la phase de récupération du contexte RAG.
    /// Lève <see cref="GuardrailBlockedException"/> si l'input est bloqué.
    /// </summary>
    public async Task<PrepareResult> PrepareAsync(
        string question,
        string collection,
        CancellationToken ct,
        string? conversationId = null)
    {
        var cfg = await _configClient.GetAsync(ct);

        _logger.LogInformation(
            "📋 Config → topK={K} topN={N} scoreThr={S} temp={T} lowConf={LC}",
            cfg.RetrieverK, cfg.TopN, cfg.ScoreThreshold,
            cfg.Temperature, cfg.LowConfidenceThreshold);

        // ── Step 1 : Guardrail INPUT ──────────────────────────────────────────
        // Actif si au moins un scanner input est enabled dans Admin.
        if (cfg.InputGuardrailEnabled)
        {
            try
            {
                var guard = await _intel.CheckGuardrailAsync(
                    question,
                    "input",
                    cfg.InputGuardrailParams,   // ← params depuis Admin
                    ct);

                if (!guard.IsSafe)
                {
                    _logger.LogWarning(
                        "🛑 Guardrail INPUT bloqué — scanner={S} reason={R}",
                        guard.TriggeredScanner, guard.Reason);
                    throw new GuardrailBlockedException("input", guard.Reason, guard.TriggeredScanner);
                }
            }
            catch (GuardrailBlockedException) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Guardrail service inaccessible — mode permissif");
            }
        }

        // ── Step 2 : Embedding ────────────────────────────────────────────────
        List<float> embedding;
        try
        {
            embedding = await _intel.EmbedAsync(question, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Embedding (:6002) inaccessible");
            return new PrepareResult([], "", "Service d'embedding indisponible.");
        }

        // ── Step 3 : Retrieval ────────────────────────────────────────────────
        List<DocumentChunk> docs;
        try
        {
            docs = await _intel.RetrieveAsync(
                query: question,
                embedding: embedding,
                collection: collection,
                topK: cfg.RetrieverK,
                ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Retriever (:6003) inaccessible");
            return new PrepareResult([], "", "Service de recherche indisponible.");
        }

        if (docs.Count == 0)
            return new PrepareResult([], "", "Aucun document pertinent trouvé.");

        // Filtre par score Admin
        if (cfg.ScoreThreshold > 0)
            docs = docs.Where(d => d.Score >= cfg.ScoreThreshold).ToList();

        if (docs.Count == 0)
            return new PrepareResult([], "", "Aucun document au-dessus du seuil de pertinence.");

        // ── Step 4 : Reranking ────────────────────────────────────────────────
        List<DocumentChunk> topDocs;
        try
        {
            topDocs = await _intel.RerankAsync(
                query: question,
                documents: docs,
                topN: cfg.TopN,
                ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Reranker (:6004) inaccessible — on passe les docs bruts");
            topDocs = docs.Take(cfg.TopN).ToList();
        }

        if (cfg.RerankScoreThreshold.HasValue)
            topDocs = topDocs.Where(d => d.Score >= cfg.RerankScoreThreshold.Value).ToList();

        var sources = topDocs.Select(d => new RerankedDoc
        {
            Content = d.Text,
            Score = d.Score,
            FileName = !string.IsNullOrEmpty(d.FileName) ? d.FileName : d.Source,
            PageNumber = d.PageNumber,
        }).ToList();

        foreach (var s in sources)
            _logger.LogInformation(
                "Source → File={F} Page={P} Score={S:F3}",
                s.FileName, s.PageNumber, s.Score);

        var context = string.Join("\n\n---\n\n", topDocs.Select(d => d.Text));
        return new PrepareResult(sources, context, null);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // FLUX CHAT — Phase 2 : LLM streaming (Azure OpenAI)
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Stream la réponse LLM token par token via Azure OpenAI.
    /// Les templates system/user sont lus depuis Admin.
    /// </summary>
    // Remplacer StreamLLMAsync par cette méthode
    public async IAsyncEnumerable<string> StreamLLMAsync(
    string question,
    string context,
    List<ConversationTurn> history,
    [EnumeratorCancellation] CancellationToken ct = default)
    {
        PipelineSettings cfg;
        try { cfg = await _configClient.GetAsync(ct); }
        catch { cfg = new PipelineSettings(); }

        // ── Appliquer les templates Admin ─────────────────────────────────────
        static string Fill(string template, string userPrompt,
                           string rerankedDocs, string conversationHistory) =>
            template
                .Replace("{user_prompt}", userPrompt, StringComparison.OrdinalIgnoreCase)
                .Replace("{reranked_docs}", rerankedDocs, StringComparison.OrdinalIgnoreCase)
                .Replace("{conversation_history}", conversationHistory, StringComparison.OrdinalIgnoreCase)
                .Replace("{query}", userPrompt, StringComparison.OrdinalIgnoreCase);

        var historyText = history.TakeLast(5).Any()
            ? string.Join("\n", history.TakeLast(5)
                .Select(t => $"User: {t.Question}\nAssistant: {t.Answer}"))
            : "Aucun historique.";

        var enrichedContext = Fill(cfg.SystemPromptTemplate, question, context, historyText);
        var enrichedQuestion = Fill(cfg.UserPromptTemplate, question, context, historyText);

        _logger.LogInformation(
            "🤖 LLM Python → temp={T} maxTokens={M}",
            cfg.Temperature, cfg.MaxNewTokens);

        // ── Appel Python — PAS de yield dans le catch ─────────────────────────
        string? answer = null;
        string? errorMessage = null;

        try
        {
            answer = await _intel.GenerateAsync(
                enrichedQuestion, enrichedContext, history, cfg, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "LLM Python (:6005) inaccessible");
            errorMessage = "Désolé, le service de génération est temporairement indisponible.";
        }

        // ── Yield hors du try/catch ───────────────────────────────────────────
        if (errorMessage is not null)
        {
            yield return errorMessage;
            yield break;
        }

        // Découpage en pseudo-tokens pour le SSE
        const int chunkSize = 4;
        for (int i = 0; i < answer!.Length; i += chunkSize)
        {
            var slice = answer.Substring(i, Math.Min(chunkSize, answer.Length - i));
            yield return CleanToken(slice);
            await Task.Delay(8, ct);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // FLUX CHAT — Phase 3 : Guardrail OUTPUT (post-LLM)
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Vérifie la réponse LLM complète avant envoi au frontend.
    /// Lève <see cref="GuardrailBlockedException"/> si la réponse est bloquée.
    /// </summary>
    public async Task CheckOutputGuardrailAsync(string answer, CancellationToken ct)
    {
        PipelineSettings cfg;
        try { cfg = await _configClient.GetAsync(ct); }
        catch { return; } // si config inaccessible, on ne bloque pas

        // Dans CheckOutputGuardrailAsync — même chose

        if (!cfg.OutputGuardrailEnabled) return;

        try
        {
            var guard = await _intel.CheckGuardrailAsync(
                answer,
                "output",
                cfg.OutputGuardrailParams,   // ← params depuis Admin
                ct);

            if (!guard.IsSafe)
            {
                _logger.LogWarning(
                    "🛑 Guardrail OUTPUT bloqué — scanner={S} reason={R}",
                    guard.TriggeredScanner, guard.Reason);
                throw new GuardrailBlockedException("output", guard.Reason, guard.TriggeredScanner);
            }
        }
        catch (GuardrailBlockedException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Guardrail OUTPUT inaccessible — mode permissif");
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // FLUX INGESTION : Extract → Split → LateChunk
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Pipeline complet d'ingestion d'un document :
    ///   TextExtractor(:6000) → TextSplitter(:6001) → LateChunking(:6007)
    ///
    /// Les paramètres chunk_size / chunk_overlap sont lus depuis Admin.
    /// Les chunks retournés contiennent déjà les embeddings (via LateChunking).
    /// L'indexation Qdrant est effectuée par MonRAG.Ingestion.
    /// </summary>
    public async Task<IngestionPrepareResult> PrepareIngestionAsync(
        Stream fileStream,
        string fileName,
        CancellationToken ct)
    {
        var cfg = await _configClient.GetAsync(ct);

        // ── Step 1 : Extraction du texte ──────────────────────────────────────
        ExtractedDocument extracted;
        try
        {
            extracted = await _intel.ExtractTextAsync(fileStream, fileName, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TextExtractor (:6000) inaccessible");
            return new IngestionPrepareResult([], fileName, "Service d'extraction indisponible.");
        }

        if (string.IsNullOrWhiteSpace(extracted.Text))
            return new IngestionPrepareResult([], fileName, "Aucun texte extrait du document.");

        _logger.LogInformation(
            "Extraction OK — {F} ({T}) pages={P} chars={C}",
            fileName, extracted.FileType, extracted.Pages, extracted.Text.Length);

        // ── Step 2 : Text Splitting ───────────────────────────────────────────
        // On appelle le splitter pour obtenir des chunks délimités.
        // Paramètres chunk_size / chunk_overlap lus depuis Admin (via le service Python).
        // On passe null pour que le service Python utilise les valeurs Admin.
        List<TextChunk> splits;
        try
        {
            splits = await _intel.SplitTextAsync(
                text: extracted.Text,
                filename: fileName,
                chunkSize: null,   // ← Admin
                chunkOverlap: null,   // ← Admin
                ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TextSplitter (:6001) inaccessible");
            return new IngestionPrepareResult([], fileName, "Service de découpage indisponible.");
        }

        if (splits.Count == 0)
            return new IngestionPrepareResult([], fileName, "Aucun chunk généré après découpage.");

        _logger.LogInformation("Split OK — {N} chunks", splits.Count);

        // ── Step 3 : Late Chunking (contextual embed) ─────────────────────────
        // LateChunking prend le texte COMPLET et retourne des chunks avec
        // embeddings enrichis par le contexte voisin.
        // C'est plus précis que d'embedder les chunks du splitter indépendamment.
        List<LateChunkResult> lateChunks;
        try
        {
            lateChunks = await _intel.LateChunkAsync(
                text: extracted.Text,
                filename: fileName,
                chunkSize: null,   // ← Admin
                chunkOverlap: null,   // ← Admin
                ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "LateChunking (:6007) inaccessible — fallback : embed simple des {N} chunks",
                splits.Count);

            // FALLBACK : embedding simple des chunks du splitter
            try
            {
                var texts = splits.Select(s => s.Content).ToList();
                var vectors = await _intel.EmbedBatchAsync(texts, ct);
                lateChunks = splits.Zip(vectors, (s, v) =>
                    new LateChunkResult(s.Content, s.Source, s.ChunkIndex, v)
                ).ToList();
            }
            catch (Exception ex2)
            {
                _logger.LogError(ex2, "Embedding fallback (:6002) inaccessible");
                return new IngestionPrepareResult([], fileName, "Services d'embedding indisponibles.");
            }
        }

        _logger.LogInformation(
            "✅ Ingestion prête — {F} : {N} chunks vectorisés",
            fileName, lateChunks.Count);

        return new IngestionPrepareResult(lateChunks, fileName, null);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Notification low-confidence
    // ═════════════════════════════════════════════════════════════════════════

    public async Task NotifyIfLowConfidenceAsync(
        string question,
        string collection,
        List<RerankedDoc> sources,
        string answer,
        string? conversationId,
        string? conversationUrl,
        CancellationToken ct)
    {
        if (sources.Count == 0) return;

        PipelineSettings cfg;
        try { cfg = await _configClient.GetAsync(ct); }
        catch { return; }

        if (cfg.LowConfidenceThreshold <= 0) return;

        var maxScore = sources.Max(s => s.Score);
        if (maxScore >= cfg.LowConfidenceThreshold) return;

        _logger.LogWarning(
            "⚠️ Low-confidence → maxScore={Score:F3} < threshold={Threshold:F3}",
            maxScore, cfg.LowConfidenceThreshold);

        _ = _notifier.NotifyAsync(new LowConfidenceEvent
        {
            Question = question,
            Collection = collection,
            MaxScore = maxScore,
            Threshold = cfg.LowConfidenceThreshold,
            SourceCount = sources.Count,
            Answer = answer,
            ConversationId = conversationId,
            ConversationUrl = conversationUrl,
        }, CancellationToken.None);
    }
}