using System.ComponentModel.DataAnnotations;

namespace ElearningAPI.Models.Billing
{
    /// <summary>
    /// Ressource débloquée par un élève sur son pack découverte (compte gratuit).
    /// Une ressource déjà débloquée reste accessible sans consommer de nouveau quota.
    /// </summary>
    public class ResourceAccess
    {
        public const string TypeEpreuve = "epreuve";   // épreuve non corrigée
        public const string TypeCorrige = "corrige";   // épreuve corrigée
        public const string TypeQuiz = "quiz";

        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid UserId { get; set; }

        [MaxLength(16)]
        public string ItemType { get; set; } = TypeEpreuve;
        public Guid ItemId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
