using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PaymentHub.Tests.Integration;

// Full HTTP round trip: real routing, JSON, exception middleware and database. No port is opened.
[Collection("postgres")]
public class PaymentBatchApiTests : IDisposable
{
    private readonly PaymentHubApiFactory _factory;
    private readonly HttpClient _client;

    public PaymentBatchApiTests(PostgresFixture db)
    {
        _factory = new PaymentHubApiFactory(db.ConnectionString);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static object Body(params (string key, decimal amount)[] items) => new
    {
        payments = items.Select(i => new
        {
            idempotencyKey = i.key,
            amount = i.amount,
            currency = "GBP",
            beneficiaryAccount = "GB29NWBK60161331926819",
        }).ToArray(),
    };

    [Fact]
    public async Task New_batch_returns_201_with_the_batch_and_its_payments()
    {
        var key = Guid.NewGuid().ToString();

        var response = await _client.PostAsJsonAsync("/api/payment-batches", Body((key, 10.50m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("succeeded").GetBoolean());
        Assert.Equal(201, json.GetProperty("code").GetInt32());

        var data = json.GetProperty("data");
        Assert.StartsWith("BAT_", data.GetProperty("batchId").GetString());
        Assert.Single(data.GetProperty("payments").EnumerateArray());
    }

    [Fact]
    public async Task Identical_retry_returns_200_with_the_same_batch_id()
    {
        var key = Guid.NewGuid().ToString();
        var body = Body((key, 10.50m));

        var first = await _client.PostAsJsonAsync("/api/payment-batches", body);
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("batchId").GetString();

        var retry = await _client.PostAsJsonAsync("/api/payment-batches", body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var retryId = (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("batchId").GetString();
        Assert.Equal(firstId, retryId);
    }

    [Fact]
    public async Task Reused_key_with_different_amount_returns_409()
    {
        var key = Guid.NewGuid().ToString();
        await _client.PostAsJsonAsync("/api/payment-batches", Body((key, 10.50m)));

        var response = await _client.PostAsJsonAsync("/api/payment-batches", Body((key, 99.00m)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("succeeded").GetBoolean());
        Assert.Equal(409, json.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Zero_amount_is_rejected_with_400_not_500()
    {
        var response = await _client.PostAsJsonAsync("/api/payment-batches", Body((Guid.NewGuid().ToString(), 0m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("greater than zero", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Get_batch_returns_the_batch_with_its_payments_and_summary()
    {
        var key = Guid.NewGuid().ToString();
        var created = await _client.PostAsJsonAsync("/api/payment-batches", Body((key, 10.50m)));
        var batchId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("batchId").GetString();

        var response = await _client.GetAsync($"/api/payment-batches/{batchId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("succeeded").GetBoolean());

        var data = json.GetProperty("data");
        Assert.Equal(batchId, data.GetProperty("batchId").GetString());
        Assert.Equal("Pending", data.GetProperty("status").GetString());

        // The consumer is off in this test host, so the payment is still Pending with no attempts.
        var summary = data.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("total").GetInt32());
        Assert.Equal(1, summary.GetProperty("pending").GetInt32());

        var payment = Assert.Single(data.GetProperty("payments").EnumerateArray());
        Assert.StartsWith("PAY_", payment.GetProperty("paymentId").GetString());
        Assert.Equal(key, payment.GetProperty("idempotencyKey").GetString());
        Assert.Equal(10.50m, payment.GetProperty("amount").GetDecimal());
        Assert.Equal("GBP", payment.GetProperty("currency").GetString());
        Assert.Equal("Pending", payment.GetProperty("status").GetString());
        Assert.Equal(0, payment.GetProperty("attempts").GetInt32());
        Assert.Equal(JsonValueKind.Null, payment.GetProperty("bankReference").ValueKind);
    }

    [Fact]
    public async Task Get_unknown_batch_returns_404()
    {
        var response = await _client.GetAsync("/api/payment-batches/BAT_DOES_NOT_EXIST");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("succeeded").GetBoolean());
        Assert.Equal(404, json.GetProperty("code").GetInt32());
    }
}
