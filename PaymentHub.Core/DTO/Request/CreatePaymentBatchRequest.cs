using System.Collections.Generic;

namespace PaymentHub.Core.DTO.Request
{
    // The JSON body a client sends to POST /api/payment-batches.
    public class CreatePaymentBatchRequest
    {
        public List<PaymentItemRequest> Payments { get; set; } = new();
    }

    public class PaymentItemRequest
    {
        // Client-generated GUID. Retrying the same payment sends the same key.
        public string IdempotencyKey { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string BeneficiaryAccount { get; set; } = string.Empty;
    }
}
