namespace PaymentHub.MockBank;

// Simulator behaviour for tests and demos only. The real bank contract does not depend on these amounts.
public enum Outcome
{
    Success,
    Rejected,       // permanent: 422
    Transient,      // temporary: 503, nothing is recorded
    LateSuccess,    // recorded, then the reply is delayed
}

public static class FailureRules
{
    // The cents of the amount decide the outcome: 12.50 -> 50, 3.99 -> 99.
    public static Outcome For(decimal amount)
    {
        var cents = (int)((amount - decimal.Truncate(amount)) * 100);
        return cents switch
        {
            50 => Outcome.Transient,
            77 => Outcome.LateSuccess,
            99 => Outcome.Rejected,
            _ => Outcome.Success,
        };
    }
}
