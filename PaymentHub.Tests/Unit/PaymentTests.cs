using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Exceptions;

namespace PaymentHub.Tests.Unit;

// Pure domain rules. No database and no Docker needed, so these run in milliseconds.
public class PaymentTests
{
    private static Payment NewPayment() =>
        Payment.Create(Guid.NewGuid().ToString(), 10.50m, "usd", "GB00ACC12345");

    [Fact]
    public void Create_sets_pending_status_uppercase_currency_and_lowercase_key()
    {
        var key = Guid.NewGuid();
        var payment = Payment.Create(key.ToString().ToUpperInvariant(), 10.50m, "usd", " GB00ACC12345 ");

        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal(key.ToString("D"), payment.IdempotencyKey);   // stored lowercase, one form only
        Assert.Equal("USD", payment.Currency);
        Assert.Equal("GB00ACC12345", payment.BeneficiaryAccount);
        Assert.StartsWith("PAY_", payment.Id);
        Assert.Equal(0, payment.Attempts);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public void Create_rejects_idempotency_key_that_is_not_a_guid(string key)
    {
        Assert.Throws<DomainException>(() => Payment.Create(key, 10m, "USD", "ACC"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Create_rejects_zero_or_negative_amount(decimal amount)
    {
        Assert.Throws<DomainException>(() => Payment.Create(Guid.NewGuid().ToString(), amount, "USD", "ACC"));
    }

    [Fact]
    public void Create_rejects_more_than_two_decimal_places()
    {
        Assert.Throws<DomainException>(() => Payment.Create(Guid.NewGuid().ToString(), 1.005m, "USD", "ACC"));
    }

    [Theory]
    [InlineData("US")]
    [InlineData("USDD")]
    [InlineData("U5D")]
    [InlineData("")]
    public void Create_rejects_currency_that_is_not_three_letters(string currency)
    {
        Assert.Throws<DomainException>(() => Payment.Create(Guid.NewGuid().ToString(), 10m, currency, "ACC"));
    }

    [Fact]
    public void Create_rejects_blank_beneficiary_account()
    {
        Assert.Throws<DomainException>(() => Payment.Create(Guid.NewGuid().ToString(), 10m, "USD", "   "));
    }

    [Fact]
    public void Claim_moves_pending_to_processing_and_counts_one_attempt()
    {
        var payment = NewPayment();

        payment.Claim();

        Assert.Equal(PaymentStatus.Processing, payment.Status);
        Assert.Equal(1, payment.Attempts);
        Assert.NotNull(payment.UpdatedAt);
    }

    [Fact]
    public void Claim_twice_is_rejected()
    {
        var payment = NewPayment();
        payment.Claim();

        Assert.Throws<DomainException>(() => payment.Claim());
    }

    [Fact]
    public void Complete_moves_processing_to_completed_and_stores_bank_reference()
    {
        var payment = NewPayment();
        payment.Claim();

        payment.Complete("BANK-123");

        Assert.Equal(PaymentStatus.Completed, payment.Status);
        Assert.Equal("BANK-123", payment.BankReference);
        Assert.True(payment.IsFinished);
    }

    [Fact]
    public void Complete_requires_a_bank_reference()
    {
        var payment = NewPayment();
        payment.Claim();

        Assert.Throws<DomainException>(() => payment.Complete(" "));
    }

    [Fact]
    public void Complete_on_pending_payment_is_rejected()
    {
        var payment = NewPayment();

        Assert.Throws<DomainException>(() => payment.Complete("BANK-123"));
    }

    [Fact]
    public void FailPermanently_moves_processing_to_failed()
    {
        var payment = NewPayment();
        payment.Claim();

        payment.FailPermanently("account closed");

        Assert.Equal(PaymentStatus.Failed, payment.Status);
        Assert.Equal("account closed", payment.LastError);
    }

    [Fact]
    public void RecordTransientFailure_returns_payment_to_pending_while_attempts_remain()
    {
        var payment = NewPayment();
        payment.Claim();

        payment.RecordTransientFailure("timeout");

        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal(1, payment.Attempts);
    }

    [Fact]
    public void RecordTransientFailure_fails_the_payment_after_max_attempts()
    {
        var payment = NewPayment();

        for (var i = 0; i < PaymentHub.Domain.Constant.PaymentRules.MaxAttempts; i++)
        {
            payment.Claim();
            payment.RecordTransientFailure("timeout");
        }

        Assert.Equal(PaymentStatus.Failed, payment.Status);
        Assert.Equal(3, payment.Attempts);
    }
}
