using System.ComponentModel.DataAnnotations;

namespace ElearningAPI.Models.Billing
{
    /// <summary>Formule d'abonnement (Pass Mensuel, Trimestriel, Annuel...). Prix en FCFA.</summary>
    public class SubscriptionPlan
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [MaxLength(80)]
        public string Name { get; set; } = default!;
        [MaxLength(300)]
        public string? Description { get; set; }
        public int DurationDays { get; set; }
        public int Price { get; set; }
        public int Order { get; set; }
        public bool IsActive { get; set; } = true;
    }
}
