using PaymentHub.Persistence;
using System.Linq;

namespace PaymentHub.Core.Contract.Repository
{
    public interface IQuery<TOut>
    {
        IQueryable<TOut> Run(ApplicationDbContext dbContext);
    }
}
