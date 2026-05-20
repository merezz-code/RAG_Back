using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MonRAG.Shared.Models;

namespace MonRAG.Chat.Models;

// ─── Entités DB ───────────────────────────────────────────────────────────────



[Table("ChatSessions")]
public class ChatSession
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = "";

    [Required]
    [MaxLength(255)]
    public string UserId { get; set; } = "";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
}



[Table("ChatMessages")] 
public class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public string Role { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // ✅ Nullable pour les messages "user" qui n'ont pas de sources
    public List<RerankedDoc>? Sources { get; set; }

    public ChatSession? Session { get; set; }
}



// ─── Requêtes internes ────────────────────────────────────────────────────────
public class SaveChatRequest
{
    public string? Id { get; set; }
    public string Title { get; set; } = "New Chat";
    public List<ChatMessage> Messages { get; set; } = [];
    public string? ExistingSessionId { get; set; }
}

public record ChangeChatNameRequest(string Id, string Name);
public record DeleteChatRequest(string Id);

// ─── Réponses internes ────────────────────────────────────────────────────────
public class ChatHistoryItemData
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}



public class IntelHistoryTurn
{
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
}

public class ChangeNameDto
{
    public string Name { get; set; } = string.Empty;
}


// ── Réponses ──────────────────────────────────────────────
public class GetAllChatsResponse
{
    public List<ChatHistoryItemData> Chats { get; set; } = new();
}


// ── Format Intel (legacy frontend) ────────────────────────
public class IntelSaveChatRequest
{
    public string? Id { get; set; }
    public List<IntelHistoryTurn> History { get; set; } = new();
}

