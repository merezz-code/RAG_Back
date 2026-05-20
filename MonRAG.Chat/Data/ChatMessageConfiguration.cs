using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MonRAG.Chat.Models;

namespace MonRAG.Chat.Data;

public class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("ChatMessages");

        builder.HasKey(m => m.Id);

        builder.Property(m => m.Id)
               .ValueGeneratedOnAdd();

        builder.Property(m => m.SessionId)
               .IsRequired();

        builder.Property(m => m.Role)
               .IsRequired()
               .HasMaxLength(20);

        builder.Property(m => m.Content)
               .IsRequired();

        builder.Property(m => m.CreatedAt)
               .IsRequired();
    }
}