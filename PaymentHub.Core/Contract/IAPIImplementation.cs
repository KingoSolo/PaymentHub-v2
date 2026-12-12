using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using System.Threading.Tasks;

namespace PaymentHub.Core.Contract
{
    public interface IAPIImplementation
    {
        Task<SendMailResponse> SendMail(SendMailRequest request);
    }
}
