using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;

namespace PaymentHub.Persistence.Configurations
{
    public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
    {
        public void Configure(EntityTypeBuilder<Payment> builder)
        {
            builder.ToTable("payment");

            builder.Property(p => p.Id).HasColumnName("id").HasMaxLength(40);
            builder.Property(p => p.CreatedAt).HasColumnName("created_at");
            builder.Property(p => p.UpdatedAt).HasColumnName("updated_at");

            builder.Property(p => p.BatchId).HasColumnName("batch_id").HasMaxLength(40).IsRequired();

            // The GUID the client sent. Unique, so the same key can never create two payments.
            builder.Property(p => p.IdempotencyKey)
                .HasColumnName("idempotency_key")
                .HasMaxLength(36)
                .IsRequired();
            builder.HasIndex(p => p.IdempotencyKey)
                .IsUnique()
                .HasDatabaseName("ux_payment_idempotency_key");

            // decimal(18,2): money is never a float.
            builder.Property(p => p.Amount)
                .HasColumnName("amount")
                .HasPrecision(18, 2);

            builder.Property(p => p.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
            builder.Property(p => p.BeneficiaryAccount).HasColumnName("beneficiary_account").HasMaxLength(64).IsRequired();

            builder.Property(p => p.Status)
                .HasColumnName("status")
                .HasConversion<string>()
                .HasMaxLength(32);

            builder.Property(p => p.Attempts).HasColumnName("attempts");
            builder.Property(p => p.LastError).HasColumnName("last_error").HasMaxLength(1000);
            builder.Property(p => p.BankReference).HasColumnName("bank_reference").HasMaxLength(64);

            // The recovery worker looks for stuck rows by status and age.
            builder.HasIndex(p => new { p.Status, p.UpdatedAt })
                .HasDatabaseName("ix_payment_status_updated_at");
        }
    }
}
