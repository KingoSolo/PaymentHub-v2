using Microsoft.EntityFrameworkCore;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.Exceptions;
using PaymentHub.Core.Services;
using PaymentHub.Domain.Enum;
using System.Net;

namespace PaymentHub.Tests.Integration;

// Submission saves batch and payments only. Approval writes the processing outbox rows, in the same transaction.
[Collection("postgres")]
public class PaymentBatchServiceTests
{
    private const string Initiator = "initiator-user";
    private const string Authorizer = "authorizer-user";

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

    private async Task<SubmitPaymentBatchResult> SubmitAsync(CreatePaymentBatchRequest request, string submitter = Initiator)
    {
        await using var context = _db.CreateContext();
        return await new PaymentBatchService(context).SubmitAsync(request, submitter);
    }

    [Fact]
    public async Task Submission_saves_the_batch_awaiting_approval_with_no_processing_outbox_rows()
    {
        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };

        var result = await SubmitAsync(Request(keys.Select(k => Item(k)).ToArray()));

        Assert.True(result.Created);
        Assert.Equal(2, result.Batch.Payments.Count);

        await using var verify = _db.CreateContext();
        var batch = await verify.PaymentBatches.AsNoTracking().SingleAsync(b => b.Id == result.Batch.BatchId);
        Assert.Equal(AuthorizationStatus.AwaitingApproval, batch.AuthorizationStatus);
        Assert.Equal(BatchStatus.Pending, batch.Status);
        Assert.Equal(Initiator, batch.SubmittedBy);

