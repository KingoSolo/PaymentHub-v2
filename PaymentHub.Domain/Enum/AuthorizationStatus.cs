namespace PaymentHub.Domain.Enum
{
    // Approval status: whether an Authorizer has allowed the batch to be processed. Set by a decision, never by processing.
    public enum AuthorizationStatus
    {
        AwaitingApproval = 1,   // uploaded; no processing outbox rows exist yet
        Approved = 2,           // approved; the processing outbox rows were written in the same transaction
        Rejected = 3,           // rejected; its payments are Cancelled
    }
}
