using Microsoft.EntityFrameworkCore;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using PaymentHub.Core.Exceptions;
using PaymentHub.Domain.Entities;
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

        public async Task<SubmitPaymentBatchResult> SubmitAsync(CreatePaymentBatchRequest request, CancellationToken cancellationToken = default)
        {
            if (request?.Payments is null)
            {
                throw new DomainException("Request must contain a payments list.");
            }

            // Build and validate the batch in memory first. Nothing is saved yet.
            var candidate = PaymentBatch.Create(request.Payments
                .Select(i => Payment.Create(i.IdempotencyKey, i.Amount, i.Currency, i.BeneficiaryAccount))
                .ToList());

            // Decision 2: an identical retry returns the batch that already exists.
            var existing = await FindIdenticalBatchAsync(candidate, cancellationToken);
            if (existing is not null)
            {
                return new SubmitPaymentBatchResult(PaymentBatchResponse.From(existing), Created: false);
            }

            // New batch: the batch and one outbox message per payment go in one SaveChanges, so one transaction.
            _db.PaymentBatches.Add(candidate);
            foreach (var payment in candidate.Payments)
            {
                _db.OutboxMessages.Add(OutboxMessage.Create(payment.Id, candidate.Id, "PaymentSubmitted", JsonSerializer.Serialize(new
                {
                    batchId = candidate.Id,
                    paymentId = payment.Id,
                    amount = payment.Amount,
                    currency = payment.Currency,
                })));
            }

            try
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Two identical requests can race. The unique index lets one save win. Check again.
                var raced = await FindIdenticalBatchAsync(candidate, cancellationToken);
                if (raced is null)
                {
                    throw;
                }

                return new SubmitPaymentBatchResult(PaymentBatchResponse.From(raced), Created: false);
            }

            return new SubmitPaymentBatchResult(PaymentBatchResponse.From(candidate), Created: true);
        }

        public async Task<PaymentBatchDetailsResponse> GetAsync(string batchId, CancellationToken cancellationToken = default)
        {
            // Read-only: no transaction, no row locks. AsNoTracking gives the current database state on every call.
            var batch = await _db.PaymentBatches.AsNoTracking()
                .Include(b => b.Payments)
                .FirstOrDefaultAsync(b => b.Id == batchId, cancellationToken);

            if (batch is null)
            {
                throw new ApiException("Payment batch not found.", 404, HttpStatusCode.NotFound);
            }

            return PaymentBatchDetailsResponse.From(batch);
        }

        // Returns null when none of the keys has been used. Returns the stored batch when the request is an exact
        // repeat of it. Throws 409 when some keys were used but the request does not match exactly.
        private async Task<PaymentBatch> FindIdenticalBatchAsync(PaymentBatch candidate, CancellationToken cancellationToken)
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

            if (stored.Payments.Count != candidate.Payments.Count)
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