        // Nothing may be sent before approval: no outbox row exists for any payment.
        foreach (var payment in result.Batch.Payments)
        {
            Assert.Equal(0, await verify.OutboxMessages.CountAsync(o => o.PaymentId == payment.PaymentId));
        }
    }

    [Fact]
    public async Task Identical_retry_by_the_same_initiator_returns_the_existing_batch_and_saves_nothing_new()
    {
        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        var request = Request(keys.Select(k => Item(k)).ToArray());

        var first = await SubmitAsync(request);
        var retry = await SubmitAsync(request);

        Assert.False(retry.Created);
        Assert.Equal(first.Batch.BatchId, retry.Batch.BatchId);

        await using var verify = _db.CreateContext();
        Assert.Equal(1, await verify.PaymentBatches.CountAsync(b => b.Id == first.Batch.BatchId));
        Assert.Equal(2, await verify.Payments.CountAsync(p => keys.Contains(p.IdempotencyKey)));
    }

    [Fact]
    public async Task Identical_request_from_a_different_initiator_is_a_conflict()
    {
        var request = Request(Item(Guid.NewGuid().ToString()));
        await SubmitAsync(request, Initiator);

        var ex = await Assert.ThrowsAsync<ApiException>(() => SubmitAsync(request, "someone-else"));

        Assert.Equal(HttpStatusCode.Conflict, ex.HttpStatusCode);
    }

    [Fact]
    public async Task Reused_key_with_a_different_amount_is_a_conflict()
    {
        var key = Guid.NewGuid().ToString();
        await SubmitAsync(Request(Item(key, 12.34m)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => SubmitAsync(Request(Item(key, 99.99m))));

        Assert.Equal(HttpStatusCode.Conflict, ex.HttpStatusCode);
    }

    [Fact]
    public async Task Request_that_overlaps_an_existing_batch_partly_is_a_conflict()
    {
        var used = Guid.NewGuid().ToString();
        await SubmitAsync(Request(Item(used)));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            SubmitAsync(Request(Item(used), Item(Guid.NewGuid().ToString()))));

        Assert.Equal(HttpStatusCode.Conflict, ex.HttpStatusCode);
    }

    [Fact]
    public async Task Approval_marks_the_batch_approved_and_writes_one_outbox_row_per_payment()
    {
        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        var submitted = await SubmitAsync(Request(keys.Select(k => Item(k)).ToArray()));

        await using (var context = _db.CreateContext())
        {
            await new PaymentBatchService(context).ApproveAsync(submitted.Batch.BatchId, Authorizer);
        }

        await using var verify = _db.CreateContext();
        var batch = await verify.PaymentBatches.AsNoTracking().SingleAsync(b => b.Id == submitted.Batch.BatchId);
        Assert.Equal(AuthorizationStatus.Approved, batch.AuthorizationStatus);
        Assert.Equal(BatchStatus.Pending, batch.Status);   // nothing processed yet
        Assert.Equal(Authorizer, batch.DecidedBy);
        Assert.NotNull(batch.DecidedAt);

        foreach (var payment in submitted.Batch.Payments)
        {
            Assert.Equal(1, await verify.OutboxMessages.CountAsync(o => o.PaymentId == payment.PaymentId && o.PublishedAt == null));
        }
    }

    [Fact]
    public async Task The_uploader_cannot_approve_their_own_batch()
    {
        var submitted = await SubmitAsync(Request(Item(Guid.NewGuid().ToString())), Initiator);

        await using var context = _db.CreateContext();
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            new PaymentBatchService(context).ApproveAsync(submitted.Batch.BatchId, Initiator));

        Assert.Equal(HttpStatusCode.Forbidden, ex.HttpStatusCode);
    }

    [Fact]
    public async Task A_batch_cannot_be_decided_twice()
    {
        var submitted = await SubmitAsync(Request(Item(Guid.NewGuid().ToString())));
        await using (var context = _db.CreateContext())
        {
            await new PaymentBatchService(context).ApproveAsync(submitted.Batch.BatchId, Authorizer);
        }

        await using var again = _db.CreateContext();
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            new PaymentBatchService(again).RejectAsync(submitted.Batch.BatchId, "too late", Authorizer));

        Assert.Equal(HttpStatusCode.Conflict, ex.HttpStatusCode);
    }

    [Fact]
    public async Task Rejection_cancels_every_payment_and_writes_no_outbox_rows()
    {
        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        var submitted = await SubmitAsync(Request(keys.Select(k => Item(k)).ToArray()));

        await using (var context = _db.CreateContext())
        {
            await new PaymentBatchService(context).RejectAsync(submitted.Batch.BatchId, "Amount is wrong", Authorizer);
        }

        await using var verify = _db.CreateContext();
        var batch = await verify.PaymentBatches.AsNoTracking().Include(b => b.Payments)
            .SingleAsync(b => b.Id == submitted.Batch.BatchId);
        Assert.Equal(AuthorizationStatus.Rejected, batch.AuthorizationStatus);
        Assert.Equal(BatchStatus.Cancelled, batch.Status);
        Assert.Equal("Amount is wrong", batch.RejectionReason);
        Assert.All(batch.Payments, p => Assert.Equal(PaymentStatus.Cancelled, p.Status));

        foreach (var payment in submitted.Batch.Payments)
        {
            Assert.Equal(0, await verify.OutboxMessages.CountAsync(o => o.PaymentId == payment.PaymentId));
        }
    }

    [Fact]
    public async Task A_failure_during_approval_rolls_back_the_approval()
    {
        // Simulates the outbox insert failing inside the approval transaction. A database trigger raises an error
        // on every insert into the outbox table. It is removed in the finally block, so other tests are not affected.
        var submitted = await SubmitAsync(Request(Item(Guid.NewGuid().ToString())));

        await using (var setup = _db.CreateContext())
        {
            await setup.Database.ExecuteSqlRawAsync(@"
                CREATE OR REPLACE FUNCTION payment_hub.fail_outbox_insert() RETURNS trigger AS $$
                BEGIN RAISE EXCEPTION 'simulated outbox failure'; END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER fail_outbox_insert BEFORE INSERT ON payment_hub.outbox_message
                FOR EACH ROW EXECUTE FUNCTION payment_hub.fail_outbox_insert();");
        }

        try
        {
            await using var context = _db.CreateContext();
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new PaymentBatchService(context).ApproveAsync(submitted.Batch.BatchId, Authorizer));
        }
        finally
        {
            await using var cleanup = _db.CreateContext();
            await cleanup.Database.ExecuteSqlRawAsync(
                "DROP TRIGGER IF EXISTS fail_outbox_insert ON payment_hub.outbox_message;");
        }

        // The approval must not have stuck: the batch is still awaiting approval, and no outbox rows exist.
        await using var verify = _db.CreateContext();
        var batch = await verify.PaymentBatches.AsNoTracking().SingleAsync(b => b.Id == submitted.Batch.BatchId);
        Assert.Equal(AuthorizationStatus.AwaitingApproval, batch.AuthorizationStatus);
        Assert.Null(batch.DecidedBy);
        Assert.Equal(0, await verify.OutboxMessages.CountAsync(o => o.BatchId == submitted.Batch.BatchId));
    }
}
