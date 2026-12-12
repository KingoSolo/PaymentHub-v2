using PaymentHub.Infrastructure.Extension;

namespace PaymentHub
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var host = CreateHostBuilder(args).Build();

            // Apply pending migrations before the server starts. If this throws, the process exits.
            await host.Services.MigrateDatabaseAsync();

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
