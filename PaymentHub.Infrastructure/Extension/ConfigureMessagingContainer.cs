using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentHub.Domain.Settings;
using PaymentHub.Infrastructure.Messaging;
using PaymentHub.Infrastructure.Processing;

namespace PaymentHub.Infrastructure.Extension
{
    public static class ConfigureMessagingContainer
    {
        public static void AddMessaging(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<RabbitMqOptions>(configuration.GetSection("RabbitMq"));
            services.Configure<RecoveryOptions>(configuration.GetSection("Recovery"));
            services.AddSingleton<OutboxPublisher>();
            services.AddHostedService<OutboxPublisherService>();

            // Scoped: each message gets its own DbContext, as each request does.
            services.AddScoped<PaymentProcessor>();
            services.AddHostedService<PaymentConsumerService>();

            services.AddScoped<StalePaymentRecovery>();
            services.AddHostedService<PaymentRecoveryService>();
        }
    }
}
