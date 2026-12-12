using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Persistence;

namespace PaymentHub.Tests.Integration;

// Proves that SELECT ... FOR UPDATE makes a second worker wait for the first claim (DECISIONS D9).
[Collection("postgres")]
public class RowLockTests
{
    private readonly PostgresFixture _db;

    public RowLockTests(PostgresFixture db) => _db = db;

    [Fact]
    public async Task Second_worker_waits_for_first_claim_and_then_sees_processing()
    {
        var payment = Payment.Create(Guid.NewGuid().ToString(), 10m, "USD", "US12345678");
        await using (var seed = _db.CreateContext())
        {
            seed.PaymentBatches.Add(PaymentBatch.Create(new[] { payment }));
            await seed.SaveChangesAsync();
        }

        await using var workerA = _db.CreateContext();
        await using var workerB = _db.CreateContext();

        var aHasLock = new TaskCompletionSource();
        var releaseA = new TaskCompletionSource();
        var bRead = new TaskCompletionSource<PaymentStatus>();

        // Worker A locks the row, claims it, and keeps the transaction open until released.
        var taskA = workerA.ExecuteTransactionalAsync(async () =>
        {
            var locked = await LockPaymentAsync(workerA, payment.Id);
            locked.Claim();
            await workerA.SaveChangesAsync();
            aHasLock.TrySetResult();
            await releaseA.Task;
        });

        await aHasLock.Task;

        // Worker B tries to lock the same row and records what it sees.
        var taskB = workerB.ExecuteTransactionalAsync(async () =>
        {
            var locked = await LockPaymentAsync(workerB, payment.Id);
            bRead.TrySetResult(locked.Status);
            if (locked.Status == PaymentStatus.Pending)
            {
                locked.Claim();
                await workerB.SaveChangesAsync();
            }
        });

        try
        {
            // While A still holds the lock, B must not get past its read.
            var finished = await Task.WhenAny(bRead.Task, Task.Delay(TimeSpan.FromMilliseconds(500)));
            Assert.False(finished == bRead.Task, "Worker B read the row while worker A still held its lock.");
        }
        finally
        {
            releaseA.TrySetResult();
        }

        await Task.WhenAll(taskA, taskB);

        // B waited, then saw the claim A committed, so it did not claim the payment a second time.
        Assert.Equal(PaymentStatus.Processing, await bRead.Task);

        await using var reader = _db.CreateContext();
        var stored = await reader.Payments.SingleAsync(p => p.Id == payment.Id);
        Assert.Equal(PaymentStatus.Processing, stored.Status);
        Assert.Equal(1, stored.Attempts);
    }

    private static Task<Payment> LockPaymentAsync(ApplicationDbContext context, string paymentId) =>
        context.Payments
            .FromSqlInterpolated($"SELECT * FROM payment_hub.payment WHERE id = {paymentId} FOR UPDATE")
            .SingleAsync();
}
