using PaymentHub.Domain.Common;
using PaymentHub.Domain.Constant;
using PaymentHub.Domain.Entities.Base;
using PaymentHub.Domain.Enum;
using PaymentHub.Domain.Exceptions;
using System;
using System.Linq;

namespace PaymentHub.Domain.Entities
{
    public class Payment : EntityBase
    {
        // EF Core uses this constructor to load rows. Application code uses Create.
        private Payment()
        {
        }

        public string BatchId { get; private set; }
        public string IdempotencyKey { get; private set; }
        public decimal Amount { get; private set; }
        public string Currency { get; private set; }
        public string BeneficiaryAccount { get; private set; }
        public PaymentStatus Status { get; private set; }
        public int Attempts { get; private set; }
        public string LastError { get; private set; }
        public string BankReference { get; private set; }
        public DateTime? UpdatedAt { get; private set; }

        public bool IsFinished => Status == PaymentStatus.Successful || Status == PaymentStatus.Failed || Status == PaymentStatus.Cancelled;

        public override void SetNewId()
        {
            Id = $"PAY_{CoreHelpers.CreateUlid(DateTimeOffset.UtcNow)}";
        }

        public static Payment Create(string idempotencyKey, decimal amount, string currency, string beneficiaryAccount)
        {
            // The client makes the key (a GUID) so that a retried request sends the same key.
            if (!Guid.TryParse(idempotencyKey, out var key))
            {
                throw new DomainException("Idempotency key must be a GUID.");
            }

            if (amount <= 0)
            {
                throw new DomainException("Amount must be greater than zero.");
            }

            if (decimal.Round(amount, PaymentRules.AmountDecimalPlaces) != amount)
            {
                throw new DomainException($"Amount can have at most {PaymentRules.AmountDecimalPlaces} decimal places.");
            }

            if (string.IsNullOrWhiteSpace(currency)
                || currency.Length != PaymentRules.CurrencyCodeLength
                || !currency.All(char.IsLetter))
            {
                throw new DomainException("Currency must be a three-letter code, such as USD.");
            }

            if (string.IsNullOrWhiteSpace(beneficiaryAccount))
            {
                throw new DomainException("Beneficiary account is required.");
            }

            var payment = new Payment
            {
                IdempotencyKey = key.ToString("D"),   // one lowercase form, so the same GUID always matches
                Amount = amount,
                Currency = currency.ToUpperInvariant(),
                BeneficiaryAccount = beneficiaryAccount.Trim(),
                Status = PaymentStatus.Pending,
            };
            payment.SetNewId();
            return payment;
        }

        // Called only by PaymentBatch.Create, so a payment always belongs to a batch.
        internal void AttachTo(string batchId)
        {
            BatchId = batchId;
        }

        // Pending -> Processing. Each claim is one attempt.
        public void Claim()
        {
            RequireStatus(PaymentStatus.Pending, "claim");
            Status = PaymentStatus.Processing;
            Attempts++;
            Touch();
        }

        // Processing -> Successful. The bank accepted the payment.
        public void MarkSuccessful(string bankReference)
        {
            RequireStatus(PaymentStatus.Processing, "complete");
            if (string.IsNullOrWhiteSpace(bankReference))
            {
                throw new DomainException("A completed payment needs the bank's reference.");
            }

            Status = PaymentStatus.Successful;
            BankReference = bankReference;
            LastError = null;
            Touch();
        }

        // Keeps a Processing payment from looking stale. Recovery calls this before it re-sends to the bank.
        public void RenewLease()
        {
            RequireStatus(PaymentStatus.Processing, "renew the lease on");
            Touch();
        }

        // Processing -> Failed. The bank rejected the payment and retrying cannot help.
        public void FailPermanently(string error)
        {
            RequireStatus(PaymentStatus.Processing, "fail");
            Status = PaymentStatus.Failed;
            LastError = error;
            Touch();
        }

        // Pending -> Cancelled. The batch was rejected before this payment was ever sent.
        public void Cancel()
        {
            RequireStatus(PaymentStatus.Pending, "cancel");
            Status = PaymentStatus.Cancelled;
            Touch();
        }

        // Processing -> Pending while attempts remain, otherwise Processing -> Failed.
        public void RecordTransientFailure(string error)
        {
            RequireStatus(PaymentStatus.Processing, "record a transient failure on");
            LastError = error;
            Status = Attempts < PaymentRules.MaxAttempts ? PaymentStatus.Pending : PaymentStatus.Failed;
            Touch();
        }

        private void RequireStatus(PaymentStatus expected, string action)
        {
            if (Status != expected)
            {
                throw new DomainException($"Cannot {action} a payment that is {Status}.");
            }
        }

        private void Touch()
        {
            UpdatedAt = DateTime.UtcNow;
        }
    }
}
