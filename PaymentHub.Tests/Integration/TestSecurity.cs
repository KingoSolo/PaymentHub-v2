using PaymentHub.Infrastructure.Security;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace PaymentHub.Tests.Integration;

// Test-only settings and sign-in helpers. Every value here is fake and only used inside the test host.
public static class TestSecurity
{
    public const string Password = "Test-Password-1";

    public static IDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
    {
        ["JwtSettings:Key"] = "test-signing-key-only-for-automated-tests-0123456789abcdef",
        ["JwtSettings:Issuer"] = "PaymentHub",
        ["JwtSettings:Audience"] = "PaymentHub",
        ["DevSeed:Password"] = Password,
    };

    // Creates the three role users (initiator, authorizer, admin) in the test database.
    public static Task SeedUsersAsync(IServiceProvider services) => DevelopmentUsers.SeedAsync(services, Password);

    // Logs in through the real endpoint and returns the access token.
    public static async Task<string> LoginAsync(HttpClient client, string userName)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { username = userName, password = Password });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    public static HttpClient WithToken(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
