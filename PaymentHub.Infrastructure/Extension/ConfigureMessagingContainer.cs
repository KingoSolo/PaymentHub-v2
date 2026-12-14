using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentHub.Domain.Settings;
using PaymentHub.Infrastructure.Messaging;

namespace PaymentHub.Infrastructure.Extension
{
    public static class ConfigureMessagingContainer
    {
        public static void AddMessaging(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<RabbitMqOptions>(configuration.GetSection("RabbitMq"));
            services.AddSingleton<OutboxPublisher>();
            services.AddHostedService<OutboxPublisherService>();
        }
    }
}
