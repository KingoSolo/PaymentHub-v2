using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentHub.Infrastructure.Extension;
using System;
using System;

namespace PaymentHub
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var host = CreateHostBuilder(args).Build();

            // Apply pending migrations before the server starts. If this throws, the process exits.
            await host.Services.MigrateDatabaseAsync();

            // Development only: create the three roles and one user per role, using the password from user secrets.
            if (host.Services.GetRequiredService<IHostEnvironment>().IsDevelopment())
            {
                var password = host.Services.GetRequiredService<IConfiguration>()["DevSeed:Password"];
                if (string.IsNullOrEmpty(password))
                {
                    Console.WriteLine("DevSeed:Password is not set in user secrets, so the development users were not created.");
                }
                else
                {
                    await PaymentHub.Infrastructure.Security.DevelopmentUsers.SeedAsync(host.Services, password);
                }
            }

            await host.RunAsync();
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                // Load user secrets in every environment. By default they only load in Development,
                // so running without the Development setting silently ignored the database password.
                .ConfigureAppConfiguration(config => config.AddUserSecrets<Program>(optional: true))
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                });
    }
}
