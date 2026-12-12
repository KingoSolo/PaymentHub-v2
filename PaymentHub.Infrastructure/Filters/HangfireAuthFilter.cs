using Hangfire.Dashboard;

namespace PaymentHub.Infrastructure.Filters
{
    public class HangfireAuthFilter : IDashboardAuthorizationFilter
    {
        public bool Authorize(DashboardContext context) => true;
    }
}
