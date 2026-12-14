using PaymentHub.Domain.Common;
using PaymentHub.Domain.Entities.Base;
using PaymentHub.Domain.Exceptions;
using System;

namespace PaymentHub.Domain.Entities
{
    // Written in the same transaction as the batch. A publisher later sends unpublished rows to RabbitMQ.
    public class OutboxMessage : EntityBase
    {
        // EF Core uses this constructor to load rows. Application code uses Create.
        private OutboxMessage()
        {
        }

        public string PaymentId { get; private set; }
        public string BatchId { get; private set; }
        public string Type { get; private set; }
        public string Payload { get; private set; }
        public DateTime? PublishedAt { get; private set; }

        public override void SetNewId()
        {
            Id = $"OUT_{CoreHelpers.CreateUlid(DateTimeOffset.UtcNow)}";
        }

        public static OutboxMessage Create(string paymentId, string batchId, string type, string payload)
        {
            if (string.IsNullOrWhiteSpace(paymentId)) throw new DomainException("Outbox message needs a payment id.");
            if (string.IsNullOrWhiteSpace(batchId)) throw new DomainException("Outbox message needs a batch id.");
            if (string.IsNullOrWhiteSpace(type)) throw new DomainException("Outbox message needs a type.");
            if (string.IsNullOrWhiteSpace(payload)) throw new DomainException("Outbox message needs a payload.");

            var message = new OutboxMessage { PaymentId = paymentId, BatchId = batchId, Type = type, Payload = payload };
            message.SetNewId();
            return message;
        }

        public void MarkPublished()
        {
            if (PublishedAt.HasValue)
            {
                throw new DomainException("Outbox message is already published.");
            }

            PublishedAt = DateTime.UtcNow;
        }
    }
}
