using PaymentHub.Infrastructure.Extension;
using Serilog;

namespace PaymentHub
{
    public class Startup
    {
        private readonly IConfigurationRoot configRoot;

        public Startup(IConfiguration configuration)
        {
            Log.Logger = new LoggerConfiguration().ReadFrom.Configuration(configuration).CreateLogger();
            Configuration = configuration;

            IConfigurationBuilder builder = new ConfigurationBuilder().SetBasePath(Directory.GetCurrentDirectory()).AddJsonFile("appsettings.json");
            configRoot = builder.Build();
        }

        public IConfiguration Configuration { get; }

        public void ConfigureServices(IServiceCollection services)
        {
            services.AddScopedServices();

            services.AddSingletonServices();

            services.AddDatabaseContext(Configuration, configRoot);

            services.AddMessaging(Configuration);

            services.AddBankClient(Configuration);

            services.AddSecurity(Configuration);

            services.AddInMemoryCache();

            services.AddSwaggerOpenAPI();

            services.AddCustomOptions();

            services.AddCustomControllers();

            services.AddRequestRateLimiter(Configuration);
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment env, ILoggerFactory log)
        {
            if (env.IsDevelopment())
            {
                app.ConfigureSwagger();
            }

            app.ConfigureCors(Configuration);

            app.ConfigureCustomExceptionMiddleware();

            log.AddSerilog();

            app.UseRouting();

            app.UseAuthentication();

            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
            });
        }
    }
}
