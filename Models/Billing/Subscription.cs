using System.ComponentModel.DataAnnotations;
using ElearningAPI.Models.School;

namespace ElearningAPI.Models.Billing
{
    /// <summary>
    /// Période d'abonnement d'un élève à UNE filière (niveau). Les périodes se suivent :
    /// un renouvellement commence à la fin de la période en cours.
    /// </summary>
    public class Subscription
    {
        public const string SourcePayment = "payment";
        public const string SourceReferral = "referral";
        public const string SourceAdmin = "admin";
        public const string SourceInstitution = "institution";

        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid UserId { get; set; }

        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;

        public DateTime StartsAt { get; set; }
        public DateTime EndsAt { get; set; }

        [MaxLength(16)]
        public string Source { get; set; } = SourcePayment;
        public Guid? PaymentId { get; set; }
        /// <summary>Établissement qui offre cet abonnement (source « institution »).</summary>
        public Guid? InstitutionId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
