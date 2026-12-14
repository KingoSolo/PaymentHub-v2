namespace PaymentHub.MockBank.Data;

// One transfer the bank has accepted or rejected. Stored under the caller's idempotency key.
public class Transfer
{
    public string Id { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string BeneficiaryAccount { get; set; } = string.Empty;

    // "Successful" or "Rejected". A transient failure is never stored, because no transfer happened.
    public string Status { get; set; } = string.Empty;
    public string BankReference { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
