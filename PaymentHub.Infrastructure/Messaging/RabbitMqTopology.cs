using RabbitMQ.Client;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Messaging
{
    // Names of every exchange and queue, and the routes between them.
    //
    //   paymenthub.payments (exchange) --payment.submitted--> paymenthub.payments.process (queue)
    //        a rejected message (transient failure) is dead-lettered to:
    //   paymenthub.retry (exchange) --payment.retry--> paymenthub.payments.retry (queue, waits 5 s)
    //        when the wait ends, the message is dead-lettered back to paymenthub.payments.
    //   paymenthub.dead-letter (exchange) --payment.dead--> paymenthub.payments.dead-letter (queue)
    //        messages that cannot be processed at all are sent here by the consumer.
    public static class RabbitMqTopology
    {
        public const string PaymentsExchange = "paymenthub.payments";
        public const string RetryExchange = "paymenthub.retry";
        public const string DeadLetterExchange = "paymenthub.dead-letter";

        public const string ProcessQueue = "paymenthub.payments.process";
        public const string RetryQueue = "paymenthub.payments.retry";
        public const string DeadLetterQueue = "paymenthub.payments.dead-letter";

        public const string SubmittedRoutingKey = "payment.submitted";
        public const string RetryRoutingKey = "payment.retry";
        public const string DeadRoutingKey = "payment.dead";

        public const int RetryDelayMilliseconds = 5000;

        // Creates the topology. Declaring the same name again with the same arguments does nothing.
        public static async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken = default)
        {
            await channel.ExchangeDeclareAsync(PaymentsExchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);
            await channel.ExchangeDeclareAsync(RetryExchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);
            await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);

            // Rejected messages leave this queue through the retry exchange.
            await channel.QueueDeclareAsync(ProcessQueue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object>
                {
                    ["x-dead-letter-exchange"] = RetryExchange,
                    ["x-dead-letter-routing-key"] = RetryRoutingKey,
                }, cancellationToken: cancellationToken);
            await channel.QueueBindAsync(ProcessQueue, PaymentsExchange, SubmittedRoutingKey, cancellationToken: cancellationToken);

            // Messages wait here for RetryDelayMilliseconds, then return to the payments exchange.
            await channel.QueueDeclareAsync(RetryQueue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object>
                {
                    ["x-message-ttl"] = RetryDelayMilliseconds,
                    ["x-dead-letter-exchange"] = PaymentsExchange,
                    ["x-dead-letter-routing-key"] = SubmittedRoutingKey,
                }, cancellationToken: cancellationToken);
            await channel.QueueBindAsync(RetryQueue, RetryExchange, RetryRoutingKey, cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(DeadLetterQueue, durable: true, exclusive: false, autoDelete: false,
                cancellationToken: cancellationToken);
            await channel.QueueBindAsync(DeadLetterQueue, DeadLetterExchange, DeadRoutingKey, cancellationToken: cancellationToken);
        }
    }
}
