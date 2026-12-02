using System.ComponentModel.DataAnnotations;

namespace ElearningAPI.Models.Billing
{
    /// <summary>Avantage obtenu par un parrain grâce à un filleul (une fois par type et par filleul).</summary>
    public class ReferralReward
    {
        public const string TypeSignup = "signup";
        public const string TypeSubscription = "subscription";

        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid ReferrerId { get; set; }
        public Guid FilleulId { get; set; }

        [MaxLength(16)]
        public string Type { get; set; } = TypeSignup;
        [MaxLength(200)]
        public string Description { get; set; } = default!;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
