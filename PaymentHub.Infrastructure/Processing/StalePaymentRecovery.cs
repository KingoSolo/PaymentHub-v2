using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Settings;
using PaymentHub.Infrastructure.Banking;
using PaymentHub.Persistence;
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace PaymentHub.Infrastructure.Processing
{
    // Finishes a payment that was left in Processing, usually because its worker crashed after the bank call or during it.
    //
    // It never sets the payment back to Pending. The bank may already have made the transfer, and a second
    // transfer would be a duplicate. It re-sends with the SAME idempotency key, so the bank returns the transfer it
    // already made, or makes it now if it never did.
    public class StalePaymentRecovery
    {
        private readonly IApplicationDbContext _db;
        private readonly IBankClient _bank;
        private readonly PaymentProcessor _processor;
        private readonly RecoveryOptions _options;

        public StalePaymentRecovery(IApplicationDbContext db, IBankClient bank, PaymentProcessor processor,
            IOptions<RecoveryOptions> options)
        {
            _db = db;
            _bank = bank;
            _processor = processor;
            _options = options.Value;
        }

        public async Task<ProcessResult> RecoverAsync(string paymentId, CancellationToken cancellationToken = default)
        {
            var cutoff = DateTime.UtcNow.AddSeconds(-_options.StaleAfterSeconds);

            // Step 1: take the lease. Under the row lock, check that the payment is still stale, then renew it.
            // Renewing moves updated_at forward, so another recovery pass will not take the same payment.
            RecoveryTicket ticket = null;
            var early = await _db.ExecuteTransactionalAsync(async () =>
            {
                var payment = await PaymentRows.LockPaymentAsync(_db, paymentId, cancellationToken);
                if (payment is null)
                {
                    return new ProcessResult(ProcessOutcome.NotFound);
                }

                if (payment.Status != PaymentStatus.Processing || payment.UpdatedAt is null || payment.UpdatedAt >= cutoff)
                {
                    // Finished by its worker, or still recently active: leave it alone.
                    return new ProcessResult(ProcessOutcome.Skipped);
                }

                payment.RenewLease();
                await _db.SaveChangesAsync(cancellationToken);
                ticket = new RecoveryTicket(payment.IdempotencyKey, payment.Amount, payment.Currency, payment.BeneficiaryAccount);
                return null;
            }, cancellationToken: cancellationToken);

            if (early is not null)
            {
                return early;
            }

            // Step 2: re-send with the same key, with no transaction open.
            var reply = await _bank.TransferAsync(ticket.IdempotencyKey, ticket.Amount, ticket.Currency,
                ticket.BeneficiaryAccount, cancellationToken);

            // Step 3: record the answer. If another worker finished first, this is skipped.
            return await _processor.RecordResultAsync(paymentId, reply, cancellationToken);
        }

        private sealed record RecoveryTicket(string IdempotencyKey, decimal Amount, string Currency, string BeneficiaryAccount);
    }
}
