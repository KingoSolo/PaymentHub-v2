using Microsoft.EntityFrameworkCore;

namespace PaymentHub.MockBank.Data;

public class MockBankDbContext : DbContext
{
    public MockBankDbContext(DbContextOptions<MockBankDbContext> options) : base(options)
    {
    }

    public DbSet<Transfer> Transfers => Set<Transfer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Own schema, so the existing BankTransactions table in the same database is not touched.
        modelBuilder.HasDefaultSchema("mock_bank");

        modelBuilder.Entity<Transfer>(entity =>
        {
            entity.ToTable("transfers");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Id).HasColumnName("id").HasMaxLength(40);
            entity.Property(t => t.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(36).IsRequired();
            entity.Property(t => t.Amount).HasColumnName("amount").HasPrecision(18, 2);
            entity.Property(t => t.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
            entity.Property(t => t.BeneficiaryAccount).HasColumnName("beneficiary_account").HasMaxLength(64).IsRequired();
            entity.Property(t => t.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(t => t.BankReference).HasColumnName("bank_reference").HasMaxLength(64).IsRequired();
            entity.Property(t => t.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");

            // The unique index is what makes a repeated key safe, even when two requests race.
            entity.HasIndex(t => t.IdempotencyKey).IsUnique().HasDatabaseName("ux_transfers_idempotency_key");
        });
    }
}
