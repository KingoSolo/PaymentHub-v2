using PaymentHub.Core.Contract;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using PaymentHub.Core.Extension;
using PaymentHub.Domain.Settings;
using Microsoft.Extensions.Options;
using System.Threading.Tasks;

namespace PaymentHub.Core.Implementation
{
    public class NotificationService : INotificationService
    {
        private readonly IAPIImplementation _apiCall;
        private readonly AdminOptions _adminOptions;

        public NotificationService(IAPIImplementation apiCall,
            IOptions<AdminOptions> adminOptions)
        {
            _apiCall = apiCall;
            _adminOptions = adminOptions.Value;
        }

        /**
         * GENERAL COMMENTS ON THIS SERVICE
         * 
        **/
        public async Task<SendMailResponse> SendPasswordResetToken(string userName, string url, string firstName, string email)
        {
            var emailRequest = new SendMailRequest()
            {
                from = _adminOptions.BroadcastEmail,
                to = email,
                subject = "PaymentHub Admin Password Reset Token",
                mailMessage = EmailTemplates.GetPasswordResetEmail(userName, firstName, url)
            };

            return await _apiCall.SendMail(emailRequest);
        }
    }
}
