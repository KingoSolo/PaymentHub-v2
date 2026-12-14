using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Settings;
using PaymentHub.Infrastructure.Banking;
using PaymentHub.Infrastructure.Processing;
using PaymentHub.Persistence;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;

namespace PaymentHub.Tests.Integration;

[Collection("postgres")]
public class StalePaymentRecoveryTests
{
    private readonly PostgresFixture _db;

    public StalePaymentRecoveryTests(PostgresFixture db) => _db = db;

    private static IOptions<RecoveryOptions> Options(int staleAfterSeconds = 120) =>
        Microsoft.Extensions.Options.Options.Create(new RecoveryOptions { StaleAfterSeconds = staleAfterSeconds });

    // Saves a batch with one payment, claims it, and then makes it look like its worker died long ago.
    private async Task<Payment> SaveStuckPaymentAsync(decimal amount, bool stale = true)
    {
        var payment = Payment.Create(Guid.NewGuid().ToString(), amount, "GBP", "GB29NWBK60161331926819");
        var batch = PaymentBatch.Create(new[] { payment });

        await using (var context = _db.CreateContext())
        {
            context.PaymentBatches.Add(batch);
            await context.SaveChangesAsync();
        }

        await using (var context = _db.CreateContext())
        {
            var stored = await context.Payments.SingleAsync(p => p.Id == payment.Id);
            stored.Claim();
            await context.SaveChangesAsync();
        }

        if (stale)
        {
            await using var context = _db.CreateContext();
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE payment_hub.payment SET updated_at = now() - interval '10 minutes' WHERE id = {payment.Id}");
        }
        return payment;
    }

    private async Task<PaymentStatus> ReadStatusAsync(string paymentId)
    {
        await using var context = _db.CreateContext();
        return (await context.Payments.AsNoTracking().SingleAsync(p => p.Id == paymentId)).Status;
    }

    private StalePaymentRecovery NewRecovery(IBankClient bank, IApplicationDbContext db, int staleAfterSeconds = 120) =>
        new(db, bank, new PaymentProcessor(db, bank), Options(staleAfterSeconds));

    [Fact]
    public async Task Stuck_payment_is_completed_exactly_once()
    {
        var payment = await SaveStuckPaymentAsync(10.00m);
        var bank = new FakeBank(_ => FakeBank.Success());

        await using var first = _db.CreateContext();
        var result = await NewRecovery(bank, first).RecoverAsync(payment.Id);

        await using var second = _db.CreateContext();
        var again = await NewRecovery(bank, second).RecoverAsync(payment.Id);

        Assert.Equal(ProcessOutcome.Successful, result.Outcome);
        Assert.Equal(ProcessOutcome.Skipped, again.Outcome);
        Assert.Equal(1, bank.Calls);
        Assert.Equal(PaymentStatus.Successful, await ReadStatusAsync(payment.Id));
    }

    [Fact]
    public async Task Payment_that_is_still_recent_is_left_alone()
    {
        var payment = await SaveStuckPaymentAsync(10.00m, stale: false);
        var bank = new FakeBank(_ => FakeBank.Success());

        await using var context = _db.CreateContext();
        var result = await NewRecovery(bank, context).RecoverAsync(payment.Id);

        Assert.Equal(ProcessOutcome.Skipped, result.Outcome);
        Assert.Equal(0, bank.Calls);
        Assert.Equal(PaymentStatus.Processing, await ReadStatusAsync(payment.Id));
    }

    [Fact]
    public async Task Bank_already_made_the_transfer_so_recovery_creates_no_second_one()
    {
        // The worker sent the transfer, then crashed before saving the answer. Simulate the bank having it.
        var payment = await SaveStuckPaymentAsync(12.34m);
        using var mockBank = new MockBankFactory(_db.ConnectionString);
        var mockBankClient = mockBank.CreateClient();
        var firstReply = await mockBankClient.PostAsJsonAsync("api/transfers", new
        {
            idempotencyKey = payment.IdempotencyKey,
            amount = 12.34m,
            currency = "GBP",
            beneficiaryAccount = "GB29NWBK60161331926819",
        });
        Assert.Equal(System.Net.HttpStatusCode.Created, firstReply.StatusCode);

        // Recovery re-sends with the same key. The bank returns the existing transfer.
        await using var context = _db.CreateContext();
        var result = await NewRecovery(new BankClient(mockBank.CreateClient()), context).RecoverAsync(payment.Id);

        Assert.Equal(ProcessOutcome.Successful, result.Outcome);
        Assert.Equal(PaymentStatus.Successful, await ReadStatusAsync(payment.Id));
        await using var bankRows = new PaymentHub.MockBank.Data.MockBankDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<PaymentHub.MockBank.Data.MockBankDbContext>()
                .UseNpgsql(_db.ConnectionString).Options);
        Assert.Equal(1, await bankRows.Transfers.CountAsync(t => t.IdempotencyKey == payment.IdempotencyKey));
    }

    [Fact]
    public async Task Recovery_racing_with_completion_leaves_exactly_one_final_result()
    {
        var payment = await SaveStuckPaymentAsync(10.00m);
        var slowBank = new FakeBank(_ => FakeBank.Success(), delayMilliseconds: 300);

        await using var recoveryContext = _db.CreateContext();
        await using var workerContext = _db.CreateContext();

        // Recovery is re-sending to the bank while the original worker records its own answer.
        var recovery = NewRecovery(slowBank, recoveryContext).RecoverAsync(payment.Id);
        var originalWorker = new PaymentProcessor(workerContext, slowBank)
            .RecordResultAsync(payment.Id, FakeBank.Success());

        var results = await Task.WhenAll(recovery, originalWorker);

        Assert.Single(results, r => r.Outcome == ProcessOutcome.Successful);
        Assert.Single(results, r => r.Outcome == ProcessOutcome.Skipped);
        Assert.Equal(PaymentStatus.Successful, await ReadStatusAsync(payment.Id));
    }
}
