using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Core.Services
{
    public interface IPaymentBatchService
    {
        Task<SubmitPaymentBatchResult> SubmitAsync(CreatePaymentBatchRequest request, CancellationToken cancellationToken = default);

        // Reads the batch and its payments as they are stored now. Throws 404 when the batch does not exist.
        Task<PaymentBatchDetailsResponse> GetAsync(string batchId, CancellationToken cancellationToken = default);
    }

    // Created = true when a new batch was saved; false when an identical earlier batch was returned.
    public record SubmitPaymentBatchResult(PaymentBatchResponse Batch, bool Created);
}
