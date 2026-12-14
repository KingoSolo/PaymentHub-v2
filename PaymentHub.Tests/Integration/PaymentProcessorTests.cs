using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Infrastructure.Banking;
using PaymentHub.Infrastructure.Processing;
using PaymentHub.MockBank.Data;

namespace PaymentHub.Tests.Integration;

[Collection("postgres")]
public class PaymentProcessorTests
{
    private readonly PostgresFixture _db;

    public PaymentProcessorTests(PostgresFixture db) => _db = db;

    // Saves one batch with one payment per amount. Returns the batch id and the payment ids.
    private async Task<(string BatchId, string[] PaymentIds)> SaveBatchAsync(params decimal[] amounts)
    {
        var payments = amounts
            .Select(a => Payment.Create(Guid.NewGuid().ToString(), a, "GBP", "GB29NWBK60161331926819"))
            .ToArray();
        var batch = PaymentBatch.Create(payments);

        await using var context = _db.CreateContext();
        context.PaymentBatches.Add(batch);
        await context.SaveChangesAsync();
        return (batch.Id, payments.Select(p => p.Id).ToArray());
    }

    private async Task<(PaymentStatus Status, int Attempts)> ReadPaymentAsync(string paymentId)
    {
        await using var context = _db.CreateContext();
        var payment = await context.Payments.AsNoTracking().SingleAsync(p => p.Id == paymentId);
        return (payment.Status, payment.Attempts);
    }

    private async Task<BatchStatus> ReadBatchStatusAsync(string batchId)
    {
        await using var context = _db.CreateContext();
        return (await context.PaymentBatches.AsNoTracking().SingleAsync(b => b.Id == batchId)).Status;
    }

    private PaymentProcessor NewProcessor(FakeBank bank)
    {
        // One DbContext per processor, as one per message scope.
        return new PaymentProcessor(_db.CreateContext(), bank);
    }

    [Fact]
    public async Task Two_workers_racing_for_one_payment_produce_one_bank_call()
    {
        var (_, paymentIds) = await SaveBatchAsync(10.00m);
        var bank = new FakeBank(_ => FakeBank.Success(), delayMilliseconds: 300);   // slow bank: the second worker arrives mid-call

        var results = await Task.WhenAll(
            NewProcessor(bank).ProcessAsync(paymentIds[0]),
            NewProcessor(bank).ProcessAsync(paymentIds[0]));

        Assert.Equal(1, bank.Calls);
        Assert.Single(results, r => r.Outcome == ProcessOutcome.Successful);
        Assert.Single(results, r => r.Outcome == ProcessOutcome.Skipped);
        Assert.Equal((PaymentStatus.Successful, 1), await ReadPaymentAsync(paymentIds[0]));

        // A duplicate message after success is skipped and does not call the bank again.
        var duplicate = await NewProcessor(bank).ProcessAsync(paymentIds[0]);
        Assert.Equal(ProcessOutcome.Skipped, duplicate.Outcome);
        Assert.Equal(1, bank.Calls);
    }

    [Fact]
    public async Task Two_payments_in_one_batch_finishing_together_give_the_correct_batch_status()
    {
        var (batchId, paymentIds) = await SaveBatchAsync(10.00m, 20.99m);   // 20.99 is refused by the rule
        var bank = new FakeBank(amount => amount == 20.99m ? FakeBank.Rejected() : FakeBank.Success());

        var results = await Task.WhenAll(
            NewProcessor(bank).ProcessAsync(paymentIds[0]),
            NewProcessor(bank).ProcessAsync(paymentIds[1]));

        Assert.Contains(results, r => r.Outcome == ProcessOutcome.Successful);
        Assert.Contains(results, r => r.Outcome == ProcessOutcome.Rejected);
        Assert.Equal(BatchStatus.PartiallyFailed, await ReadBatchStatusAsync(batchId));
    }

    [Fact]
    public async Task Transient_failures_retry_until_the_third_attempt_then_fail()
    {
        var (batchId, paymentIds) = await SaveBatchAsync(10.00m);
        var bank = new FakeBank(_ => FakeBank.Transient());

        var first = await NewProcessor(bank).ProcessAsync(paymentIds[0]);
        var second = await NewProcessor(bank).ProcessAsync(paymentIds[0]);
        var third = await NewProcessor(bank).ProcessAsync(paymentIds[0]);

        Assert.Equal(ProcessOutcome.RetryLater, first.Outcome);
        Assert.Equal(ProcessOutcome.RetryLater, second.Outcome);
        Assert.Equal(ProcessOutcome.Failed, third.Outcome);
        Assert.Equal((PaymentStatus.Failed, 3), await ReadPaymentAsync(paymentIds[0]));
        Assert.Equal(BatchStatus.Failed, await ReadBatchStatusAsync(batchId));
    }

    [Fact]
    public async Task Bank_records_a_transfer_whose_reply_was_lost_and_the_retry_creates_no_second_one()
    {
        var (_, paymentIds) = await SaveBatchAsync(12.77m);   // .77: MockBank records the transfer, then replies late
        await using var mockBankDb = new MockBankDbContext(new DbContextOptionsBuilder<MockBankDbContext>()
            .UseNpgsql(_db.ConnectionString).Options);

        // Replies take 3 seconds; the first client gives up after 1 second.
        using var lateFactory = new MockBankFactory(_db.ConnectionString, lateResponseSeconds: 3);
        var impatient = lateFactory.CreateClient();
        impatient.Timeout = TimeSpan.FromSeconds(1);
        var firstBank = new BankClient(impatient);

        await using (var context = _db.CreateContext())
        {
            var first = await new PaymentProcessor(context, firstBank).ProcessAsync(paymentIds[0]);
            Assert.Equal(ProcessOutcome.RetryLater, first.Outcome);   // timed out: outcome unknown
        }

        // The retry comes in later and waits for the reply. MockBank returns the transfer it already recorded.
        var patientBank = new BankClient(lateFactory.CreateClient());
        var key = await ReadIdempotencyKeyAsync(paymentIds[0]);
        var second = await new PaymentProcessor(_db.CreateContext(), patientBank).ProcessAsync(paymentIds[0]);

        Assert.Equal(ProcessOutcome.Successful, second.Outcome);
        Assert.Equal((PaymentStatus.Successful, 2), await ReadPaymentAsync(paymentIds[0]));
        Assert.Equal(1, await mockBankDb.Transfers.CountAsync(t => t.IdempotencyKey == key));
    }

    private async Task<string> ReadIdempotencyKeyAsync(string paymentId)
    {
        await using var context = _db.CreateContext();
        return (await context.Payments.AsNoTracking().SingleAsync(p => p.Id == paymentId)).IdempotencyKey;
    }
}
