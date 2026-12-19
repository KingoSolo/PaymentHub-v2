using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PaymentHub.Domain.Constant;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PaymentHub.Tests.Integration;

// Full HTTP round trip: real routing, JSON, authentication, roles, exception middleware and database. No port is opened.
[Collection("postgres")]
public class PaymentBatchApiTests : IDisposable
{
    private readonly PaymentHubApiFactory _factory;
    private readonly HttpClient _anonymous;
    private readonly HttpClient _initiator;
    private readonly HttpClient _authorizer;
    private readonly HttpClient _admin;

    public PaymentBatchApiTests(PostgresFixture db)
    {
        _factory = new PaymentHubApiFactory(db.ConnectionString);
        TestSecurity.SeedUsersAsync(_factory.Services).GetAwaiter().GetResult();

        _anonymous = _factory.CreateClient();
        _initiator = TestSecurity.WithToken(_factory.CreateClient(), TestSecurity.LoginAsync(_anonymous, "initiator").GetAwaiter().GetResult());
        _authorizer = TestSecurity.WithToken(_factory.CreateClient(), TestSecurity.LoginAsync(_anonymous, "authorizer").GetAwaiter().GetResult());
        _admin = TestSecurity.WithToken(_factory.CreateClient(), TestSecurity.LoginAsync(_anonymous, "admin").GetAwaiter().GetResult());
    }

