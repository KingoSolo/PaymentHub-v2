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
    private readonly HttpClient _client;

    public EndToEndTests(PostgresFixture db, RabbitMqFixture rabbit)
    {
        _db = db;
        _bank = new MockBankFactory(db.ConnectionString);
        _bank.CreateClient();   // starts the in-memory bank so its handler exists
        _app = new PaymentHubEndToEndFactory(db.ConnectionString, rabbit.Factory, _bank.Server.CreateHandler());
        _client = _app.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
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
