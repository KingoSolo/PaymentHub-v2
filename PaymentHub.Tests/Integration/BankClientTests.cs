using PaymentHub.Infrastructure.Banking;

namespace PaymentHub.Tests.Integration;

// Checks that the bank client turns MockBank replies into the outcomes the payment flow uses.
[Collection("postgres")]
public class BankClientTests : IDisposable
{
    private readonly MockBankFactory _factory;
    private readonly BankClient _client;

    public BankClientTests(PostgresFixture db)
    {
        _factory = new MockBankFactory(db.ConnectionString);
        _client = new BankClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData(12.34, BankOutcome.Successful)]
    [InlineData(12.99, BankOutcome.Rejected)]
    [InlineData(12.50, BankOutcome.Transient)]
    public async Task Bank_reply_maps_to_the_expected_outcome(decimal amount, BankOutcome expected)
    {
        var result = await _client.TransferAsync(Guid.NewGuid().ToString(), amount, "GBP", "GB29NWBK60161331926819");

        Assert.Equal(expected, result.Outcome);
        if (expected == BankOutcome.Successful)
        {
            Assert.StartsWith("BANK_", result.BankReference);
        }
    }
}
