using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Core.Services
{
    public interface IPaymentBatchService
    {
        // Saves the batch and its payments. Writes no processing outbox rows.
        Task<SubmitPaymentBatchResult> SubmitAsync(CreatePaymentBatchRequest request, string submittedBy, CancellationToken cancellationToken = default);

        // Reads the batch as stored now. Throws 404 when it does not exist or the requester cannot see it.
        Task<PaymentBatchDetailsResponse> GetAsync(string batchId, string requesterId, bool canSeeAll, CancellationToken cancellationToken = default);

        // AwaitingApproval -> Approved, and the processing outbox rows are written in the same transaction.
        Task<PaymentBatchDetailsResponse> ApproveAsync(string batchId, string approverId, CancellationToken cancellationToken = default);

        // AwaitingApproval -> Rejected. Cancels the batch's payments.
        Task<PaymentBatchDetailsResponse> RejectAsync(string batchId, string reason, string approverId, CancellationToken cancellationToken = default);
    }

    // Created = true when a new batch was saved; false when an identical earlier batch was returned.
    public record SubmitPaymentBatchResult(PaymentBatchResponse Batch, bool Created);
}
