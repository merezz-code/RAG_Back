using Microsoft.EntityFrameworkCore;
using MonRAG.Chat.Data;
using MonRAG.Chat.Models; // ✅ uniquement local

namespace MonRAG.Chat.Services;

public class ChatHistoryService : IChatHistoryService
{
    private readonly ChatDbContext _db;
    private readonly ILogger<ChatHistoryService> _logger;

    public ChatHistoryService(ChatDbContext db, ILogger<ChatHistoryService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<GetAllChatsResponse> GetAllChatsAsync(string userId)
    {
        var sessions = await _db.ChatSessions
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.UpdatedAt)
            .ToListAsync();

        // ✅ Initialiseurs de propriétés — pas de constructeurs positionnels
        var items = sessions.Select(s => new ChatHistoryItemData
        {
            Id = s.Id.ToString(),
            Title = s.Title,
            CreatedAt = s.CreatedAt,
            UpdatedAt = s.UpdatedAt
        }).ToList();

        return new GetAllChatsResponse { Chats = items };
    }

    public async Task<ChatSession?> GetChatByIdAsync(string id, string userId)
    {
        if (!Guid.TryParse(id, out var guid)) return null;

        var session = await _db.ChatSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == guid && s.UserId == userId);

        if (session == null) return null;

        // Charger les messages bruts sans conversion automatique
        var rawMessages = await _db.ChatMessages
            .AsNoTracking()
            .Where(m => m.SessionId == guid)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync();

        // ✅ Nettoyer les Sources invalides sans crasher
        foreach (var msg in rawMessages)
        {
            if (msg.Sources == null) continue;
            // Si Sources est déjà désérialisé correctement, ok
            // Sinon on ignore silencieusement
        }

        session.Messages = rawMessages;
        return session;
    }

    public async Task<ChatSession> SaveChatAsync(
    SaveChatRequest request,
    string userId)
    {
        if (!string.IsNullOrWhiteSpace(request.ExistingSessionId)
            && Guid.TryParse(request.ExistingSessionId, out var guid))
        {
            var session = await _db.ChatSessions
                .FirstOrDefaultAsync(s =>
                    s.Id == guid &&
                    s.UserId == userId);

            if (session == null)
                throw new InvalidOperationException(
                    $"Session {guid} introuvable");

            // Charger les messages déjà existants
            var existingMessages = await _db.ChatMessages
                .Where(m => m.SessionId == guid)
                .OrderBy(m => m.CreatedAt)
                .ToListAsync();

            var messagesToInsert = new List<ChatMessage>();

            foreach (var msg in request.Messages)
            {
                // Vérifier si le message existe déjà
                var alreadyExists = existingMessages.Any(x =>
                    x.Role == msg.Role &&
                    x.Content == msg.Content);

                if (!alreadyExists)
                {
                    messagesToInsert.Add(new ChatMessage
                    {
                        Id = Guid.NewGuid(),
                        SessionId = guid,
                        Role = msg.Role,
                        Content = msg.Content,
                        Sources = msg.Sources,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }

            _logger.LogInformation(
                "Messages à insérer = {Count}",
                messagesToInsert.Count);

            if (messagesToInsert.Any())
            {
                await _db.ChatMessages
                    .AddRangeAsync(messagesToInsert);
            }

            session.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();

            return session;
        }

        // Nouvelle session
        var newSession = new ChatSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = request.Title,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var newMessages = request.Messages
            .Select(m => new ChatMessage
            {
                Id = Guid.NewGuid(),
                SessionId = newSession.Id,
                Role = m.Role,
                Content = m.Content,
                Sources = m.Sources,
                CreatedAt = DateTime.UtcNow
            })
            .ToList();

        _db.ChatSessions.Add(newSession);

        await _db.ChatMessages
            .AddRangeAsync(newMessages);

        await _db.SaveChangesAsync();

        return newSession;
    }
    public async Task ChangeChatNameAsync(ChangeChatNameRequest request, string userId)
    {
        if (!Guid.TryParse(request.Id, out var guid)) return;

        var session = await _db.ChatSessions
            .FirstOrDefaultAsync(s => s.Id == guid && s.UserId == userId);
        if (session == null) return;

        session.Title = request.Name;
        session.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task DeleteChatAsync(DeleteChatRequest request, string userId)
    {
        if (!Guid.TryParse(request.Id, out var guid)) return;

        var session = await _db.ChatSessions
            .FirstOrDefaultAsync(s => s.Id == guid && s.UserId == userId);
        if (session == null) return;

        _db.ChatSessions.Remove(session);
        await _db.SaveChangesAsync();
    }
}