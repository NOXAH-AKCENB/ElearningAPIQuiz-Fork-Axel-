using System.ComponentModel.DataAnnotations;

namespace ElearningAPI.Models
{
    /// <summary>
    /// Épreuve ou quiz mis en favori par un utilisateur.
    /// </summary>
    public class Favorite
    {
        public const string TypeEpreuve = "epreuve";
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
