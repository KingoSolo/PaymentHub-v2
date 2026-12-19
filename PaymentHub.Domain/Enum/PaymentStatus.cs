namespace PaymentHub.Domain.Enum
{
    // Lifecycle of one payment. Only Processing can move to Successful or Failed.
    // Cancelled is set when the batch is rejected before any payment was sent.
    public enum PaymentStatus
    {
        Pending = 1,
        Processing = 2,
        Successful = 3,
        Failed = 4,
        Cancelled = 5,
    }
}
