using Microsoft.EntityFrameworkCore;
using PaymentHub.Infrastructure.Processing;
using PaymentHub.Persistence;
using RabbitMQ.Client;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Messaging
{
    // Sends unpublished outbox rows to RabbitMQ. It never calls MockBank.
    public class OutboxPublisher
    {
        private const int BatchSize = 100;

        // Returns how many messages were confirmed by RabbitMQ in this pass.
        // If publishing fails, the exception leaves the remaining rows unpublished, so the next pass retries them.
        public async Task<int> PublishPendingAsync(IApplicationDbContext db, IChannel channel, CancellationToken cancellationToken = default)
        {
            var pending = await db.OutboxMessages
                .Where(o => o.PublishedAt == null)
                .OrderBy(o => o.CreatedAt)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            var published = 0;
            foreach (var message in pending)
            {
                var properties = new BasicProperties
                {
                    Persistent = true,                 // survives a broker restart
                    MessageId = message.Id,            // lets consumers spot duplicates
                    Type = message.Type,
                    ContentType = "application/json",
                };

                // A retry goes through the retry queue, which waits 5 seconds before returning it.
                var (exchange, routingKey) = message.Type == PaymentProcessor.RetryMessageType
                    ? (RabbitMqTopology.RetryExchange, RabbitMqTopology.RetryRoutingKey)
                    : (RabbitMqTopology.PaymentsExchange, RabbitMqTopology.SubmittedRoutingKey);

                // mandatory: true makes RabbitMQ refuse a message that no queue can receive, instead of dropping it.
                // The confirm arrives only after RabbitMQ has taken responsibility for the message.
                await channel.BasicPublishAsync(
                    exchange,
                    routingKey,
                    mandatory: true,
                    basicProperties: properties,
                    body: Encoding.UTF8.GetBytes(message.Payload),
                    cancellationToken: cancellationToken);

                // Only now record it as published. A crash before this line means the message is sent again later.
                message.MarkPublished();
                await db.SaveChangesAsync(cancellationToken);
                published++;
            }

            return published;
        }
    }
}
