using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaymentHub.MockBank.Data;

namespace PaymentHub.MockBank.Controllers;

public record CreateTransferRequest(string IdempotencyKey, decimal Amount, string Currency, string BeneficiaryAccount);

public record TransferResponse(string TransferId, string BankReference, string Status, string IdempotencyKey);

[ApiController]
[Route("api/transfers")]
public class TransfersController : ControllerBase
{
    private readonly MockBankDbContext _db;
    private readonly IConfiguration _configuration;

    public TransfersController(MockBankDbContext db, IConfiguration configuration)
    {
        _db = db;
        _configuration = configuration;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTransferRequest request, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(request.IdempotencyKey, out _) || request.Amount <= 0
            || string.IsNullOrWhiteSpace(request.Currency) || string.IsNullOrWhiteSpace(request.BeneficiaryAccount))
        {
            return BadRequest(new { error = "Invalid transfer request." });
        }

        // Same key already used? Return the stored result, or 409 if the details differ.
        var existing = await FindAsync(request.IdempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return ReplayOrConflict(existing, request);
        }

        var outcome = FailureRules.For(request.Amount);
        if (outcome == Outcome.Transient)
        {
            // Nothing is recorded, so a retry is a fresh attempt and may succeed.
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Bank temporarily unavailable." });
        }

        var transfer = new Transfer
        {
            Id = $"TRF_{Guid.NewGuid():N}",
            IdempotencyKey = request.IdempotencyKey,
            Amount = request.Amount,
            Currency = request.Currency.ToUpperInvariant(),
            BeneficiaryAccount = request.BeneficiaryAccount.Trim(),
            Status = outcome == Outcome.Rejected ? "Rejected" : "Successful",
            BankReference = $"BANK_{Guid.NewGuid():N}",
        };
        _db.Transfers.Add(transfer);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // An identical request saved first (the unique index rejected this one). Return what it stored.
            var winner = await FindAsync(request.IdempotencyKey, cancellationToken);
            if (winner is null) throw;
            return ReplayOrConflict(winner, request);
        }

        if (outcome == Outcome.LateSuccess)
        {
            // The transfer is already recorded. The caller may time out waiting, then retry and get the stored result.
            var delay = _configuration.GetValue<int>("MockBank:LateResponseSeconds");
            await Task.Delay(TimeSpan.FromSeconds(delay), cancellationToken);
        }

        return transfer.Status == "Rejected"
            ? StatusCode(StatusCodes.Status422UnprocessableEntity, Describe(transfer))
            : StatusCode(StatusCodes.Status201Created, Describe(transfer));
    }

    private Task<Transfer?> FindAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        _db.Transfers.AsNoTracking().SingleOrDefaultAsync(t => t.IdempotencyKey == idempotencyKey, cancellationToken);

    private IActionResult ReplayOrConflict(Transfer stored, CreateTransferRequest request)
    {
        var sameDetails = stored.Amount == request.Amount
            && stored.Currency == request.Currency.ToUpperInvariant()
            && stored.BeneficiaryAccount == request.BeneficiaryAccount.Trim();

        if (!sameDetails)
        {
            return Conflict(new { error = "Idempotency key was already used for different transfer details." });
        }

        // A repeat returns the stored result with 200 OK, and creates nothing new.
        return stored.Status == "Rejected"
            ? StatusCode(StatusCodes.Status422UnprocessableEntity, Describe(stored))
            : Ok(Describe(stored));
    }

    private static TransferResponse Describe(Transfer t) =>
        new(t.Id, t.BankReference, t.Status, t.IdempotencyKey);
}
