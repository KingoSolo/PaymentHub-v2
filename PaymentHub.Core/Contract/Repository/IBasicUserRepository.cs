using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Enum;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Core.Contract.Repository
{
    public interface IBasicUserRepository : IRepository<BasicUser>
    {
        Task<BasicUser> GetBasicUserByApiKey(string apiKey, CancellationToken cancellationToken, BasicAuthStatus? status = null);
    }
}
