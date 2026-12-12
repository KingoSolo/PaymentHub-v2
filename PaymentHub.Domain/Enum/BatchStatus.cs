namespace PaymentHub.Domain.Enum
{
    // Calculated from the payments in the batch. Never set directly.
    public enum BatchStatus
    {
        Pending = 1,
        Processing = 2,
        Completed = 3,
        Failed = 4,
        PartiallyFailed = 5,
    }
}
