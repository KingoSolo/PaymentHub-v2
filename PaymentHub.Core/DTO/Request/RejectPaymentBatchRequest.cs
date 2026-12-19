namespace PaymentHub.Core.DTO.Request
{
    // The JSON body an Authorizer sends to POST /api/payment-batches/{batchId}/reject.
    public class RejectPaymentBatchRequest
    {
        public string Reason { get; set; } = string.Empty;
    }
}
