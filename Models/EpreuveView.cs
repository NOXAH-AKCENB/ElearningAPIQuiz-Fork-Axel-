using System.ComponentModel.DataAnnotations;

namespace ElearningAPI.Models
{
    /// <summary>
    /// Consultation d'une épreuve par un utilisateur connecté (historique).
    /// </summary>
    public class EpreuveView
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        public Guid UserId { get; set; }

        public Guid EpreuveId { get; set; }
        public ElearningAPI.Models.Epreuve.Epreuve Epreuve { get; set; } = default!;

        public DateTime ViewedAt { get; set; } = DateTime.UtcNow;
    }
}
