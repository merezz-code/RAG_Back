using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace MonRAG.Shared.Models;

[Table("pipeline_configs")]
public class PipelineConfig
{
    [Key]
    [Column("id")]           
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required, MaxLength(200)]
    [Column("key")]         
    public string Key { get; set; } = string.Empty;

    [Required]
    [Column("value")]        
    public string Value { get; set; } = "{}";

    [Column("created_at")]  
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")] 
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Configuration complète du pipeline RAG lue depuis MonRAG.Admin.
/// Tous les champs correspondent aux clés stockées par PipelineConfigService.
/// </summary>


/// <summary>
/// Configuration complète du pipeline RAG lue depuis MonRAG.Admin.
/// Tous les champs correspondent aux clés stockées par PipelineConfigService.
/// </summary>
public class PipelineSettings
{
    // ── LLM ──────────────────────────────────────────────────────────────────
    public int MaxNewTokens { get; set; } = 1024;
    public int TopK { get; set; } = 50;
    public double TopP { get; set; } = 0.95;
    public double Temperature { get; set; } = 0.7;
    public double RepetitionPenalty { get; set; } = 1.05;
    public bool Stream { get; set; } = true;

    // ── Retriever ─────────────────────────────────────────────────────────────
    public int RetrieverK { get; set; } = 10;   // clé "k"
    public string SearchType { get; set; } = "similarity";
    public double? DistanceThreshold { get; set; } = null;
    public int FetchK { get; set; } = 20;
    public double LambdaMult { get; set; } = 0.5;
    public double ScoreThreshold { get; set; } = 0.5;

    // ── Reranker ──────────────────────────────────────────────────────────────
    public int TopN { get; set; } = 3;
    public double? RerankScoreThreshold { get; set; } = null;

    // ── Prompts ───────────────────────────────────────────────────────────────
    public string SystemPromptTemplate { get; set; } =
        // Contient {reranked_docs} et {conversation_history} — requis par le frontend Intel
        "Tu es un assistant IA expert spécialisé dans les documents financiers et réglementaires.\n" +
        "Utilise uniquement les documents suivants pour répondre :\n{reranked_docs}\n\n" +
        "Historique de la conversation :\n{conversation_history}";

    // Contient {user_prompt} — requis par le frontend Intel
    public string UserPromptTemplate { get; set; } = "{user_prompt}";
    public double LowConfidenceThreshold { get; init; } = 0.30;
}

public class AzureOpenAIConfig
{
    public string Endpoint { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string DeploymentName { get; set; } = string.Empty;
}

// MonRAG.Shared/Models/PipelineModels.cs

public class PipelineRequest
{
    public string Question { get; set; } = "";
    public string Collection { get; set; } = "eurotax_docs";

    public string? ConversationId { get; set; }
    // ← historique des tours précédents
    public List<ConversationTurn> History { get; set; } = new();
}

public class ConversationTurn
{
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
}

public class RerankedDoc
{
    [JsonPropertyName("text")]
    public string Content { get; set; } = "";

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = "";

    [JsonPropertyName("page_number")]
    public int PageNumber { get; set; }

    [JsonPropertyName("score")]
    public float Score { get; set; }
}