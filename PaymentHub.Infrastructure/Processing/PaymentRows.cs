using Microsoft.EntityFrameworkCore;
using PaymentHub.Domain.Entities;
using PaymentHub.Persistence;
using System.Threading;
using System.Threading.Tasks;

namespace PaymentHub.Infrastructure.Processing
{
    // Row locks used by the processing flow. Lock order is always payment, then batch (D9 / D19).
    public static class PaymentRows
    {
        // SELECT ... FOR UPDATE: other transactions that lock this row wait until this one ends.
        // After the lock is held, the row is reloaded. EF otherwise returns the copy it already tracks, which can be
        // older than the database (for example, a status this context read before another worker changed it).
        public static async Task<Payment> LockPaymentAsync(IApplicationDbContext db, string paymentId, CancellationToken cancellationToken)
        {
            var payment = await db.Payments
                .FromSqlInterpolated($"SELECT * FROM payment_hub.payment WHERE id = {paymentId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (payment is not null)
            {
                await db.Entry(payment).ReloadAsync(cancellationToken);
            }
            return payment;
        }

        public static async Task<PaymentBatch> LockBatchAsync(IApplicationDbContext db, string batchId, CancellationToken cancellationToken)
        {
            var batch = await db.PaymentBatches
                .FromSqlInterpolated($"SELECT * FROM payment_hub.payment_batch WHERE id = {batchId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (batch is not null)
            {
                await db.Entry(batch).ReloadAsync(cancellationToken);
            }
            return batch;
        }
    }
}
