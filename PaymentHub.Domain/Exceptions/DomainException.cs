using System;

namespace PaymentHub.Domain.Exceptions
{
    // Thrown when a business rule is broken, for example an illegal state change or an invalid amount.
    public class DomainException : Exception
    {
        public DomainException(string message) : base(message)
        {
        }
    }
}
