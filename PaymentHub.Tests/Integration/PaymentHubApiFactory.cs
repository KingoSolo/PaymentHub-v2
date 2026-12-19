using Microsoft.AspNetCore.Hosting;
using PaymentHub;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;

namespace PaymentHub.Tests.Integration;

// Starts the real app in memory, pointed at the test container instead of the connection string in appsettings.
// Migrations are not run here: Program.Main runs them, and this host skips Main. The fixture already migrates the database.
public class PaymentHubApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public PaymentHubApiFactory(string connectionString)
    {
        _connectionString = connectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Added as the last configuration layer so it overrides appsettings.json.
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(TestSecurity.Settings);
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DBConnectionString"] = _connectionString,
                // No publisher in HTTP tests, so they never send messages to a real broker.
                ["RabbitMq:PublisherEnabled"] = "false",
                ["RabbitMq:ConsumerEnabled"] = "false",
                ["Recovery:Enabled"] = "false",
            });
        });
    }
}
