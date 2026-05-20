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

public class PipelineService
{
    private readonly IntelAIClient _intel;
    private readonly AzureOpenAIClient _azureOpenAI;
    private readonly AzureOpenAIConfig _azureConfig;
    private readonly PipelineConfigClient _configClient;   // ← NOUVEAU
    private readonly ILogger<PipelineService> _logger;

    public PipelineService(
        IntelAIClient intel,
        IOptions<AzureOpenAIConfig> azureOptions,
        PipelineConfigClient configClient,                     // ← injecté
        ILogger<PipelineService> logger)
    {
        _intel = intel ?? throw new ArgumentNullException(nameof(intel));
        _azureConfig = azureOptions?.Value ?? throw new ArgumentNullException(nameof(azureOptions));
        _configClient = configClient ?? throw new ArgumentNullException(nameof(configClient));
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_azureConfig.Endpoint) ||
            string.IsNullOrWhiteSpace(_azureConfig.ApiKey))
            throw new ArgumentException("Configuration AzureOpenAI incomplète.");

        _azureOpenAI = new AzureOpenAIClient(
            new Uri(_azureConfig.Endpoint),
            new ApiKeyCredential(_azureConfig.ApiKey));
    }

    // ────────────────────────────────────────────────────────────────────────
    // PHASE 1 : Embedding → Retrieval → Reranking
    //           Les paramètres top_k, top_n, score_threshold viennent du panneau Admin
    // ────────────────────────────────────────────────────────────────────────
    public async Task<(List<RerankedDoc> Sources, string Context, string? Error)>
        PrepareAsync(string question, string collection, CancellationToken ct)
    {
        // ── Lecture config Admin (mise en cache 30 s) ──────────────────────
        var cfg = await _configClient.GetAsync(ct);

        _logger.LogInformation(
            "📋 Config pipeline → topK={K} topN={N} scoreThreshold={S} temperature={T}",
            cfg.RetrieverK, cfg.TopN, cfg.ScoreThreshold, cfg.Temperature);

        // 1. Embedding
        List<float> embedding;
        try { embedding = await _intel.EmbedAsync(question, ct); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Embedding (:6002) inaccessible");
            return (new(), "", "Service d'embedding indisponible.");
        }

        // 2. Retrieval — top_k et score_threshold depuis le panneau Admin
        List<DocumentChunk> docs;
        try
        {
            docs = await _intel.RetrieveAsync(
                query: question,
                embedding: embedding,
                collection: collection,
                topK: cfg.RetrieverK,          // ← depuis Admin (clé "k")
                ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Retriever (:6003) inaccessible");
            return (new(), "", "Service de recherche indisponible.");
        }

        if (docs.Count == 0)
            return (new(), "", "Aucun document pertinent trouvé.");

        // Filtre optionnel par score si score_threshold > 0
        if (cfg.ScoreThreshold > 0)
            docs = docs.Where(d => d.Score >= cfg.ScoreThreshold).ToList();

        if (docs.Count == 0)
            return (new(), "", "Aucun document au-dessus du seuil de pertinence.");

        // 3. Reranking — top_n depuis le panneau Admin
        var topDocs = await _intel.RerankAsync(
            query: question,
            documents: docs,
            topN: cfg.TopN,                     // ← depuis Admin (clé "top_n")
            ct: ct);

        // Filtre optionnel rerank_score_threshold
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
    // PHASE 2 : LLM streaming
    //           Prompt templates + paramètres LLM depuis le panneau Admin
    // ────────────────────────────────────────────────────────────────────────
    public async IAsyncEnumerable<string> StreamLLMAsync(
        string question,
        string context,
        List<ConversationTurn> history,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        // ── Config (cache chaud = même requête que PrepareAsync) ──────────
        PipelineSettings cfg;
        try { cfg = await _configClient.GetAsync(ct); }
        catch { cfg = new PipelineSettings(); }

        AsyncCollectionResult<StreamingChatCompletionUpdate>? stream = null;
        Exception? initError = null;

        try
        {
            var chatClient = _azureOpenAI.GetChatClient(_azureConfig.DeploymentName);

            // ── Placeholders requis par le frontend Intel (validation stricte) ──
            // Le frontend valide que les deux templates contiennent EXACTEMENT :
            //   {user_prompt}           → la question de l'utilisateur
            //   {reranked_docs}         → les chunks récupérés (contexte RAG)
            //   {conversation_history}  → l'historique formaté
            // Aucun autre placeholder n'est accepté.

            // Formate l'historique en texte lisible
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

            // L'historique est désormais dans le prompt template — on n'ajoute plus
            // les tours précédents comme messages séparés pour éviter la duplication.
            var messages = new List<OpenAIChatMessage>
            {
                new SystemChatMessage(systemPrompt)
            };
            messages.Add(new UserChatMessage(userMessage));

            // ── Paramètres LLM depuis le panneau Admin ─────────────────────
            // ⚠️  Sur GPT-4o et modèles o-series, Azure OpenAI rejette "max_tokens"
            //     avec HTTP 400. Le SDK envoie MaxOutputTokenCount comme "max_tokens"
            //     sur les anciennes versions. La solution la plus sûre : ne pas le
            //     passer — Azure applique sa propre limite par défaut (4096 tokens).
            //     Si votre déploiement accepte max_completion_tokens (SDK >= 2.1),
            //     décommentez la ligne MaxOutputTokenCount ci-dessous.
            var options = new ChatCompletionOptions
            {
                Temperature = (float)cfg.Temperature,
                TopP = (float)cfg.TopP,
                FrequencyPenalty = (float)Math.Max(0, Math.Min(2, cfg.RepetitionPenalty - 1.0)),
                // MaxOutputTokenCount = cfg.MaxNewTokens,  ← décommenter si SDK >= 2.1
            };

            _logger.LogInformation(
                "🤖 LLM → maxTokens={M} temp={T} topP={P} system='{S}'",
                cfg.MaxNewTokens, cfg.Temperature, cfg.TopP,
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
                    yield return part.Text;
    }
}