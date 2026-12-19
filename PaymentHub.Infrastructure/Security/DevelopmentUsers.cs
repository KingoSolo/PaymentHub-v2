using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PaymentHub.Domain.Constant;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Security
{
    // Development only. Creates the three roles and one user per role, so the API can be tried without a user screen.
    // The password comes from user secrets (DevSeed:Password). It is never written in code or committed.
    // Running it again is safe: existing roles and users are left as they are.
    public static class DevelopmentUsers
    {
        private static readonly (string UserName, string Role)[] Accounts =
        {
            ("initiator", RoleNames.Initiator),
            ("authorizer", RoleNames.Authorizer),
            ("admin", RoleNames.Admin),
        };

        public static async Task SeedAsync(IServiceProvider rootServices, string password)
        {
            // Identity services are scoped, so they must be resolved inside a scope, not from the root provider.
            using var scope = rootServices.CreateScope();
            var services = scope.ServiceProvider;
            var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
            var users = services.GetRequiredService<UserManager<IdentityUser>>();

            foreach (var roleName in new[] { RoleNames.Initiator, RoleNames.Authorizer, RoleNames.Admin })
            {
                if (!await roles.RoleExistsAsync(roleName))
                {
                    await CheckAsync(roles.CreateAsync(new IdentityRole(roleName)));
                }
            }

            foreach (var (userName, role) in Accounts)
            {
                var user = await users.FindByNameAsync(userName);
                if (user is null)
                {
                    user = new IdentityUser(userName);
                    await CheckAsync(users.CreateAsync(user, password));
                }

                if (!await users.IsInRoleAsync(user, role))
                {
                    await CheckAsync(users.AddToRoleAsync(user, role));
                }
            }
        }

        private static async Task CheckAsync(Task<IdentityResult> operation)
        {
            var result = await operation;
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("Development user setup failed: " +
                    string.Join("; ", result.Errors.Select(e => e.Description)));
            }
        }
    }
}
