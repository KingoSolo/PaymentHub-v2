using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentHub.Infrastructure.Banking;
using RabbitMQ.Client;
using System.Collections.Generic;
using System.Net.Http;
using PaymentHub;

namespace PaymentHub.Tests.Integration;

// The full PaymentHub with its publisher, consumer and real RabbitMQ and database.
// Only the bank is replaced: its HTTP calls go to MockBank running in memory, not over the network.
public class PaymentHubEndToEndFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly ConnectionFactory _rabbit;
    private readonly HttpMessageHandler _bankHandler;

    public PaymentHubEndToEndFactory(string connectionString, ConnectionFactory rabbit, HttpMessageHandler bankHandler)
    {
        _connectionString = connectionString;
        _rabbit = rabbit;
        _bankHandler = bankHandler;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(TestSecurity.Settings);
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DBConnectionString"] = _connectionString,
                ["RabbitMq:HostName"] = _rabbit.HostName,
                ["RabbitMq:Port"] = _rabbit.Port.ToString(),
                ["RabbitMq:VirtualHost"] = _rabbit.VirtualHost,
                ["RabbitMq:UserName"] = _rabbit.UserName,
                ["RabbitMq:Password"] = _rabbit.Password,
                ["RabbitMq:PublisherEnabled"] = "true",
                ["RabbitMq:ConsumerEnabled"] = "true",
                ["Recovery:Enabled"] = "false",
            });
        });

        builder.ConfigureTestServices(services =>
        {
            // Route the bank client's requests to the in-memory MockBank instead of the network.
            services.AddHttpClient<IBankClient, BankClient>()
                .ConfigurePrimaryHttpMessageHandler(() => _bankHandler);
        });
    }
}
