using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MonRAG.Shared.Models;
using System.Reflection.Emit;

namespace MonRAG.Admin.Data;

public class AdminDbContext : DbContext
{
    public AdminDbContext(DbContextOptions<AdminDbContext> options)
        : base(options) { }

    public DbSet<PipelineConfig> PipelineConfigs => Set<PipelineConfig>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PipelineConfig>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Key).IsUnique(); // Une seule valeur par clé
            entity.Property(e => e.Value).HasColumnType("text");
        });
    }
}