using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using PaymentHub.Core.Services;
using PaymentHub.Domain.Common;
using PaymentHub.Domain.Constant;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Controllers
{
    [ApiController]
    [Route("api/payment-batches")]
    [Authorize]
    public class PaymentBatchesController : ControllerBase
    {
        private readonly IPaymentBatchService _batches;

        public PaymentBatchesController(IPaymentBatchService batches)
        {
            _batches = batches;
        }

        // Initiators only. 201 for a new batch, 200 for an identical retry by the same Initiator, 409 for a reused key with different content.
        [HttpPost]
        [Authorize(Roles = RoleNames.Initiator)]
        public async Task<IActionResult> Submit([FromBody] CreatePaymentBatchRequest request, CancellationToken cancellationToken)
        {
            var result = await _batches.SubmitAsync(request, CurrentUserId, cancellationToken);

            var body = new Response<PaymentBatchResponse>(result.Batch)
            {
                Code = result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK,
            };

            return result.Created
                ? StatusCode(StatusCodes.Status201Created, body)
                : Ok(body);
        }

        // Any signed-in user. Authorizers and Admins see every batch; Initiators see only their own (others get 404).
        [HttpGet("{batchId}")]
        public async Task<IActionResult> Get(string batchId, CancellationToken cancellationToken)
        {
            var canSeeAll = User.IsInRole(RoleNames.Authorizer) || User.IsInRole(RoleNames.Admin);
            var batch = await _batches.GetAsync(batchId, CurrentUserId, canSeeAll, cancellationToken);

            return Ok(new Response<PaymentBatchDetailsResponse>(batch)
            {
                Code = StatusCodes.Status200OK,
            });
        }

        // Authorizers only. Moves the batch to Approved and writes its processing outbox rows in one transaction.
        [HttpPost("{batchId}/approve")]
        [Authorize(Roles = RoleNames.Authorizer)]
        public async Task<IActionResult> Approve(string batchId, CancellationToken cancellationToken)
        {
            var batch = await _batches.ApproveAsync(batchId, CurrentUserId, cancellationToken);

            return Ok(new Response<PaymentBatchDetailsResponse>(batch)
            {
                Code = StatusCodes.Status200OK,
            });
        }

        // Authorizers only. Moves the batch to Rejected and cancels its payments. Nothing is sent.
        [HttpPost("{batchId}/reject")]
        [Authorize(Roles = RoleNames.Authorizer)]
        public async Task<IActionResult> Reject(string batchId, [FromBody] RejectPaymentBatchRequest request, CancellationToken cancellationToken)
        {
            var batch = await _batches.RejectAsync(batchId, request?.Reason, CurrentUserId, cancellationToken);

            return Ok(new Response<PaymentBatchDetailsResponse>(batch)
            {
                Code = StatusCodes.Status200OK,
            });
        }

        // The user id from the token's subject claim, set when the user logged in.
        private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);
    }
}
