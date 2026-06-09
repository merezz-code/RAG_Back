using Microsoft.EntityFrameworkCore;
using MonRAG.Ingestion.Models;
using MonRAG.Shared.Models;

namespace MonRAG.Ingestion.Data;

public class IngestionDbContext : DbContext
{
    public IngestionDbContext(DbContextOptions<IngestionDbContext> options)
        : base(options) { }

    public DbSet<DocumentMetadata> Documents => Set<DocumentMetadata>();
    public DbSet<IngestionSource> IngestionSources => Set<IngestionSource>();
    public DbSet<IngestionJob> Jobs => Set<IngestionJob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // ── Documents ────────────────────────────────────────────────────────
        modelBuilder.Entity<DocumentMetadata>(e =>
        {
            e.ToTable("Documents");
            e.HasKey(x => x.Id);
            e.Property(x => x.FileName).IsRequired().HasMaxLength(500);
            e.Property(x => x.OriginalFileName).IsRequired().HasMaxLength(500);
            e.Property(x => x.Status).IsRequired().HasMaxLength(50);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.SourceType).IsRequired().HasMaxLength(20).HasDefaultValue("file");
            e.Property(x => x.SourceUrl).HasMaxLength(2000);
            e.Property(x => x.PageTitle).HasMaxLength(500);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.UploadDate);
            e.HasIndex(x => x.SourceType);
        });

        // ── IngestionSource ──────────────────────────────────────────────────
        modelBuilder.Entity<IngestionSource>(e =>
        {
            e.ToTable("Sources");
            e.HasKey(x => x.Id);
            e.Property(x => x.Url).IsRequired().HasMaxLength(2000);
            e.Property(x => x.Name).IsRequired().HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(50);
            e.Property(x => x.LastContentHash).HasMaxLength(64);
            e.Property(x => x.ErrorMessage).HasMaxLength(1000);
            e.Property(x => x.Label).HasMaxLength(200);
            e.HasIndex(x => x.IsActive);
            e.HasIndex(x => x.NextCheckAt);
            e.HasIndex(x => x.Status);
        });

        // ── IngestionJob ─────────────────────────────────────────────────────
        modelBuilder.Entity<IngestionJob>(e =>
        {
            e.ToTable("Jobs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(50);
            e.Property(x => x.TriggerType).HasMaxLength(20).HasDefaultValue("scheduled");
            e.Property(x => x.ErrorMessage).HasMaxLength(1000);

            // Relation IngestionJob → IngestionSource
            e.HasOne(x => x.Source)
             .WithMany()
             .HasForeignKey(x => x.SourceId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => x.SourceId);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.StartedAt);
        });
    }
}