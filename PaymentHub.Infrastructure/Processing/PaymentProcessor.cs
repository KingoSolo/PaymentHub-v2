using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Infrastructure.Banking;
using PaymentHub.Persistence;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Processing
{
    public enum ProcessOutcome
    {
        NotFound,    // no such payment: the message is dead-lettered
        Skipped,     // already claimed, finished, or claimed by another worker: acknowledge and move on
        Successful,  // the bank accepted the transfer
        Rejected,    // the bank refused permanently
        RetryLater,  // a transient failure with attempts left: the message goes to the retry queue
        Failed,      // a transient failure with no attempts left: final
    }

    public record ProcessResult(ProcessOutcome Outcome);

    // Runs one payment through the three steps: claim (short transaction), bank call (no transaction), record (short transaction).
    public class PaymentProcessor
    {
        private readonly IApplicationDbContext _db;
        private readonly IBankClient _bank;

        public PaymentProcessor(IApplicationDbContext db, IBankClient bank)
        {
            _db = db;
            _bank = bank;
        }

        public async Task<ProcessResult> ProcessAsync(string paymentId, CancellationToken cancellationToken = default)
        {
            // Step 1: claim. The row lock is held only for this transaction, and is released before the bank call.
            ClaimedPayment claimed = null;
            var early = await _db.ExecuteTransactionalAsync(async () =>
            {
                var payment = await LockPaymentAsync(paymentId, cancellationToken);
                if (payment is null)
                {
                    return new ProcessResult(ProcessOutcome.NotFound);
                }

                if (payment.Status != PaymentStatus.Pending)
                {
                    // Another worker has it, or it is finished. Duplicate messages end here.
                    return new ProcessResult(ProcessOutcome.Skipped);
                }

                payment.Claim();
                await _db.SaveChangesAsync(cancellationToken);
                claimed = new ClaimedPayment(payment.Id, payment.BatchId, payment.IdempotencyKey,
                    payment.Amount, payment.Currency, payment.BeneficiaryAccount);
                return null;
            }, cancellationToken: cancellationToken);

            if (early is not null)
            {
                return early;
            }

            // Step 2: call the bank with no transaction open. The idempotency key makes a repeat safe.
            var reply = await _bank.TransferAsync(claimed!.IdempotencyKey, claimed.Amount, claimed.Currency,
                claimed.BeneficiaryAccount, cancellationToken);

            // Step 3: record the result, then recalculate the batch under the batch's own row lock.
            return await _db.ExecuteTransactionalAsync(async () =>
            {
                var payment = await LockPaymentAsync(claimed.PaymentId, cancellationToken);
                if (payment is null || payment.Status != PaymentStatus.Processing)
                {
                    return new ProcessResult(ProcessOutcome.Skipped);
                }

                ProcessOutcome outcome;
                switch (reply.Outcome)
                {
                    case BankOutcome.Successful:
                        payment.MarkSuccessful(reply.BankReference);
                        outcome = ProcessOutcome.Successful;
                        break;
                    case BankOutcome.Rejected:
                        payment.FailPermanently(reply.Error);
                        outcome = ProcessOutcome.Rejected;
                        break;
                    default:
                        payment.RecordTransientFailure(reply.Error);
                        outcome = payment.Status == PaymentStatus.Pending ? ProcessOutcome.RetryLater : ProcessOutcome.Failed;
                        break;
                }

                // Save the payment first, so the batch recalculation below sees its new status.
                await _db.SaveChangesAsync(cancellationToken);

                // Lock order is always payment, then batch (D9 / D19). Nothing takes them the other way round.
                var batch = await LockBatchAsync(payment.BatchId, cancellationToken);
                await _db.Payments.Where(p => p.BatchId == batch.Id).ToListAsync(cancellationToken);
                batch.RecalculateStatus();
                await _db.SaveChangesAsync(cancellationToken);

                return new ProcessResult(outcome);
            }, cancellationToken: cancellationToken);
        }

        // SELECT ... FOR UPDATE: other transactions that lock this row wait until this one ends.
        private Task<Payment> LockPaymentAsync(string paymentId, CancellationToken cancellationToken) =>
            _db.Payments
                .FromSqlInterpolated($"SELECT * FROM payment_hub.payment WHERE id = {paymentId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

        private Task<PaymentBatch> LockBatchAsync(string batchId, CancellationToken cancellationToken) =>
            _db.PaymentBatches
                .FromSqlInterpolated($"SELECT * FROM payment_hub.payment_batch WHERE id = {batchId} FOR UPDATE")
                .SingleAsync(cancellationToken);

        // What the bank call needs, copied out of the claimed payment so the transaction can end.
        private sealed record ClaimedPayment(string PaymentId, string BatchId, string IdempotencyKey,
            decimal Amount, string Currency, string BeneficiaryAccount);
    }
}
