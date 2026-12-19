using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using PaymentHub.Domain.Settings;
using PaymentHub.Infrastructure.Security;
using PaymentHub.Persistence;
using System;
using System.Text;

namespace PaymentHub.Infrastructure.Extension
{
    public static class ConfigureSecurityContainer
    {
        // Registers Identity (users, roles and password checks) and JWT bearer authentication.
        // AddIdentityCore is used instead of AddIdentity, because AddIdentity also turns on cookie sign-in.
        public static void AddSecurity(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddOptions<JwtSettings>().Bind(configuration.GetSection("JwtSettings"));

            services.AddIdentityCore<IdentityUser>(options =>
                {
                    options.Password.RequireNonAlphanumeric = false;
                    options.Lockout.AllowedForNewUsers = true;
                    options.Lockout.MaxFailedAccessAttempts = 5;
                    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                })
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<ApplicationDbContext>()
                .AddSignInManager();

            services.AddScoped<JwtTokenService>();

            var jwt = configuration.GetSection("JwtSettings").Get<JwtSettings>() ?? new JwtSettings();

            if (string.IsNullOrWhiteSpace(jwt.Key))
            {
                throw new InvalidOperationException("JwtSettings:Key is not set. Add it with dotnet user-secrets, never in appsettings.json.");
            }

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        ClockSkew = TimeSpan.Zero,
                        ValidIssuer = jwt.Issuer,
                        ValidAudience = jwt.Audience,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
                    };
                });

            services.AddAuthorization();
        }
    }
}
