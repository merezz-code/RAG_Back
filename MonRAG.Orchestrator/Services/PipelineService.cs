using Azure;
using Azure.AI.OpenAI;
using MonRAG.Shared.HttpClients;
using MonRAG.Shared.Models;
using OpenAI.Chat;
using System.ClientModel; // Requis pour ApiKeyCredential
using System.Net;
using System.Runtime.CompilerServices;

namespace MonRAG.Orchestrator.Services;

public class PipelineService
{
    private readonly IntelAIClient _intel;
    private readonly AzureOpenAIClient _azureOpenAI;
    private readonly IConfiguration _config;
    private readonly ILogger<PipelineService> _logger;

    public PipelineService(
        IHttpClientFactory httpClientFactory,
        IntelAIClient intel,
        IConfiguration config,
        ILogger<PipelineService> logger)
    {
        _intel = new IntelAIClient(httpClientFactory);
        _config = config;
        _logger = logger;

        // SOLUTION : Remplacer AzureKeyCredential par ApiKeyCredential
        var endpoint = config["AzureOpenAI:Endpoint"];
        var apiKey = config["AzureOpenAI:ApiKey"];

        if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(apiKey))
        {
            throw new ArgumentNullException("La configuration AzureOpenAI est incomplète.");
        }

        _azureOpenAI = new AzureOpenAIClient(
            new Uri(endpoint),
            new ApiKeyCredential(apiKey)
        );
    }

    public async IAsyncEnumerable<string> ExecuteRAGPipelineAsync(
        string question,
        string collection = "monrag_documents",
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        _logger.LogInformation("Pipeline RAG démarré pour : {Question}", question);

        // ── Étape 1 : Embedding de la question ──────
        var embedding = await _intel.EmbedAsync(question);

        // ── Étape 2 : Retrieval ──────────────────────
        var chunks = await _intel.RetrieveAsync(question, embedding, topK: 10);

        if (!chunks.Any())
        {
            yield return "Aucun document pertinent trouvé.";
            yield break;
        }

        // ── Étape 3 : Reranking ──────────────────────
        var topChunks = await _intel.RerankAsync(question, chunks, topN: 3);

        // ── Étape 4 : Génération avec Azure OpenAI ───
        var context = string.Join("\n\n", topChunks.Select(c => c.Text));

        var systemPrompt = "Tu es un assistant intelligent. Réponds selon le contexte fourni.";
        var userPrompt = $"Contexte :\n{context}\n\nQuestion : {question}";

        // Utilisation du ChatClient (compatible SDK v2 / OpenAI.Chat)
        var chatClient = _azureOpenAI.GetChatClient(_config["AzureOpenAI:DeploymentName"]!);

        var updates = chatClient.CompleteChatStreamingAsync(
            [
                new SystemChatMessage(systemPrompt),
                new UserChatMessage(userPrompt)
            ],
            cancellationToken: ct);

        await foreach (var update in updates)
        {
            // Dans le nouveau SDK, update.ContentUpdate contient les fragments de texte
            foreach (var part in update.ContentUpdate)
            {
                if (!string.IsNullOrEmpty(part.Text))
                    yield return part.Text;
            }
        }

        _logger.LogInformation("Pipeline RAG terminé");
    }
}