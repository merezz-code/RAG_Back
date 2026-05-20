
    using global::MonRAG.Auth.Models;
    using Microsoft.EntityFrameworkCore;


    namespace MonRAG.Auth.Data;

    public class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
    {
        public DbSet<AppUser> Users => Set<AppUser>();

        protected override void OnModelCreating(ModelBuilder b)
        {
            b.Entity<AppUser>(e =>
            {
                e.HasKey(u => u.Id);
                e.HasIndex(u => u.Email).IsUnique();
                e.HasIndex(u => u.Username).IsUnique();
                e.Property(u => u.PreviousPasswordHashes)
                 .HasColumnType("jsonb");
            });
        }
    }
