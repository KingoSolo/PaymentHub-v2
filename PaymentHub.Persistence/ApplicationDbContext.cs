using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Entities.Base;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Persistence
{
    // One instance per DI scope. Code that needs a transaction (for example, a payment claim that
    // locks rows) must use the same instance for every statement inside that transaction.
    public class ApplicationDbContext : IdentityDbContext<IdentityUser, IdentityRole, string>, IApplicationDbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }

        public DbSet<PaymentBatch> PaymentBatches => Set<PaymentBatch>();
        public DbSet<Payment> Payments => Set<Payment>();
        public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.HasDefaultSchema("payment_hub");

            ConfigureIdentityTables(modelBuilder);

            // Picks up every IEntityTypeConfiguration in this assembly (the Configurations folder).
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

            // Every DateTime is stored as timestamp with time zone. Values must be UTC (DECISIONS D11).
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                    {
                        property.SetColumnType("timestamp with time zone");
                    }
                }
            }
        }

        public async override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            AddTimestamp();
            return await base.SaveChangesAsync(cancellationToken);
        }

        // Runs the action in one transaction at the given isolation level. The execution strategy may run
        // the action again after a transient error, so the action must be safe to repeat.
        public Task ExecuteTransactionalAsync(Func<Task> action,
            IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
            CancellationToken cancellationToken = default)
        {
            var strategy = Database.CreateExecutionStrategy();
            return strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await Database.BeginTransactionAsync(isolationLevel, cancellationToken);
                try
                {
                    await action();
                    await transaction.CommitAsync(cancellationToken);
                }
                catch
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        public Task<T> ExecuteTransactionalAsync<T>(Func<Task<T>> action,
            IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
            CancellationToken cancellationToken = default)
        {
            var strategy = Database.CreateExecutionStrategy();
            return strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await Database.BeginTransactionAsync(isolationLevel, cancellationToken);
                try
                {
                    var result = await action();
                    await transaction.CommitAsync(cancellationToken);
                    return result;
                }
                catch
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        // Identity tables (users, roles, role links) follow the same naming as the rest of the schema: lowercase snake_case in payment_hub.
        private static void ConfigureIdentityTables(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<IdentityUser>().ToTable("app_user", "payment_hub");
            modelBuilder.Entity<IdentityRole>().ToTable("app_role", "payment_hub");
            modelBuilder.Entity<IdentityUserRole<string>>().ToTable("app_user_role", "payment_hub");
            modelBuilder.Entity<IdentityUserClaim<string>>().ToTable("app_user_claim", "payment_hub");
            modelBuilder.Entity<IdentityRoleClaim<string>>().ToTable("app_role_claim", "payment_hub");
            modelBuilder.Entity<IdentityUserLogin<string>>().ToTable("app_user_login", "payment_hub");
            modelBuilder.Entity<IdentityUserToken<string>>().ToTable("app_user_token", "payment_hub");

            foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => IsIdentityType(e.ClrType)))
            {
                foreach (var property in entityType.GetProperties())
                {
                    property.SetColumnName(ToSnakeCase(property.Name));
                }
            }
        }

        private static bool IsIdentityType(Type type) =>
            type == typeof(IdentityUser) || type == typeof(IdentityRole)
            || type == typeof(IdentityUserRole<string>) || type == typeof(IdentityUserClaim<string>)
            || type == typeof(IdentityRoleClaim<string>) || type == typeof(IdentityUserLogin<string>)
            || type == typeof(IdentityUserToken<string>);

        private static string ToSnakeCase(string name) =>
            string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

        private void AddTimestamp()
        {
            var entities = ChangeTracker.Entries()
                .Where(x => x.Entity is EntityBase && x.State == EntityState.Added);

            foreach (var entity in entities)
            {
                ((EntityBase)entity.Entity).CreatedAt = DateTime.UtcNow;
            }
        }
    }
}
