using Microsoft.EntityFrameworkCore;

namespace PaymentHub.Tests;

[Collection("postgres")]
public class DatabaseStartupTests
{
    private readonly PostgresFixture _db;

    public DatabaseStartupTests(PostgresFixture db) => _db = db;

    [Fact]
    public async Task Database_is_reachable_and_has_no_pending_migrations()
    {
        await using var context = _db.CreateContext();

        Assert.True(await context.Database.CanConnectAsync());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }
}
