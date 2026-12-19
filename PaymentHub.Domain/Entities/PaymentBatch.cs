using PaymentHub.Domain.Common;
using PaymentHub.Domain.Constant;
using PaymentHub.Domain.Entities.Base;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PaymentHub.Domain.Entities
{
    public class PaymentBatch : EntityBase
    {
        private readonly List<Payment> _payments = new();

        // EF Core uses this constructor to load rows. Application code uses Create.
        private PaymentBatch()
        {
        }

        // Processing status (what the bank has done). Calculated from the payments.
        public BatchStatus Status { get; private set; }

        // Authorization status (whether an Authorizer has approved it). Changed only by Approve and Reject.
        public AuthorizationStatus AuthorizationStatus { get; private set; }

        public DateTime? UpdatedAt { get; private set; }
        public string SubmittedBy { get; private set; }
        public string DecidedBy { get; private set; }
        public DateTime? DecidedAt { get; private set; }
        public string RejectionReason { get; private set; }
        public IReadOnlyCollection<Payment> Payments => _payments;

        public override void SetNewId()
        {
            Id = $"BAT_{CoreHelpers.CreateUlid(DateTimeOffset.UtcNow)}";
        }

        public static PaymentBatch Create(IEnumerable<Payment> payments, string submittedBy = null)
        {
            var list = payments?.ToList() ?? throw new DomainException("A batch needs payments.");

            if (list.Count == 0)
            {
                throw new DomainException("A batch must contain at least one payment.");
            }

            if (list.Count > PaymentRules.MaxPaymentsPerBatch)
            {
                throw new DomainException($"A batch can contain at most {PaymentRules.MaxPaymentsPerBatch} payments.");
            }

            if (list.Select(p => p.IdempotencyKey).Distinct().Count() != list.Count)
            {
                throw new DomainException("Idempotency keys must be unique within a batch.");
            }

            // A new batch is Pending (no payment has been processed) and waits for an Authorizer.
            var batch = new PaymentBatch
            {
                Status = BatchStatus.Pending,
                AuthorizationStatus = AuthorizationStatus.AwaitingApproval,
                SubmittedBy = submittedBy,
            };
            batch.SetNewId();

            foreach (var payment in list)
            {
                payment.AttachTo(batch.Id);
                batch._payments.Add(payment);
            }

            return batch;
        }

        // AwaitingApproval -> Approved. The service writes the processing outbox rows in the same transaction.
        public void Approve(string decidedBy)
        {
            RequireAwaitingApproval("approve");
            if (string.IsNullOrWhiteSpace(decidedBy))
            {
                throw new DomainException("An approval needs the Authorizer's identity.");
            }

            AuthorizationStatus = AuthorizationStatus.Approved;
            DecidedBy = decidedBy;
            DecidedAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;
        }

        // AwaitingApproval -> Rejected. Every payment is cancelled and the batch is Cancelled, so none can be sent.
        public void Reject(string reason, string decidedBy)
        {
            RequireAwaitingApproval("reject");
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new DomainException("A rejection needs a reason.");
            }
            if (string.IsNullOrWhiteSpace(decidedBy))
            {
                throw new DomainException("A rejection needs the Authorizer's identity.");
            }

            foreach (var payment in _payments)
            {
                payment.Cancel();
            }

            AuthorizationStatus = AuthorizationStatus.Rejected;
            Status = BatchStatus.Cancelled;
            RejectionReason = reason.Trim();
            DecidedBy = decidedBy;
            DecidedAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;
        }

        private void RequireAwaitingApproval(string action)
        {
            if (AuthorizationStatus != AuthorizationStatus.AwaitingApproval)
            {
                throw new DomainException($"Cannot {action} a batch that is {AuthorizationStatus}.");
            }
        }

        // Works out the batch status from its payments. Call after any payment changes state.
        public void RecalculateStatus()
        {
            var statuses = _payments.Select(p => p.Status).ToList();

            if (statuses.All(s => s == PaymentStatus.Pending))
            {
                Status = BatchStatus.Pending;
            }
            else if (statuses.All(s => s == PaymentStatus.Successful))
            {
                Status = BatchStatus.Successful;
            }
            else if (statuses.All(s => s == PaymentStatus.Failed))
            {
                Status = BatchStatus.Failed;
            }
            else if (statuses.All(s => s == PaymentStatus.Successful || s == PaymentStatus.Failed))
            {
                // Every payment is finished, and there is a mix of results.
                Status = BatchStatus.PartiallyFailed;
            }
            else
            {
                // Some payments are still open and at least one has started or finished.
                Status = BatchStatus.Processing;
            }

            UpdatedAt = DateTime.UtcNow;
        }
    }
}
