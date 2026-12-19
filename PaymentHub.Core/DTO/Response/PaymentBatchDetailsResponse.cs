using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PaymentHub.Core.DTO.Response
{
    // What GET /api/payment-batches/{batchId} returns: the batch as it is stored right now.
    // It is separate from PaymentBatchResponse (the POST reply) because the two have different jobs.
    public class PaymentBatchDetailsResponse
    {
        public string BatchId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string AuthorizationStatus { get; set; } = string.Empty;
        public string SubmittedBy { get; set; }
        public string DecidedBy { get; set; }
        public DateTime? DecidedAt { get; set; }
        public string RejectionReason { get; set; }
        public PaymentBatchSummary Summary { get; set; } = new();
        public List<PaymentDetailsResponse> Payments { get; set; } = new();

        public static PaymentBatchDetailsResponse From(PaymentBatch batch)
        {
            var payments = batch.Payments.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();

            return new PaymentBatchDetailsResponse
            {
                BatchId = batch.Id,
                Status = batch.Status.ToString(),
                AuthorizationStatus = batch.AuthorizationStatus.ToString(),
                SubmittedBy = batch.SubmittedBy,
                DecidedBy = batch.DecidedBy,
                DecidedAt = batch.DecidedAt,
                RejectionReason = batch.RejectionReason,
                Summary = PaymentBatchSummary.From(payments),
                Payments = payments.Select(PaymentDetailsResponse.From).ToList(),
            };
        }
    }

    // How many payments in the batch are in each status.
    public class PaymentBatchSummary
    {
        public int Total { get; set; }
        public int Pending { get; set; }
        public int Processing { get; set; }
        public int Successful { get; set; }
        public int Failed { get; set; }
        public int Cancelled { get; set; }

        public static PaymentBatchSummary From(IReadOnlyCollection<Payment> payments) => new()
        {
            Total = payments.Count,
            Pending = payments.Count(p => p.Status == PaymentStatus.Pending),
            Processing = payments.Count(p => p.Status == PaymentStatus.Processing),
            Successful = payments.Count(p => p.Status == PaymentStatus.Successful),
            Failed = payments.Count(p => p.Status == PaymentStatus.Failed),
            Cancelled = payments.Count(p => p.Status == PaymentStatus.Cancelled),
        };
    }

    public class PaymentDetailsResponse
    {
        public string PaymentId { get; set; } = string.Empty;
        public string IdempotencyKey { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int Attempts { get; set; }
        public string BankReference { get; set; }

        public static PaymentDetailsResponse From(Payment payment) => new()
        {
            PaymentId = payment.Id,
            IdempotencyKey = payment.IdempotencyKey,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Status = payment.Status.ToString(),
            Attempts = payment.Attempts,
            BankReference = payment.BankReference,
        };
    }
}
