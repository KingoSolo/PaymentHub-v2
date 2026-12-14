using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaymentHub.Domain.Settings;
using PaymentHub.Infrastructure.Processing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Messaging
{
    // Background service: reads payment messages and hands each one to PaymentProcessor.
    // A message is acknowledged only after the processor has committed its database changes.
    public class PaymentConsumerService : BackgroundService
    {
        private const ushort Prefetch = 10;

        private readonly IServiceScopeFactory _scopes;
        private readonly RabbitMqOptions _options;
        private readonly ILogger<PaymentConsumerService> _logger;

        public PaymentConsumerService(IServiceScopeFactory scopes, IOptions<RabbitMqOptions> options,
            ILogger<PaymentConsumerService> logger)
        {
            _scopes = scopes;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.ConsumerEnabled)
            {
                _logger.LogInformation("Payment consumer is disabled.");
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Payment consumer stopped. Reconnecting in 5 seconds.");
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
        }

        private async Task RunAsync(CancellationToken stoppingToken)
        {
            var factory = new ConnectionFactory
            {
                HostName = _options.HostName,
                Port = _options.Port,
                VirtualHost = _options.VirtualHost,
                UserName = _options.UserName,
                Password = _options.Password,
            };

            await using var connection = await factory.CreateConnectionAsync(stoppingToken);
            await using var channel = await connection.CreateChannelAsync(
                new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
                stoppingToken);

            await RabbitMqTopology.DeclareAsync(channel, stoppingToken);

            // At most 10 unacknowledged messages per consumer, so one slow bank call does not hold up the rest.
            await channel.BasicQosAsync(0, Prefetch, false, stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (sender, delivery) => HandleAsync(channel, delivery, stoppingToken);

            // autoAck: false means RabbitMQ keeps each message until we acknowledge or reject it.
            await channel.BasicConsumeAsync(RabbitMqTopology.ProcessQueue, autoAck: false, consumer: consumer,
                cancellationToken: stoppingToken);

            // Wait until the channel closes (then reconnect) or the service stops.
            var closed = new TaskCompletionSource();
            channel.ChannelShutdownAsync += (sender, args) =>
            {
                closed.TrySetResult();
                return Task.CompletedTask;
            };
            using var registration = stoppingToken.Register(() => closed.TrySetCanceled());
            await closed.Task;
        }

        private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
        {
            var body = Encoding.UTF8.GetString(delivery.Body.Span);

            string paymentId;
            try
            {
                paymentId = JsonDocument.Parse(body).RootElement.GetProperty("paymentId").GetString();
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // A message we cannot read will never succeed, so it goes to the dead-letter queue.
                _logger.LogWarning("Unreadable payment message {MessageId}. Sending to dead-letter.", delivery.BasicProperties.MessageId);
                await DeadLetterAsync(channel, delivery, stoppingToken);
                return;
            }

            try
            {
                using var scope = _scopes.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<PaymentProcessor>();
                var result = await processor.ProcessAsync(paymentId, stoppingToken);

                switch (result.Outcome)
                {
                    case ProcessOutcome.RetryLater:
                        // Rejected without requeue: RabbitMQ moves it to the retry queue, which returns it after 5 seconds.
                        await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, stoppingToken);
                        break;

                    case ProcessOutcome.NotFound:
                        await DeadLetterAsync(channel, delivery, stoppingToken);
                        break;

                    default:
                        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                        break;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // A database or unexpected error. The payment is either unchanged or left in Processing for recovery.
                _logger.LogError(ex, "Processing payment {PaymentId} failed. Sending the message to the retry queue.", paymentId);
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, stoppingToken);
            }
        }

        private static async Task DeadLetterAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
        {
            // The received properties are read-only, so copy the fields we keep into a new set.
            var received = delivery.BasicProperties;
            var properties = new BasicProperties
            {
                Persistent = true,
                MessageId = received.MessageId,
                Type = received.Type,
                ContentType = received.ContentType,
            };

            await channel.BasicPublishAsync(RabbitMqTopology.DeadLetterExchange, RabbitMqTopology.DeadRoutingKey,
                mandatory: true, basicProperties: properties, body: delivery.Body, cancellationToken: stoppingToken);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
        }
    }
}
