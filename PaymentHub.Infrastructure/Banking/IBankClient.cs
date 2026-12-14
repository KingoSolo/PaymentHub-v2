using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Banking
{
    // What the bank told us, in terms the payment flow understands.
    public enum BankOutcome
    {
        Successful,  // the transfer exists at the bank
        Rejected,    // permanent: retrying cannot help
        Transient,   // unknown or temporary: retry later with the same idempotency key
    }

    public record BankResult(BankOutcome Outcome, string BankReference, string Error);

    public interface IBankClient
    {
        Task<BankResult> TransferAsync(string idempotencyKey, decimal amount, string currency,
            string beneficiaryAccount, CancellationToken cancellationToken = default);
    }
}
