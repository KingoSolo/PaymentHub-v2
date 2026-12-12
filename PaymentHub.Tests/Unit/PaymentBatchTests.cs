using PaymentHub.Domain.Constant;
using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Exceptions;

namespace PaymentHub.Tests.Unit;

public class PaymentBatchTests
{
    private static Payment NewPayment() =>
        Payment.Create(Guid.NewGuid().ToString(), 5m, "EUR", "DE89370400440532013000");

    private static List<Payment> NewPayments(int count) =>
        Enumerable.Range(0, count).Select(_ => NewPayment()).ToList();

    [Fact]
    public void Create_links_every_payment_to_the_batch_and_starts_pending()
    {
        var batch = PaymentBatch.Create(NewPayments(3));

        Assert.StartsWith("BAT_", batch.Id);
        Assert.Equal(BatchStatus.Pending, batch.Status);
        Assert.Equal(3, batch.Payments.Count);
        Assert.All(batch.Payments, p => Assert.Equal(batch.Id, p.BatchId));
    }

    [Fact]
    public void Create_rejects_an_empty_batch()
    {
        Assert.Throws<DomainException>(() => PaymentBatch.Create(new List<Payment>()));
    }

    [Fact]
    public void Create_accepts_exactly_the_maximum_batch_size()
    {
        var batch = PaymentBatch.Create(NewPayments(PaymentRules.MaxPaymentsPerBatch));

        Assert.Equal(PaymentRules.MaxPaymentsPerBatch, batch.Payments.Count);
    }

    [Fact]
    public void Create_rejects_more_than_the_maximum_batch_size()
    {
        Assert.Throws<DomainException>(() =>
            PaymentBatch.Create(NewPayments(PaymentRules.MaxPaymentsPerBatch + 1)));
    }

    [Fact]
    public void Create_rejects_duplicate_idempotency_keys_within_one_batch()
    {
        var first = NewPayment();
        var duplicate = Payment.Create(first.IdempotencyKey, 5m, "EUR", "DE89370400440532013000");

        Assert.Throws<DomainException>(() => PaymentBatch.Create(new[] { first, duplicate }));
    }

    [Fact]
    public void RecalculateStatus_is_processing_when_some_payments_started_and_some_are_open()
    {
        var payments = NewPayments(2);
        var batch = PaymentBatch.Create(payments);
        payments[0].Claim();

        batch.RecalculateStatus();

        Assert.Equal(BatchStatus.Processing, batch.Status);
    }

    [Fact]
    public void RecalculateStatus_is_completed_when_every_payment_completed()
    {
        var payments = NewPayments(2);
        var batch = PaymentBatch.Create(payments);
        foreach (var p in payments) { p.Claim(); p.Complete("REF"); }

        batch.RecalculateStatus();

        Assert.Equal(BatchStatus.Completed, batch.Status);
    }

    [Fact]
    public void RecalculateStatus_is_failed_when_every_payment_failed()
    {
        var payments = NewPayments(2);
        var batch = PaymentBatch.Create(payments);
        foreach (var p in payments) { p.Claim(); p.FailPermanently("rejected"); }

        batch.RecalculateStatus();

        Assert.Equal(BatchStatus.Failed, batch.Status);
    }

    [Fact]
    public void RecalculateStatus_is_partially_failed_when_all_finished_with_mixed_results()
    {
        var payments = NewPayments(2);
        var batch = PaymentBatch.Create(payments);
        payments[0].Claim(); payments[0].Complete("REF");
        payments[1].Claim(); payments[1].FailPermanently("rejected");

        batch.RecalculateStatus();

        Assert.Equal(BatchStatus.PartiallyFailed, batch.Status);
    }

    [Fact]
    public void RecalculateStatus_stays_processing_while_a_payment_is_back_to_pending_after_a_transient_failure()
    {
        var payments = NewPayments(2);
        var batch = PaymentBatch.Create(payments);
        payments[0].Claim(); payments[0].Complete("REF");
        payments[1].Claim(); payments[1].RecordTransientFailure("timeout");

        batch.RecalculateStatus();

        Assert.Equal(BatchStatus.Processing, batch.Status);
    }
}
