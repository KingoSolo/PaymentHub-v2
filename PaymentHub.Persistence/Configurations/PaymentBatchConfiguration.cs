using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;

namespace PaymentHub.Persistence.Configurations
{
    public class PaymentBatchConfiguration : IEntityTypeConfiguration<PaymentBatch>
    {
        public void Configure(EntityTypeBuilder<PaymentBatch> builder)
        {
            builder.ToTable("payment_batch");

            builder.Property(b => b.Id).HasColumnName("id").HasMaxLength(40);
            builder.Property(b => b.CreatedAt).HasColumnName("created_at");
            builder.Property(b => b.UpdatedAt).HasColumnName("updated_at");

            // Stored as text ("Processing"), not a number, so the table is readable in SQL.
            builder.Property(b => b.Status)
                .HasColumnName("status")
                .HasConversion<string>()
                .HasMaxLength(32);

            // Payments are read through the private list, not a public setter.
            builder.Navigation(b => b.Payments)
                .HasField("_payments")
                .UsePropertyAccessMode(PropertyAccessMode.Field);

            builder.HasMany(b => b.Payments)
                .WithOne()
                .HasForeignKey(p => p.BatchId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(b => b.Status).HasDatabaseName("ix_payment_batch_status");
        }
    }
}
