// Data/NotificationDbContext.cs
using Microsoft.EntityFrameworkCore;
using MonRAG.Notification.Models;

namespace MonRAG.Notification.Data;

public class NotificationDbContext : DbContext
{
    public NotificationDbContext(DbContextOptions<NotificationDbContext> options)
        : base(options) { }

    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NotificationLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.To).IsRequired().HasMaxLength(256);
            e.Property(x => x.Subject).HasMaxLength(512);
            e.Property(x => x.Channel).HasMaxLength(50);
            e.Property(x => x.Type)
             .HasConversion<string>()  // stocke "Automatic", "Positive"... en texte
             .HasMaxLength(50);
            e.HasIndex(x => x.SentAt);
            e.HasIndex(x => x.Success);
            e.HasIndex(x => x.Type);
            e.HasIndex(x => x.Category);
        });
    }
}