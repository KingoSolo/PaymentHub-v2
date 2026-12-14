using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Exceptions;
using System.Globalization;

namespace PaymentHub.Tests.Unit;

// Pure domain rules. No database, no Docker.
public class PaymentRulesTests
{
    [Fact]
    public void Create_stores_uppercase_currency_lowercase_key_and_pending_status()
    {
        var key = Guid.NewGuid();
        var payment = Payment.Create(key.ToString().ToUpperInvariant(), 10.50m, "usd", " GB00ACC12345 ");

        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal(key.ToString("D"), payment.IdempotencyKey);
        Assert.Equal("USD", payment.Currency);
        Assert.Equal("GB00ACC12345", payment.BeneficiaryAccount);
        Assert.StartsWith("PAY_", payment.Id);
    }

    [Theory]
    [InlineData("not-a-guid", "10", "USD", "ACC")]   // key must be a GUID
    [InlineData("GUID", "0", "USD", "ACC")]          // amount must be above zero
    [InlineData("GUID", "1.005", "USD", "ACC")]      // at most two decimal places
    [InlineData("GUID", "10", "US", "ACC")]          // currency is three letters
    [InlineData("GUID", "10", "USD", "  ")]          // account is required
    public void Create_rejects_invalid_input(string key, string amount, string currency, string account)
    {
        var realKey = key == "GUID" ? Guid.NewGuid().ToString() : key;

        Assert.Throws<DomainException>(() =>
            Payment.Create(realKey, decimal.Parse(amount, CultureInfo.InvariantCulture), currency, account));
    }

    [Fact]
    public void Payment_that_fails_transiently_three_times_becomes_failed()
    {
        var payment = Payment.Create(Guid.NewGuid().ToString(), 10m, "USD", "ACC");

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            payment.Claim();
            payment.RecordTransientFailure("timeout");
        }

        Assert.Equal(PaymentStatus.Failed, payment.Status);
        Assert.Equal(3, payment.Attempts);
    }

    [Fact]
    public void Claimed_payment_can_be_completed_with_a_bank_reference()
    {
        var payment = Payment.Create(Guid.NewGuid().ToString(), 10m, "USD", "ACC");
        payment.Claim();

        payment.MarkSuccessful("BANK-123");

        Assert.Equal(PaymentStatus.Successful, payment.Status);
        Assert.Equal("BANK-123", payment.BankReference);
        Assert.Throws<DomainException>(() => payment.Claim());   // a finished payment cannot be claimed again
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void Batch_rejects_zero_payments_or_more_than_1000(int count)
    {
        var payments = Enumerable.Range(0, count)
            .Select(_ => Payment.Create(Guid.NewGuid().ToString(), 5m, "EUR", "ACC"))
            .ToList();

        Assert.Throws<DomainException>(() => PaymentBatch.Create(payments));
    }

    [Fact]
    public void Batch_status_is_partially_failed_when_all_finished_with_mixed_results()
    {
        var payments = new[]
        {
            Payment.Create(Guid.NewGuid().ToString(), 5m, "EUR", "ACC"),
            Payment.Create(Guid.NewGuid().ToString(), 5m, "EUR", "ACC"),
        };
        var batch = PaymentBatch.Create(payments);
        payments[0].Claim(); payments[0].MarkSuccessful("REF");
        payments[1].Claim(); payments[1].FailPermanently("rejected");

        batch.RecalculateStatus();

        Assert.Equal(BatchStatus.PartiallyFailed, batch.Status);
    }
}
