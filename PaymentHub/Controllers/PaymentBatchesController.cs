using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using PaymentHub.Core.Services;
using PaymentHub.Domain.Common;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Controllers
{
    [ApiController]
    [Route("api/payment-batches")]
    public class PaymentBatchesController : ControllerBase
    {
        private readonly IPaymentBatchService _batches;

        public PaymentBatchesController(IPaymentBatchService batches)
        {
            _batches = batches;
        }

        // 201 Created for a new batch, 200 OK for an identical retry, 409 for a reused key with different content.
        [HttpPost]
        public async Task<IActionResult> Submit([FromBody] CreatePaymentBatchRequest request, CancellationToken cancellationToken)
        {
            var result = await _batches.SubmitAsync(request, cancellationToken);

            var body = new Response<PaymentBatchResponse>(result.Batch)
            {
                Code = result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK,
            };

            return result.Created
                ? StatusCode(StatusCodes.Status201Created, body)
                : Ok(body);
        }
    }
}
