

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

    // Réponse LLM — remplie après StreamLLMAsync, vide si on notifie avant
    public string? Answer { get; init; }

    // ID de la conversation (vient de PipelineRequest.ConversationId)
    public string? ConversationId { get; init; }

    // Lien cliquable vers le frontend — construit dans PipelineController
    public string? ConversationUrl { get; init; }
}


public class PipelineService
{
    private readonly IntelAIClient _intel;
    private readonly AzureOpenAIClient _azureOpenAI;
    private readonly AzureOpenAIConfig _azureConfig;
    private readonly PipelineConfigClient _configClient;
    private readonly ILowConfidenceNotifier _notifier;       // ← NOUVEAU
    private readonly ILogger<PipelineService> _logger;

    private static string CleanLLMToken(string token)
        => token.Normalize(System.Text.NormalizationForm.FormC);

    public PipelineService(
        IntelAIClient intel,
        IOptions<AzureOpenAIConfig> azureOptions,
        PipelineConfigClient configClient,
        ILowConfidenceNotifier notifier,                     // ← injecté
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

    // ────────────────────────────────────────────────────────────────────────
    // PHASE 1 : Embedding → Retrieval → Reranking + Low-confidence alert
    // ────────────────────────────────────────────────────────────────────────
    public async Task<(List<RerankedDoc> Sources, string Context, string? Error)>
        PrepareAsync(
            string question,
            string collection,
            CancellationToken ct,
            string? conversationId = null)   // ← optionnel, pour enrichir l'email
    {
        var cfg = await _configClient.GetAsync(ct);

        _logger.LogInformation(
            "📋 Config pipeline → topK={K} topN={N} scoreThreshold={S} temperature={T} lowConfThreshold={LC}",
            cfg.RetrieverK, cfg.TopN, cfg.ScoreThreshold, cfg.Temperature, cfg.LowConfidenceThreshold);

        // 1. Embedding
        List<float> embedding;
        try { embedding = await _intel.EmbedAsync(question, ct); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Embedding (:6002) inaccessible");
            return (new(), "", "Service d'embedding indisponible.");
        }

        // 2. Retrieval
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
            return (new(), "", "Service de recherche indisponible.");
        }

        if (docs.Count == 0)
            return (new(), "", "Aucun document pertinent trouvé.");

        if (cfg.ScoreThreshold > 0)
            docs = docs.Where(d => d.Score >= cfg.ScoreThreshold).ToList();

        if (docs.Count == 0)
            return (new(), "", "Aucun document au-dessus du seuil de pertinence.");

        // 3. Reranking
        var topDocs = await _intel.RerankAsync(
            query: question,
            documents: docs,
            topN: cfg.TopN,
            ct: ct);

        if (cfg.RerankScoreThreshold.HasValue)
            topDocs = topDocs.Where(d => d.Score >= cfg.RerankScoreThreshold.Value).ToList();

        var sources = topDocs.Select(d => new RerankedDoc
        {
            Content = d.Text,
            Score = d.Score,
            FileName = !string.IsNullOrEmpty(d.FileName) ? d.FileName : d.Source,
            PageNumber = d.PageNumber
        }).ToList();

        foreach (var s in sources)
            _logger.LogInformation("Source → File={F} Page={P} Score={S:F3}",
                s.FileName, s.PageNumber, s.Score);
        

        var context = string.Join("\n\n---\n\n", topDocs.Select(d => d.Text));
        return (sources, context, null);
    }

    // ────────────────────────────────────────────────────────────────────────
    // PHASE 2 : LLM streaming — inchangé
    // ────────────────────────────────────────────────────────────────────────
    public async IAsyncEnumerable<string> StreamLLMAsync(
        string question,
        string context,
        List<ConversationTurn> history,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        PipelineSettings cfg;
        try { cfg = await _configClient.GetAsync(ct); }
        catch { cfg = new PipelineSettings(); }

        AsyncCollectionResult<StreamingChatCompletionUpdate>? stream = null;
        Exception? initError = null;

        try
        {
            var chatClient = _azureOpenAI.GetChatClient(_azureConfig.DeploymentName);

            var historyText = history.TakeLast(5).Any()
                ? string.Join("\n", history.TakeLast(5)
                    .Select(t => $"User: {t.Question}\nAssistant: {t.Answer}"))
                : "Aucun historique.";

            static string Fill(string template, string userPrompt, string rerankedDocs, string conversationHistory) =>
                template
                    .Replace("{user_prompt}", userPrompt, StringComparison.OrdinalIgnoreCase)
                    .Replace("{reranked_docs}", rerankedDocs, StringComparison.OrdinalIgnoreCase)
                    .Replace("{conversation_history}", conversationHistory, StringComparison.OrdinalIgnoreCase);

            var systemPrompt = Fill(cfg.SystemPromptTemplate, question, context, historyText);
            var userMessage = Fill(cfg.UserPromptTemplate, question, context, historyText);

            var messages = new List<OpenAIChatMessage>
            {
                new SystemChatMessage(systemPrompt),
                new UserChatMessage(userMessage),
            };

            var options = new ChatCompletionOptions
            {
                Temperature = (float)cfg.Temperature,
                TopP = (float)cfg.TopP,
                FrequencyPenalty = (float)Math.Max(0, Math.Min(2, cfg.RepetitionPenalty - 1.0)),
            };

            _logger.LogInformation(
                "🤖 LLM → temp={T} topP={P} system='{S}'",
                cfg.Temperature, cfg.TopP,
                cfg.SystemPromptTemplate[..Math.Min(60, cfg.SystemPromptTemplate.Length)]);

            stream = chatClient.CompleteChatStreamingAsync(messages, options, cancellationToken: ct);
        }
        catch (Exception ex) { initError = ex; }

        if (initError is not null)
        {
            _logger.LogError(initError, "Impossible d'initialiser le stream LLM.");
            yield return "Désolé, le service de génération est temporairement indisponible.";
            yield break;
        }

        await foreach (var update in stream!.WithCancellation(ct))
            foreach (var part in update.ContentUpdate)
                if (!string.IsNullOrEmpty(part.Text))
                    yield return CleanLLMToken(part.Text);
    }
    

    // ────────────────────────────────────────────────────────────────────────────
    // Notification low-confidence — appelée depuis PipelineController
    // après que la réponse complète a été streamée au frontend.
    // ────────────────────────────────────────────────────────────────────────────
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
            "⚠️ Low-confidence response → maxScore={Score:F3} < threshold={Threshold:F3}",
            maxScore, cfg.LowConfidenceThreshold);

        // Fire-and-forget avec CancellationToken.None :
        // la réponse est déjà envoyée au client, on ne veut pas
        // que l'annulation de la requête HTTP coupe l'envoi de l'email.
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