using PaymentHub.Core.DTO.Response;
using System.Threading.Tasks;

namespace PaymentHub.Core.Contract
{
    public interface INotificationService
    {
        Task<SendMailResponse> SendPasswordResetToken(string userName, string url, string firstName, string email);
    }
}
