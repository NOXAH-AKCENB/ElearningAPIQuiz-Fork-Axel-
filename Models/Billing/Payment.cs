using System.ComponentModel.DataAnnotations;
using ElearningAPI.Models.School;

namespace ElearningAPI.Models.Billing
{
    /// <summary>Paiement d'un abonnement via l'agrégateur (Fapshi). Sert aussi de reçu.</summary>
    public class Payment
    {
        public const string StatusPending = "PENDING";
        public const string StatusPaid = "PAID";
        public const string StatusFailed = "FAILED";
        public const string StatusExpired = "EXPIRED";

        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid UserId { get; set; }

        public Guid PlanId { get; set; }
        public SubscriptionPlan Plan { get; set; } = default!;
        [MaxLength(80)]
        public string PlanName { get; set; } = default!;
        public int DurationDays { get; set; }

        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;

        public int BasePrice { get; set; }
        public int Discount { get; set; }
        public int Amount { get; set; }

        [MaxLength(16)]
        public string Provider { get; set; } = "fapshi";
        [MaxLength(64)]
        public string? TransId { get; set; }
        [MaxLength(64)]
        public string? FinancialTransId { get; set; }
        [MaxLength(32)]
        public string? Medium { get; set; }

        [MaxLength(16)]
        public string Status { get; set; } = StatusPending;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? PaidAt { get; set; }
    }
}
