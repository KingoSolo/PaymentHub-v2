using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PaymentHub.Domain.Entities.Base
{
    public class EntityBase : IEntityBase
    {
        [Column("id")]
        [Key]
        public string Id { get; set; }

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public virtual void SetNewId()
        {
            throw new NotImplementedException();
        }
    }
}
