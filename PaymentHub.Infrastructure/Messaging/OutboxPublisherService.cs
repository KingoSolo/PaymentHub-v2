using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PaymentHub.Domain.Settings;
using PaymentHub.Persistence;
using RabbitMQ.Client;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Messaging
{
    // Background service: connects to RabbitMQ, then publishes outbox rows every second.
    // If the broker or the database is unavailable, it waits 5 seconds and starts again.
    public class OutboxPublisherService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly OutboxPublisher _publisher;
        private readonly RabbitMqOptions _options;
        private readonly ILogger<OutboxPublisherService> _logger;

        public OutboxPublisherService(IServiceScopeFactory scopes, OutboxPublisher publisher,
            IOptions<RabbitMqOptions> options, ILogger<OutboxPublisherService> logger)
        {
            _scopes = scopes;
            _publisher = publisher;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.PublisherEnabled)
            {
                _logger.LogInformation("Outbox publisher is disabled.");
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
                    _logger.LogError(ex, "Outbox publisher stopped. Retrying in 5 seconds.");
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
            _logger.LogInformation("Outbox publisher connected to RabbitMQ.");

            while (!stoppingToken.IsCancellationRequested)
            {
                // A new scope per pass gives each pass a fresh DbContext, as the rest of the app does.
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

                var published = await _publisher.PublishPendingAsync(db, channel, stoppingToken);
                if (published == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                }
            }
        }
    }
}
