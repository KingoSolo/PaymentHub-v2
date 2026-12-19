using PaymentHub.Domain.Entities;
using System.Collections.Generic;
using System.Linq;

namespace PaymentHub.Core.DTO.Response
{
    // What the API returns. Built from the entity, so the entity itself never leaves the service.
    public class PaymentBatchResponse
    {
        public string BatchId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string AuthorizationStatus { get; set; } = string.Empty;
        public List<PaymentResponse> Payments { get; set; } = new();

        public static PaymentBatchResponse From(PaymentBatch batch) => new()
        {
            BatchId = batch.Id,
            Status = batch.Status.ToString(),
            AuthorizationStatus = batch.AuthorizationStatus.ToString(),
            Payments = batch.Payments.Select(p => new PaymentResponse
            {
                PaymentId = p.Id,
                IdempotencyKey = p.IdempotencyKey,
                Amount = p.Amount,
                Currency = p.Currency,
                BeneficiaryAccount = p.BeneficiaryAccount,
                Status = p.Status.ToString(),
            }).ToList(),
        };
    }

    public class PaymentResponse
    {
        public string PaymentId { get; set; } = string.Empty;
        public string IdempotencyKey { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string BeneficiaryAccount { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
    }
}
