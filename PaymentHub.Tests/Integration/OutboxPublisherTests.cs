using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Entities;
using PaymentHub.Infrastructure.Messaging;
using RabbitMQ.Client;

namespace PaymentHub.Tests.Integration;

[Collection("postgres")]
public class OutboxPublisherTests : IClassFixture<RabbitMqFixture>
{
    private readonly PostgresFixture _db;
    private readonly RabbitMqFixture _rabbit;

    public OutboxPublisherTests(PostgresFixture db, RabbitMqFixture rabbit)
    {
        _db = db;
        _rabbit = rabbit;
    }

    // Saves one batch and returns its outbox row, the way the ingestion service does.
    private async Task<OutboxMessage> SaveOutboxRowAsync()
    {
        var payment = Payment.Create(Guid.NewGuid().ToString(), 10m, "GBP", "GB29NWBK60161331926819");
        var batch = PaymentBatch.Create(new[] { payment });
        var outbox = OutboxMessage.Create(payment.Id, batch.Id, "PaymentSubmitted", "{}");

        await using var context = _db.CreateContext();
        context.PaymentBatches.Add(batch);
        context.OutboxMessages.Add(outbox);
        await context.SaveChangesAsync();
        return outbox;
    }

    [Fact]
    public async Task Pending_outbox_message_reaches_the_queue_once_and_is_then_marked_published()
    {
        var outbox = await SaveOutboxRowAsync();
        await using var connection = await _rabbit.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
        await RabbitMqTopology.DeclareAsync(channel);

        // Run passes until nothing is left, so this test does not depend on earlier tests' rows.
        var publisher = new OutboxPublisher();
        await using (var db = _db.CreateContext())
        {
            while (await publisher.PublishPendingAsync(db, channel) > 0) { }
        }

        await using (var verify = _db.CreateContext())
        {
            var row = await verify.OutboxMessages.SingleAsync(o => o.Id == outbox.Id);
            Assert.NotNull(row.PublishedAt);
        }

        // Read the whole queue and count copies of our message id: exactly one.
        var copies = 0;
        while (await channel.BasicGetAsync(RabbitMqTopology.ProcessQueue, autoAck: true) is { } message)
        {
            if (message.BasicProperties.MessageId == outbox.Id) copies++;
        }
        Assert.Equal(1, copies);
    }

    [Fact]
    public async Task Row_stays_unpublished_when_publishing_fails()
    {
        var outbox = await SaveOutboxRowAsync();
        await using var connection = await _rabbit.ConnectAsync();
        var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
        await RabbitMqTopology.DeclareAsync(channel);

        // Closing the channel makes the next publish fail, as it would if the broker link dropped.
        await channel.CloseAsync();
        await channel.DisposeAsync();

        var publisher = new OutboxPublisher();
        await using (var db = _db.CreateContext())
        {
            await Assert.ThrowsAnyAsync<Exception>(() => publisher.PublishPendingAsync(db, channel));
        }

        await using var verify = _db.CreateContext();
        var row = await verify.OutboxMessages.SingleAsync(o => o.Id == outbox.Id);
        Assert.Null(row.PublishedAt);
    }
}
