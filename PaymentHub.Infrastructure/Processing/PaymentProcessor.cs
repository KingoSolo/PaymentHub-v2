using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Infrastructure.Banking;
using PaymentHub.Persistence;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Processing
{
    public enum ProcessOutcome
    {
        NotFound,    // no such payment: the message is dead-lettered
        Skipped,     // already claimed, finished, or not stale: acknowledge and move on
        Successful,  // the bank accepted the transfer
        Rejected,    // the bank refused permanently
        RetryLater,  // a transient failure with attempts left: a retry message was written to the outbox
        Failed,      // a transient failure with no attempts left: final
    }

    public record ProcessResult(ProcessOutcome Outcome);

    // Runs one payment through: claim (short transaction), bank call (no transaction), record (short transaction).
    public class PaymentProcessor
    {
        public const string RetryMessageType = "PaymentRetry";

        private readonly IApplicationDbContext _db;
        private readonly IBankClient _bank;

        public PaymentProcessor(IApplicationDbContext db, IBankClient bank)
        {
            _db = db;
            _bank = bank;
        }

        public async Task<ProcessResult> ProcessAsync(string paymentId, CancellationToken cancellationToken = default)
        {
            // Step 1: claim. The row lock is released before the bank call.
            ClaimedPayment claimed = null;
            var early = await _db.ExecuteTransactionalAsync(async () =>
            {
                var payment = await PaymentRows.LockPaymentAsync(_db, paymentId, cancellationToken);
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
                claimed = new ClaimedPayment(payment.Id, payment.IdempotencyKey, payment.Amount,
                    payment.Currency, payment.BeneficiaryAccount);
                return null;
            }, cancellationToken: cancellationToken);

            if (early is not null)
            {
                return early;
            }

            // Step 2: call the bank with no transaction open. The idempotency key makes a repeat safe.
            var reply = await _bank.TransferAsync(claimed.IdempotencyKey, claimed.Amount, claimed.Currency,
                claimed.BeneficiaryAccount, cancellationToken);

            // Step 3: record the result.
            return await RecordResultAsync(claimed.PaymentId, reply, cancellationToken);
        }

        // Writes the bank's answer to a Processing payment, then recalculates its batch. Used by the consumer and by recovery.
        public async Task<ProcessResult> RecordResultAsync(string paymentId, BankResult reply, CancellationToken cancellationToken = default)
        {
            return await _db.ExecuteTransactionalAsync(async () =>
            {
                var payment = await PaymentRows.LockPaymentAsync(_db, paymentId, cancellationToken);
                if (payment is null || payment.Status != PaymentStatus.Processing)
                {
                    // Already recorded by another worker, or claimed by nobody: nothing to change.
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
                        if (payment.Status == PaymentStatus.Pending)
                        {
                            // The retry is written in the same transaction as the state change. If the worker
                            // crashes, the outbox still holds the retry, so nothing is lost.
                            _db.OutboxMessages.Add(OutboxMessage.Create(payment.Id, payment.BatchId, RetryMessageType,
                                JsonSerializer.Serialize(new { paymentId = payment.Id })));
                            outcome = ProcessOutcome.RetryLater;
                        }
                        else
                        {
                            outcome = ProcessOutcome.Failed;
                        }
                        break;
                }

                // Save the payment first, so the batch recalculation sees its new status.
                await _db.SaveChangesAsync(cancellationToken);

                var batch = await PaymentRows.LockBatchAsync(_db, payment.BatchId, cancellationToken);
                await _db.Payments.Where(p => p.BatchId == batch.Id).ToListAsync(cancellationToken);
                batch.RecalculateStatus();
                await _db.SaveChangesAsync(cancellationToken);

                return new ProcessResult(outcome);
            }, cancellationToken: cancellationToken);
        }

        // What the bank call needs, copied out of the claimed payment so the claim transaction can end.
        private sealed record ClaimedPayment(string PaymentId, string IdempotencyKey,
            decimal Amount, string Currency, string BeneficiaryAccount);
    }
}
