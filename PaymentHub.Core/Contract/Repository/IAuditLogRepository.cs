using PaymentHub.Domain.Entities;
using PaymentHub.Domain.Entities.Base;
using PaymentHub.Domain.Enum;
using System.Threading.Tasks;

namespace PaymentHub.Core.Contract.Repository
{
    public interface IAuditLogRepository : IRepository<AuditLog>
    {
        Task InsertAuditLog<T>(T oldEntity, T newEntity, AuditEventType eventType, string userId) where T : AuditableEntity;
    }
}
