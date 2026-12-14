using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentHub.Infrastructure.Banking;
using System;

namespace PaymentHub.Infrastructure.Extension
{
    public static class ConfigureBankingContainer
    {
        public static void AddBankClient(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddHttpClient<IBankClient, BankClient>(client =>
            {
                client.BaseAddress = new Uri(configuration["BankApi:BaseUrl"] ?? "http://localhost:5066/");
                client.Timeout = TimeSpan.FromSeconds(15);   // the agreed timeout for the bank call
            });
        }
    }
}
