using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;

namespace PaymentHub.Tests.Integration;

[Collection("postgres")]
public class PaymentPersistenceTests
{
    private readonly PostgresFixture _db;

    public PaymentPersistenceTests(PostgresFixture db) => _db = db;

    private static Payment NewPayment(string? key = null) =>
        Payment.Create(key ?? Guid.NewGuid().ToString(), 25.00m, "GBP", "GB29NWBK60161331926819");

    [Fact]
    public async Task Batch_with_payments_and_outbox_message_saves_and_reloads()
    {
        var payments = new[] { NewPayment(), NewPayment(), NewPayment() };
        var batch = PaymentBatch.Create(payments);
        var outbox = OutboxMessage.Create(payments[0].Id, "PaymentSubmitted", "{\"amount\":25.00}");

        await using (var writer = _db.CreateContext())
        {
            writer.PaymentBatches.Add(batch);
            writer.OutboxMessages.Add(outbox);
            await writer.SaveChangesAsync();
        }

        await using var reader = _db.CreateContext();
        var loaded = await reader.PaymentBatches
            .Include(b => b.Payments)
            .SingleAsync(b => b.Id == batch.Id);

        Assert.Equal(BatchStatus.Pending, loaded.Status);
        Assert.Equal(3, loaded.Payments.Count);
        Assert.All(loaded.Payments, p => Assert.Equal(PaymentStatus.Pending, p.Status));
        Assert.NotEqual(default, loaded.CreatedAt);

        var savedOutbox = await reader.OutboxMessages.SingleAsync(o => o.Id == outbox.Id);
        Assert.Null(savedOutbox.PublishedAt);
        Assert.Equal("PaymentSubmitted", savedOutbox.Type);
    }

    [Fact]
    public async Task Reloaded_payment_keeps_its_state_transitions()
    {
        var payment = NewPayment();
        var batch = PaymentBatch.Create(new[] { payment });

        await using (var writer = _db.CreateContext())
        {
            writer.PaymentBatches.Add(batch);
            await writer.SaveChangesAsync();
        }

        await using (var worker = _db.CreateContext())
        {
            var stored = await worker.Payments.SingleAsync(p => p.Id == payment.Id);
            stored.Claim();
            await worker.SaveChangesAsync();
        }

        await using var reader = _db.CreateContext();
        var reloaded = await reader.Payments.SingleAsync(p => p.Id == payment.Id);
        Assert.Equal(PaymentStatus.Processing, reloaded.Status);
        Assert.Equal(1, reloaded.Attempts);
        Assert.NotNull(reloaded.UpdatedAt);
    }

    [Fact]
    public async Task Same_idempotency_key_cannot_be_stored_twice()
    {
        var key = Guid.NewGuid().ToString();

        await using (var first = _db.CreateContext())
        {
            first.PaymentBatches.Add(PaymentBatch.Create(new[] { NewPayment(key) }));
            await first.SaveChangesAsync();
        }

        await using var second = _db.CreateContext();
        second.PaymentBatches.Add(PaymentBatch.Create(new[] { NewPayment(key) }));

        await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Transaction_rolls_back_batch_and_outbox_when_the_work_throws()
    {
        var payment = NewPayment();
        var batch = PaymentBatch.Create(new[] { payment });

        await using var context = _db.CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.ExecuteTransactionalAsync(async () =>
            {
                context.PaymentBatches.Add(batch);
                context.OutboxMessages.Add(OutboxMessage.Create(payment.Id, "PaymentSubmitted", "{}"));
                await context.SaveChangesAsync();

                throw new InvalidOperationException("simulated failure after writes");
            }));

        await using var reader = _db.CreateContext();
        Assert.False(await reader.PaymentBatches.AnyAsync(b => b.Id == batch.Id));
        Assert.False(await reader.OutboxMessages.AnyAsync(o => o.PaymentId == payment.Id));
    }
}
