using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using MonRAG.Chat.Models;
using MonRAG.Shared.Models;
using System.Text.Json;

namespace MonRAG.Chat.Data;

public class ChatDbContext : DbContext
{
    public ChatDbContext(DbContextOptions<ChatDbContext> options) : base(options) { }

    public DbSet<ChatSession> ChatSessions => Set<ChatSession>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();

    // Dans ChatDbContext
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        // ✅ Pas de CamelCase — les [JsonPropertyName] sur RerankedDoc font le travail
        PropertyNameCaseInsensitive = true
    };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChatSession>(e =>
        {
            e.ToTable("ChatSessions");
            e.HasKey(s => s.Id);
            e.Property(s => s.Title).HasMaxLength(200).IsRequired();
            e.Property(s => s.UserId).HasMaxLength(255).IsRequired();

            e.HasMany(s => s.Messages)
             .WithOne(m => m.Session)
             .HasForeignKey(m => m.SessionId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChatMessage>(e =>
        {
            e.ToTable("ChatMessages");
            e.HasKey(m => m.Id);
            e.Property(m => m.Role).HasMaxLength(20).IsRequired();
            e.Property(m => m.Content).IsRequired();

            // ✅ ValueComparer requis pour que EF détecte les changements sur les listes
            var comparer = new ValueComparer<List<RerankedDoc>?>(
                (a, b) => JsonSerializer.Serialize(a, JsonOpts)
                       == JsonSerializer.Serialize(b, JsonOpts),
                v => v == null ? 0 : JsonSerializer.Serialize(v, JsonOpts).GetHashCode(),
                v => v == null ? null
                    : JsonSerializer.Deserialize<List<RerankedDoc>>(
                        JsonSerializer.Serialize(v, JsonOpts), JsonOpts)
            );

            e.Property(m => m.Sources)
             .HasColumnType("text")
             .HasConversion(
                 (List<RerankedDoc>? v) =>
                     v == null || !v.Any()
                         ? null
                         : JsonSerializer.Serialize(v, JsonOpts),
                 (string? v) =>
                     string.IsNullOrEmpty(v)
                         ? null
                         : JsonSerializer.Deserialize<List<RerankedDoc>>(v, JsonOpts)
             )
             .Metadata.SetValueComparer(comparer);   // ← CRUCIAL
        });
    }
}