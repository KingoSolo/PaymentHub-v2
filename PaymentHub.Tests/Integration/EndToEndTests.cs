using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Enum;
using PaymentHub.MockBank.Data;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PaymentHub.Tests.Integration;

// One batch goes in over HTTP and must come out Successful, with no manual steps:
// API -> outbox -> RabbitMQ -> consumer -> MockBank -> database.
[Collection("postgres")]
public class EndToEndTests : IClassFixture<RabbitMqFixture>, IDisposable
{
    private readonly PostgresFixture _db;
    private readonly MockBankFactory _bank;
    private readonly PaymentHubEndToEndFactory _app;
    private readonly HttpClient _client;      // signed in as the Initiator
    private readonly HttpClient _authorizer;  // signed in as the Authorizer, who approves batches

    public EndToEndTests(PostgresFixture db, RabbitMqFixture rabbit)
    {
        _db = db;
        _bank = new MockBankFactory(db.ConnectionString);
        _bank.CreateClient();   // starts the in-memory bank so its handler exists
        _app = new PaymentHubEndToEndFactory(db.ConnectionString, rabbit.Factory, _bank.Server.CreateHandler());

        TestSecurity.SeedUsersAsync(_app.Services).GetAwaiter().GetResult();
        var anonymous = _app.CreateClient();
        _client = TestSecurity.WithToken(_app.CreateClient(), TestSecurity.LoginAsync(anonymous, "initiator").GetAwaiter().GetResult());
        _authorizer = TestSecurity.WithToken(_app.CreateClient(), TestSecurity.LoginAsync(anonymous, "authorizer").GetAwaiter().GetResult());
    }

    public void Dispose()
    {
        _client.Dispose();
        _authorizer.Dispose();
        _app.Dispose();
        _bank.Dispose();
    }

    [Fact]
    public async Task Batch_submitted_over_http_reaches_successful_through_the_queue_and_bank()
    {
        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        var body = new
        {
            payments = new[]
            {
                new { idempotencyKey = keys[0], amount = 50.00m, currency = "GBP", beneficiaryAccount = "GB29NWBK60161331926819" },
                new { idempotencyKey = keys[1], amount = 60.00m, currency = "GBP", beneficiaryAccount = "GB29NWBK60161331926819" },
            },
        };

        var response = await _client.PostAsJsonAsync("/api/payment-batches", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var batchId = (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("batchId").GetString();

        // The Authorizer approves the batch. Until then, nothing reaches the broker.
        var approved = await _authorizer.PostAsync($"/api/payment-batches/{batchId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        // Nothing else is started by hand. Wait until the whole pipeline has finished.
        var finished = await WaitForAsync(async () => await ReadBatchStatusAsync(batchId!) == BatchStatus.Successful);
        Assert.True(finished, "The batch did not reach Successful within 60 seconds.");

        await using var verify = _db.CreateContext();
        var payments = await verify.Payments.AsNoTracking().Where(p => p.BatchId == batchId).ToListAsync();
        Assert.All(payments, p =>
        {
            Assert.Equal(PaymentStatus.Successful, p.Status);
            Assert.Equal(1, p.Attempts);
            Assert.False(string.IsNullOrEmpty(p.BankReference));
        });

        // The bank holds exactly one transfer per payment.
        await using var bankRows = new MockBankDbContext(new DbContextOptionsBuilder<MockBankDbContext>()
            .UseNpgsql(_db.ConnectionString).Options);
        foreach (var key in keys)
        {
            Assert.Equal(1, await bankRows.Transfers.CountAsync(t => t.IdempotencyKey == key));
        }

        // Every outbox message for the batch was published.
        var outbox = await verify.OutboxMessages.AsNoTracking().Where(o => o.BatchId == batchId).ToListAsync();
        Assert.Equal(2, outbox.Count);
        Assert.All(outbox, o => Assert.NotNull(o.PublishedAt));
    }

    [Fact]
    public async Task Get_batch_after_processing_shows_the_persisted_statuses()
    {
        var successKey = Guid.NewGuid().ToString();
        var rejectedKey = Guid.NewGuid().ToString();   // amount ends .99, so MockBank rejects it
        var body = new
        {
            payments = new[]
            {
                new { idempotencyKey = successKey, amount = 50.00m, currency = "GBP", beneficiaryAccount = "GB29NWBK60161331926819" },
                new { idempotencyKey = rejectedKey, amount = 60.99m, currency = "GBP", beneficiaryAccount = "GB29NWBK60161331926819" },
            },
        };

        var created = await _client.PostAsJsonAsync("/api/payment-batches", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var batchId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("batchId").GetString();

        var approved = await _authorizer.PostAsync($"/api/payment-batches/{batchId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        // Poll the GET endpoint itself, so the test reads the same data a client would see.
        JsonElement data = default;
        var finished = await WaitForAsync(async () =>
        {
            var response = await _client.GetAsync($"/api/payment-batches/{batchId}");
            data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            return data.GetProperty("status").GetString() == "PartiallyFailed";
        });
        Assert.True(finished, "The batch did not reach PartiallyFailed within 60 seconds.");

        var summary = data.GetProperty("summary");
        Assert.Equal(2, summary.GetProperty("total").GetInt32());
        Assert.Equal(1, summary.GetProperty("successful").GetInt32());
        Assert.Equal(1, summary.GetProperty("failed").GetInt32());

        var payments = data.GetProperty("payments").EnumerateArray()
            .ToDictionary(p => p.GetProperty("idempotencyKey").GetString()!);

        var succeeded = payments[successKey];
        Assert.Equal("Successful", succeeded.GetProperty("status").GetString());
        Assert.Equal(1, succeeded.GetProperty("attempts").GetInt32());
        Assert.False(string.IsNullOrEmpty(succeeded.GetProperty("bankReference").GetString()));

        var rejected = payments[rejectedKey];
        Assert.Equal("Failed", rejected.GetProperty("status").GetString());
        Assert.Equal(1, rejected.GetProperty("attempts").GetInt32());
        Assert.Equal(JsonValueKind.Null, rejected.GetProperty("bankReference").ValueKind);
    }

    private async Task<BatchStatus> ReadBatchStatusAsync(string batchId)
    {
        await using var context = _db.CreateContext();
        return (await context.PaymentBatches.AsNoTracking().SingleAsync(b => b.Id == batchId)).Status;
    }

    private static async Task<bool> WaitForAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return true;
            await Task.Delay(250);
        }
        return false;
    }
}
