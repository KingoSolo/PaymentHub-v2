using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;

namespace PaymentHub.Tests.Integration;

// Starts MockBank in memory, using the test container database and no late-reply delay.
public class MockBankFactory : WebApplicationFactory<global::Program>
{
    private readonly string _connectionString;
    private readonly int _lateResponseSeconds;

    public MockBankFactory(string connectionString, int lateResponseSeconds = 0)
    {
        _connectionString = connectionString;
        _lateResponseSeconds = lateResponseSeconds;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration(config =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MockBankDb"] = _connectionString,
                ["MockBank:LateResponseSeconds"] = _lateResponseSeconds.ToString(),
            });
        });
    }
}
