using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PaymentHub.Tests.Integration;

[Collection("postgres")]
public class MockBankApiTests : IDisposable
{
    private readonly MockBankFactory _factory;
    private readonly HttpClient _client;

    public MockBankApiTests(PostgresFixture db)
    {
        _factory = new MockBankFactory(db.ConnectionString);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static object Transfer(string key, decimal amount = 12.34m, string account = "GB29NWBK60161331926819") => new
    {
        idempotencyKey = key,
        amount,
        currency = "GBP",
        beneficiaryAccount = account,
    };

    [Fact]
    public async Task New_transfer_returns_201_and_a_repeat_with_the_same_details_returns_the_same_transfer()
    {
        var key = Guid.NewGuid().ToString();

        var first = await _client.PostAsJsonAsync("api/transfers", Transfer(key));
        var firstJson = await first.Content.ReadFromJsonAsync<JsonElement>();
        var repeat = await _client.PostAsJsonAsync("api/transfers", Transfer(key));
        var repeatJson = await repeat.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(firstJson.GetProperty("bankReference").GetString(), repeatJson.GetProperty("bankReference").GetString());
    }

    [Fact]
    public async Task Same_key_with_different_details_returns_409()
    {
        var key = Guid.NewGuid().ToString();
        await _client.PostAsJsonAsync("api/transfers", Transfer(key, 12.34m));

        var response = await _client.PostAsJsonAsync("api/transfers", Transfer(key, 99.00m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData(12.99, HttpStatusCode.UnprocessableEntity)]   // ends in .99: permanent rejection
    [InlineData(12.50, HttpStatusCode.ServiceUnavailable)]    // ends in .50: transient, nothing recorded
    public async Task Failure_rules_follow_the_amount_cents(double amount, HttpStatusCode expected)
    {
        var response = await _client.PostAsJsonAsync("api/transfers", Transfer(Guid.NewGuid().ToString(), (decimal)amount));

        Assert.Equal(expected, response.StatusCode);
    }
}