    public void Dispose()
    {
        _anonymous.Dispose();
        _initiator.Dispose();
        _authorizer.Dispose();
        _admin.Dispose();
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

    private async Task<string> CreateBatchAsync(HttpClient client, decimal amount = 10.50m)
    {
        var response = await client.PostAsJsonAsync("/api/payment-batches", Body((Guid.NewGuid().ToString(), amount)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("batchId").GetString()!;
    }

    private async Task<JsonElement> ReadDataAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("data");
    }

    [Fact]
    public async Task New_batch_returns_201_awaiting_approval_with_its_payment()
    {
        var key = Guid.NewGuid().ToString();

        var response = await _initiator.PostAsJsonAsync("/api/payment-batches", Body((key, 10.50m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("succeeded").GetBoolean());
        Assert.Equal(201, json.GetProperty("code").GetInt32());

        var data = json.GetProperty("data");
        Assert.StartsWith("BAT_", data.GetProperty("batchId").GetString());
        Assert.Equal("AwaitingApproval", data.GetProperty("authorizationStatus").GetString());
        Assert.Single(data.GetProperty("payments").EnumerateArray());
    }

    [Fact]
    public async Task Identical_retry_returns_200_with_the_same_batch_id()
    {
        var key = Guid.NewGuid().ToString();
        var body = Body((key, 10.50m));

        var first = await _initiator.PostAsJsonAsync("/api/payment-batches", body);
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("batchId").GetString();

        var retry = await _initiator.PostAsJsonAsync("/api/payment-batches", body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var retryId = (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("batchId").GetString();
        Assert.Equal(firstId, retryId);
    }

    [Fact]
    public async Task Reused_key_with_different_amount_returns_409()
    {
        var key = Guid.NewGuid().ToString();
        await _initiator.PostAsJsonAsync("/api/payment-batches", Body((key, 10.50m)));

        var response = await _initiator.PostAsJsonAsync("/api/payment-batches", Body((key, 99.00m)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("succeeded").GetBoolean());
        Assert.Equal(409, json.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Zero_amount_is_rejected_with_400_not_500()
    {
        var response = await _initiator.PostAsJsonAsync("/api/payment-batches", Body((Guid.NewGuid().ToString(), 0m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("greater than zero", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Get_batch_returns_the_batch_with_its_payments_and_summary()
    {
        var batchId = await CreateBatchAsync(_initiator);

        var response = await _initiator.GetAsync($"/api/payment-batches/{batchId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("succeeded").GetBoolean());

        var data = json.GetProperty("data");
        Assert.Equal(batchId, data.GetProperty("batchId").GetString());
        Assert.Equal("Pending", data.GetProperty("status").GetString());
        Assert.Equal("AwaitingApproval", data.GetProperty("authorizationStatus").GetString());

        // Nothing is processed before approval, so the payment is Pending with no attempts.
        var summary = data.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("total").GetInt32());
        Assert.Equal(1, summary.GetProperty("pending").GetInt32());

        var payment = Assert.Single(data.GetProperty("payments").EnumerateArray());
        Assert.StartsWith("PAY_", payment.GetProperty("paymentId").GetString());
        Assert.Equal(10.50m, payment.GetProperty("amount").GetDecimal());
        Assert.Equal("GBP", payment.GetProperty("currency").GetString());
        Assert.Equal("Pending", payment.GetProperty("status").GetString());
        Assert.Equal(0, payment.GetProperty("attempts").GetInt32());
        Assert.Equal(JsonValueKind.Null, payment.GetProperty("bankReference").ValueKind);
    }

    [Fact]
    public async Task Get_unknown_batch_returns_404()
    {
        var response = await _initiator.GetAsync("/api/payment-batches/BAT_DOES_NOT_EXIST");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("succeeded").GetBoolean());
        Assert.Equal(404, json.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Anonymous_request_is_rejected_with_401()
    {
        var response = await _anonymous.PostAsJsonAsync("/api/payment-batches", Body((Guid.NewGuid().ToString(), 10m)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authorizer_cannot_upload_a_batch()
    {
        var response = await _authorizer.PostAsJsonAsync("/api/payment-batches", Body((Guid.NewGuid().ToString(), 10m)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Initiator_cannot_approve_a_batch()
    {
        var batchId = await CreateBatchAsync(_initiator);

        var response = await _initiator.PostAsync($"/api/payment-batches/{batchId}/approve", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Authorizer_approves_a_batch_and_it_becomes_approved()
    {
        var batchId = await CreateBatchAsync(_initiator);

        var response = await _authorizer.PostAsync($"/api/payment-batches/{batchId}/approve", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await ReadDataAsync(response);
        Assert.Equal("Approved", data.GetProperty("authorizationStatus").GetString());
        Assert.Equal("Pending", data.GetProperty("status").GetString());   // approved, not yet processed
        Assert.False(string.IsNullOrEmpty(data.GetProperty("decidedBy").GetString()));
    }

    [Fact]
    public async Task Approving_twice_returns_409()
    {
        var batchId = await CreateBatchAsync(_initiator);
        await _authorizer.PostAsync($"/api/payment-batches/{batchId}/approve", null);

        var response = await _authorizer.PostAsync($"/api/payment-batches/{batchId}/approve", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Rejecting_without_a_reason_returns_400()
    {
        var batchId = await CreateBatchAsync(_initiator);

        var response = await _authorizer.PostAsJsonAsync($"/api/payment-batches/{batchId}/reject", new { reason = "  " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Rejecting_a_batch_cancels_its_payments()
    {
        var batchId = await CreateBatchAsync(_initiator);

        var response = await _authorizer.PostAsJsonAsync($"/api/payment-batches/{batchId}/reject", new { reason = "Duplicate of last week" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await ReadDataAsync(response);
        Assert.Equal("Cancelled", data.GetProperty("status").GetString());
        Assert.Equal("Rejected", data.GetProperty("authorizationStatus").GetString());
        Assert.Equal("Duplicate of last week", data.GetProperty("rejectionReason").GetString());
        Assert.Equal(1, data.GetProperty("summary").GetProperty("cancelled").GetInt32());
        Assert.Equal("Cancelled", Assert.Single(data.GetProperty("payments").EnumerateArray()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task An_initiator_cannot_see_another_initiators_batch()
    {
        var otherInitiator = await SecondInitiatorAsync();
        var batchId = await CreateBatchAsync(otherInitiator);

        var response = await _initiator.GetAsync($"/api/payment-batches/{batchId}");

        // 404, not 403, so the batch's existence is not revealed.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Admin_can_see_any_batch_but_cannot_decide_it()
    {
        var batchId = await CreateBatchAsync(_initiator);

        var read = await _admin.GetAsync($"/api/payment-batches/{batchId}");
        var decide = await _admin.PostAsync($"/api/payment-batches/{batchId}/approve", null);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, decide.StatusCode);
    }

    // A second Initiator, so the visibility rule can be tested. Created in the test database like the seeded users.
    private async Task<HttpClient> SecondInitiatorAsync()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            if (await users.FindByNameAsync("initiator2") is null)
            {
                var user = new IdentityUser("initiator2");
                await users.CreateAsync(user, TestSecurity.Password);
                await users.AddToRoleAsync(user, RoleNames.Initiator);
            }
        }

        var token = await TestSecurity.LoginAsync(_anonymous, "initiator2");
        return TestSecurity.WithToken(_factory.CreateClient(), token);
    }
}
