using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Banking
{
    // Calls MockBank over HTTP. It holds no state, so one instance can be shared.
    public class BankClient : IBankClient
    {
        private readonly HttpClient _http;

        public BankClient(HttpClient http)
        {
            _http = http;
        }

        public async Task<BankResult> TransferAsync(string idempotencyKey, decimal amount, string currency,
            string beneficiaryAccount, CancellationToken cancellationToken = default)
        {
            var body = new { idempotencyKey, amount, currency, beneficiaryAccount };

            try
            {
                using var response = await _http.PostAsJsonAsync("api/transfers", body, cancellationToken);
                var status = (int)response.StatusCode;

                // 201 = new transfer, 200 = the same transfer as before (idempotent replay).
                if (status == 200 || status == 201)
                {
                    var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
                    return new BankResult(BankOutcome.Successful, json.GetProperty("bankReference").GetString(), null);
                }

                // 422 = the bank refused. 409 = we reused a key with different details, which is our bug, so it is permanent too.
                if (status == 422 || status == 409)
                {
                    return new BankResult(BankOutcome.Rejected, null, $"Bank returned {status}.");
                }

                // Anything else (503, 500, ...) is treated as temporary.
                return new BankResult(BankOutcome.Transient, null, $"Bank returned {status}.");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The HTTP client's own timeout fired. We do not know whether the bank made the transfer.
                return new BankResult(BankOutcome.Transient, null, "Bank did not reply in time.");
            }
            catch (HttpRequestException ex)
            {
                // Connection refused or dropped mid-request. Again, the outcome is unknown.
                return new BankResult(BankOutcome.Transient, null, ex.Message);
            }
        }
    }
}
