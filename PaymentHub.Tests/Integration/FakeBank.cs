using PaymentHub.Infrastructure.Banking;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Tests.Integration;

// A bank that answers from a rule and counts its calls. Used where the test is about the processor, not HTTP.
public class FakeBank : IBankClient
{
    private readonly System.Func<decimal, BankResult> _reply;
    private readonly int _delayMilliseconds;
    private int _calls;

    public FakeBank(System.Func<decimal, BankResult> reply, int delayMilliseconds = 0)
    {
        _reply = reply;
        _delayMilliseconds = delayMilliseconds;
    }

    public int Calls => _calls;

    public async Task<BankResult> TransferAsync(string idempotencyKey, decimal amount, string currency,
        string beneficiaryAccount, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        if (_delayMilliseconds > 0)
        {
            await Task.Delay(_delayMilliseconds, cancellationToken);
        }
        return _reply(amount);
    }

    public static BankResult Success() => new(BankOutcome.Successful, "BANK_TEST", null);
    public static BankResult Rejected() => new(BankOutcome.Rejected, null, "rejected");
    public static BankResult Transient() => new(BankOutcome.Transient, null, "timeout");
}
