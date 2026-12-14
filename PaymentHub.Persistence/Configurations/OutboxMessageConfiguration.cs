using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentHub.Domain.Entities;

namespace PaymentHub.Persistence.Configurations
{
    public class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
    {
        public void Configure(EntityTypeBuilder<OutboxMessage> builder)
        {
            builder.ToTable("outbox_message");

            builder.Property(o => o.Id).HasColumnName("id").HasMaxLength(40);
            builder.Property(o => o.CreatedAt).HasColumnName("created_at");
            builder.Property(o => o.PublishedAt).HasColumnName("published_at");

            builder.Property(o => o.PaymentId).HasColumnName("payment_id").HasMaxLength(40).IsRequired();
            builder.Property(o => o.BatchId).HasColumnName("batch_id").HasMaxLength(40).IsRequired();
            builder.Property(o => o.Type).HasColumnName("type").HasMaxLength(64).IsRequired();

            // jsonb: PostgreSQL stores and indexes the JSON text in binary form.
            builder.Property(o => o.Payload)
                .HasColumnName("payload")
                .HasColumnType("jsonb")
                .IsRequired();

            // The publisher only reads rows that are not yet published, so this partial index stays small.
            builder.HasIndex(o => o.CreatedAt)
                .HasFilter("published_at IS NULL")
                .HasDatabaseName("ix_outbox_message_unpublished");
        }
    }
}
