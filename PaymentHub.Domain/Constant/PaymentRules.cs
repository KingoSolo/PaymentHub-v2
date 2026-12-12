namespace PaymentHub.Domain.Constant
{
    public static class PaymentRules
    {
        // Largest number of payments accepted in one batch (decision approved by owner).
        public const int MaxPaymentsPerBatch = 1000;

        // Number of claims a payment gets before a transient failure becomes permanent.
        public const int MaxAttempts = 3;

        // ISO 4217 currency codes are three letters.
        public const int CurrencyCodeLength = 3;

        // Amounts are stored as decimal(18,2): at most two decimal places.
        public const int AmountDecimalPlaces = 2;
    }
}
