using Microsoft.EntityFrameworkCore;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using PaymentHub.Core.Exceptions;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Exceptions;
using PaymentHub.Persistence;
using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Core.Services
{
    public class PaymentBatchService : IPaymentBatchService
    {
        private readonly IApplicationDbContext _db;

        public PaymentBatchService(IApplicationDbContext db)
        {
            _db = db;
        }

        // Submission: saves the batch and its payments in one transaction. No processing outbox rows are written here.
        // Nothing is published until an Authorizer approves the batch.
        public async Task<SubmitPaymentBatchResult> SubmitAsync(CreatePaymentBatchRequest request, string submittedBy, CancellationToken cancellationToken = default)
        {
            if (request?.Payments is null)
            {
                throw new DomainException("Request must contain a payments list.");
            }

            // Build and validate the batch in memory first. Nothing is saved yet.
            var candidate = PaymentBatch.Create(request.Payments
                .Select(i => Payment.Create(i.IdempotencyKey, i.Amount, i.Currency, i.BeneficiaryAccount))
                .ToList(), submittedBy);

            // An identical retry by the same Initiator returns the batch that already exists.
            var existing = await FindIdenticalBatchAsync(candidate, submittedBy, cancellationToken);
            if (existing is not null)
            {
                return new SubmitPaymentBatchResult(PaymentBatchResponse.From(existing), Created: false);
            }

            try
            {
                await _db.ExecuteTransactionalAsync(async () =>
                {
                    _db.PaymentBatches.Add(candidate);
                    await _db.SaveChangesAsync(cancellationToken);
                }, cancellationToken: cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Two identical requests can race. The unique index lets one save win. Check again.
                var raced = await FindIdenticalBatchAsync(candidate, submittedBy, cancellationToken);
                if (raced is null)
                {
                    throw;
                }

                return new SubmitPaymentBatchResult(PaymentBatchResponse.From(raced), Created: false);
            }

            return new SubmitPaymentBatchResult(PaymentBatchResponse.From(candidate), Created: true);
        }

        // Reads the batch as it is stored now. A caller who cannot see all batches gets 404 for another Initiator's batch,
        // so the batch's existence is not revealed.
        public async Task<PaymentBatchDetailsResponse> GetAsync(string batchId, string requesterId, bool canSeeAll, CancellationToken cancellationToken = default)
        {
            // Read-only: no transaction, no row locks. AsNoTracking gives the current database state on every call.
            var batch = await _db.PaymentBatches.AsNoTracking()
                .Include(b => b.Payments)
                .FirstOrDefaultAsync(b => b.Id == batchId, cancellationToken);

            if (batch is null || (!canSeeAll && batch.SubmittedBy != requesterId))
            {
                throw new ApiException("Payment batch not found.", 404, HttpStatusCode.NotFound);
            }

            return PaymentBatchDetailsResponse.From(batch);
        }

        // Approval: in one transaction, lock the batch, check it is still awaiting approval and was uploaded by someone else,
        // mark it Approved, and write one processing outbox row per payment. Everything commits together or not at all.
        public async Task<PaymentBatchDetailsResponse> ApproveAsync(string batchId, string approverId, CancellationToken cancellationToken = default)
        {
            await _db.ExecuteTransactionalAsync(async () =>
            {
                var batch = await LockBatchForDecisionAsync(batchId, approverId, cancellationToken);

                // Load the payments into the tracked batch so their outbox rows can be written.
                var payments = await _db.Payments.Where(p => p.BatchId == batch.Id).ToListAsync(cancellationToken);

                batch.Approve(approverId);

                foreach (var payment in payments)
                {
                    _db.OutboxMessages.Add(OutboxMessage.Create(payment.Id, batch.Id, "PaymentSubmitted", JsonSerializer.Serialize(new
                    {
                        batchId = batch.Id,
                        paymentId = payment.Id,
                        amount = payment.Amount,
                        currency = payment.Currency,
                    })));
                }

                await _db.SaveChangesAsync(cancellationToken);
            }, cancellationToken: cancellationToken);

            return await GetAsync(batchId, approverId, canSeeAll: true, cancellationToken);
        }

        // Rejection: in one transaction, lock the batch, check it, cancel every payment and mark the batch Cancelled.
        // No outbox rows are written, so nothing can be sent.
        public async Task<PaymentBatchDetailsResponse> RejectAsync(string batchId, string reason, string approverId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new DomainException("A rejection needs a reason.");
            }

            await _db.ExecuteTransactionalAsync(async () =>
            {
                var batch = await LockBatchForDecisionAsync(batchId, approverId, cancellationToken);

                // Load the payments into the tracked batch so Reject can cancel them.
                await _db.Payments.Where(p => p.BatchId == batch.Id).ToListAsync(cancellationToken);

                batch.Reject(reason, approverId);
                await _db.SaveChangesAsync(cancellationToken);
            }, cancellationToken: cancellationToken);

            return await GetAsync(batchId, approverId, canSeeAll: true, cancellationToken);
        }

        // Locks the batch row with SELECT ... FOR UPDATE, reloads it, then checks the decision is allowed.
        // Lock order is batch first. Nothing else locks the batch during an approval.
        private async Task<PaymentBatch> LockBatchForDecisionAsync(string batchId, string decidedBy, CancellationToken cancellationToken)
        {
            var batch = await _db.PaymentBatches
                .FromSqlInterpolated($"SELECT * FROM payment_hub.payment_batch WHERE id = {batchId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (batch is null)
            {
                throw new ApiException("Payment batch not found.", 404, HttpStatusCode.NotFound);
            }

            // Reload after the lock: EF may otherwise return the copy it already tracks.
            await _db.Entry(batch).ReloadAsync(cancellationToken);

            if (batch.AuthorizationStatus != AuthorizationStatus.AwaitingApproval)
            {
                throw new ApiException($"The batch is {batch.AuthorizationStatus}, so it cannot be decided again.", 409, HttpStatusCode.Conflict);
            }

            if (batch.SubmittedBy == decidedBy)
            {
                throw new ApiException("The Authorizer cannot decide a batch they uploaded.", 403, HttpStatusCode.Forbidden);
            }

            return batch;
        }

        // Returns null when none of the keys has been used. Returns the stored batch when the request is an exact
        // repeat of it by the same Initiator. Throws 409 when some keys were used but the request does not match exactly.
        private async Task<PaymentBatch> FindIdenticalBatchAsync(PaymentBatch candidate, string submittedBy, CancellationToken cancellationToken)
        {
            var keys = candidate.Payments.Select(p => p.IdempotencyKey).ToList();

            var usedKeys = await _db.Payments.AsNoTracking()
                .Where(p => keys.Contains(p.IdempotencyKey))
                .Select(p => new { p.IdempotencyKey, p.BatchId })
                .ToListAsync(cancellationToken);

            if (usedKeys.Count == 0)
            {
                return null;
            }

            var batchIds = usedKeys.Select(k => k.BatchId).Distinct().ToList();
            if (usedKeys.Count != keys.Count || batchIds.Count != 1)
            {
                throw KeyConflict();
            }

            var stored = await _db.PaymentBatches.AsNoTracking()
                .Include(b => b.Payments)
                .SingleAsync(b => b.Id == batchIds[0], cancellationToken);

            if (stored.SubmittedBy != submittedBy || stored.Payments.Count != candidate.Payments.Count)
            {
                throw KeyConflict();
            }

            foreach (var incoming in candidate.Payments)
            {
                var saved = stored.Payments.FirstOrDefault(p => p.IdempotencyKey == incoming.IdempotencyKey);
                if (saved is null
                    || saved.Amount != incoming.Amount
                    || saved.Currency != incoming.Currency
                    || saved.BeneficiaryAccount != incoming.BeneficiaryAccount)
                {
                    throw KeyConflict();
                }
            }

            return stored;
        }

        private static ApiException KeyConflict() =>
            new("An idempotency key was already used for a different payment request.", 409, HttpStatusCode.Conflict);
    }
}
