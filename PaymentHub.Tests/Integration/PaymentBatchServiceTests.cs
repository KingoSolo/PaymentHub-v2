using Microsoft.EntityFrameworkCore;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.Exceptions;
using PaymentHub.Core.Services;
using PaymentHub.Domain.Exceptions;
using System.Net;

namespace PaymentHub.Tests.Integration;

// Decision 2 (DECISIONS D18): an identical retry returns the existing batch; a reused key with different content is a 409.
[Collection("postgres")]
public class PaymentBatchServiceTests
{
    private readonly PostgresFixture _db;

    public PaymentBatchServiceTests(PostgresFixture db) => _db = db;

    private static PaymentItemRequest Item(string key, decimal amount = 12.34m) => new()
    {
        IdempotencyKey = key,
        Amount = amount,
        Currency = "GBP",
        BeneficiaryAccount = "GB29NWBK60161331926819",
    };

    private static CreatePaymentBatchRequest Request(params PaymentItemRequest[] items) =>
        new() { Payments = items.ToList() };

    [Fact]
    public async Task New_request_creates_batch_and_one_outbox_message_per_payment()
    {
        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };

        SubmitPaymentBatchResult result;
        await using (var context = _db.CreateContext())
        {
            result = await new PaymentBatchService(context).SubmitAsync(Request(keys.Select(k => Item(k)).ToArray()));
        }

        Assert.True(result.Created);
        Assert.Equal(2, result.Batch.Payments.Count);

        await using var verify = _db.CreateContext();
        Assert.True(await verify.PaymentBatches.AnyAsync(b => b.Id == result.Batch.BatchId));
        foreach (var payment in result.Batch.Payments)
        {
            Assert.Equal(1, await verify.OutboxMessages.CountAsync(o => o.PaymentId == payment.PaymentId));
        }
    }

    [Fact]
    public async Task Identical_retry_returns_the_existing_batch_and_saves_nothing_new()
    {
        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        var request = Request(keys.Select(k => Item(k)).ToArray());

        SubmitPaymentBatchResult first;
        await using (var context = _db.CreateContext())
        {
            first = await new PaymentBatchService(context).SubmitAsync(request);
        }

        // A retry is a new request, so it gets a new DbContext, as the app does per request.
        SubmitPaymentBatchResult retry;
        await using (var context = _db.CreateContext())
        {
            retry = await new PaymentBatchService(context).SubmitAsync(request);
        }

        Assert.False(retry.Created);
        Assert.Equal(first.Batch.BatchId, retry.Batch.BatchId);

        await using var verify = _db.CreateContext();
        Assert.Equal(1, await verify.PaymentBatches.CountAsync(b => b.Id == first.Batch.BatchId));
        Assert.Equal(2, await verify.Payments.CountAsync(p => keys.Contains(p.IdempotencyKey)));
        Assert.Equal(2, await verify.OutboxMessages.CountAsync(o => first.Batch.Payments.Select(p => p.PaymentId).Contains(o.PaymentId)));
    }

    [Fact]
    public async Task Reused_key_with_a_different_amount_is_a_conflict()
    {
        var key = Guid.NewGuid().ToString();

        await using (var context = _db.CreateContext())
        {
            await new PaymentBatchService(context).SubmitAsync(Request(Item(key, 12.34m)));
        }

        await using var retry = _db.CreateContext();
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            new PaymentBatchService(retry).SubmitAsync(Request(Item(key, 99.99m))));

        Assert.Equal(HttpStatusCode.Conflict, ex.HttpStatusCode);
    }

    [Fact]
    public async Task Request_that_overlaps_an_existing_batch_partly_is_a_conflict()
    {
        var used = Guid.NewGuid().ToString();

        await using (var context = _db.CreateContext())
        {
            await new PaymentBatchService(context).SubmitAsync(Request(Item(used)));
        }

        await using var retry = _db.CreateContext();
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            new PaymentBatchService(retry).SubmitAsync(Request(Item(used), Item(Guid.NewGuid().ToString()))));

        Assert.Equal(HttpStatusCode.Conflict, ex.HttpStatusCode);
    }

}
