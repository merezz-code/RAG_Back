using Microsoft.EntityFrameworkCore;
using MonRAG.Shared.Models;

namespace MonRAG.Ingestion.Data;

public class IngestionDbContext : DbContext
{
    public IngestionDbContext(DbContextOptions<IngestionDbContext> options)
        : base(options) { }

    public DbSet<DocumentMetadata> Documents => Set<DocumentMetadata>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DocumentMetadata>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(500);
            entity.Property(e => e.OriginalFileName).IsRequired().HasMaxLength(500);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ContentType).HasMaxLength(100);
            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => e.UploadDate);
        });
    }
}