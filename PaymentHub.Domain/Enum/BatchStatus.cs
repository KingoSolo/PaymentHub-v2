namespace PaymentHub.Domain.Enum
{
    // Processing status: how far the payments have got through the bank. Calculated from the payments.
    // It does not describe approval; see AuthorizationStatus for that.
    public enum BatchStatus
    {
        Pending = 1,
        Processing = 2,
        Successful = 3,
        Failed = 4,
        PartiallyFailed = 5,
        Cancelled = 6,   // the batch was rejected by an Authorizer, so no payment was ever processed
    }
}
