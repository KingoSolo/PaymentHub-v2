using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Settings;
using PaymentHub.Infrastructure.Processing;
using PaymentHub.Persistence;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Messaging
{
    // Background service: every ScanIntervalSeconds, finds payments stuck in Processing and recovers them one at a time.
    public class PaymentRecoveryService : BackgroundService
    {
        private const int BatchSize = 50;

        private readonly IServiceScopeFactory _scopes;
        private readonly RecoveryOptions _options;
        private readonly ILogger<PaymentRecoveryService> _logger;

        public PaymentRecoveryService(IServiceScopeFactory scopes, IOptions<RecoveryOptions> options,
            ILogger<PaymentRecoveryService> logger)
        {
            _scopes = scopes;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Enabled)
            {
                _logger.LogInformation("Payment recovery is disabled.");
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ScanOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Payment recovery scan failed.");
                }

                await Task.Delay(TimeSpan.FromSeconds(_options.ScanIntervalSeconds), stoppingToken);
            }
        }

        private async Task ScanOnceAsync(CancellationToken stoppingToken)
        {
            var cutoff = DateTime.UtcNow.AddSeconds(-_options.StaleAfterSeconds);

            List<string> stuck;
            using (var scope = _scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                stuck = await db.Payments.AsNoTracking()
                    .Where(p => p.Status == PaymentStatus.Processing && p.UpdatedAt < cutoff)
                    .OrderBy(p => p.UpdatedAt)
                    .Select(p => p.Id)
                    .Take(BatchSize)
                    .ToListAsync(stoppingToken);
            }

            foreach (var paymentId in stuck)
            {
                // A fresh scope per payment, so each recovery has its own DbContext.
                using var scope = _scopes.CreateScope();
                var recovery = scope.ServiceProvider.GetRequiredService<StalePaymentRecovery>();
                var result = await recovery.RecoverAsync(paymentId, stoppingToken);
                _logger.LogInformation("Recovered payment {PaymentId}: {Outcome}", paymentId, result.Outcome);
            }
        }
    }
}
