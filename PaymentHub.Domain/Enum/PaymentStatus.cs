namespace PaymentHub.Domain.Enum
{
    // Lifecycle of one payment. Only Processing can move to Completed or Failed.
    public enum PaymentStatus
    {
        Pending = 1,
        Processing = 2,
        Completed = 3,
        Failed = 4,
    }
}
