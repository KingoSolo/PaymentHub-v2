using Microsoft.EntityFrameworkCore;
using PaymentHub.MockBank.Data;

var builder = WebApplication.CreateBuilder(args);

// Load user secrets in every environment (the same trap as PaymentHub).
builder.Configuration.AddUserSecrets<Program>(optional: true);

builder.Services.AddDbContext<MockBankDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("MockBankDb"), npgsql =>
        npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "mock_bank")));

builder.Services.AddControllers();

var app = builder.Build();

// Apply migrations before the bank starts answering requests.
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<MockBankDbContext>().Database.MigrateAsync();
}

app.MapControllers();
app.Run();

// Lets the test project start this host in memory.
public partial class Program
{
}
