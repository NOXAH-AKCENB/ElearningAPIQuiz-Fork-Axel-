using System.ComponentModel.DataAnnotations;
using ElearningAPI.Models.School;

namespace ElearningAPI.Models.Institutions
{
    /// <summary>
    /// Offre établissement : une école achète des places ; les élèves la rejoignent avec un code
    /// et reçoivent un abonnement sur les classes couvertes, jusqu'à la fin du contrat.
    /// </summary>
    public class Institution
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required, MaxLength(150)]
        public string Name { get; set; } = default!;

        /// <summary>Code à saisir par les élèves (8 caractères, majuscules).</summary>
        [Required, MaxLength(12)]
        public string JoinCode { get; set; } = default!;

        [MaxLength(150)]
        public string? ContactName { get; set; }
        [MaxLength(150)]
        public string? ContactEmail { get; set; }

        public int Seats { get; set; }
        public DateTime EndsAt { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<InstitutionLevel> Levels { get; set; } = new();
    }

    public class InstitutionLevel
    {
        public Guid InstitutionId { get; set; }
        public Institution Institution { get; set; } = default!;
        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;
    }

    /// <summary>
    /// Administrateur d'établissement : un compte (Users, rôle « SchoolAdmin ») rattaché à un établissement.
    /// Il consulte les données détaillées de SES élèves uniquement.
    /// </summary>
    public class InstitutionAdmin
    {
        /// <summary>Id du compte (Users.Id).</summary>
        [Key]
        public Guid UserId { get; set; }
        public Guid InstitutionId { get; set; }
        public Institution Institution { get; set; } = default!;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        /// <summary>Reçoit le récapitulatif hebdomadaire par e-mail.</summary>
        public bool DigestEnabled { get; set; } = true;
        public DateTime? LastDigestAt { get; set; }
    }

    /// <summary>Journal des consultations et actions d'un administrateur d'établissement sur les données nominatives.</summary>
    public class SchoolAuditLog
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid InstitutionId { get; set; }
        public Guid UserId { get; set; }
        [MaxLength(150)]
        public string UserName { get; set; } = "";
        [MaxLength(40)]
        public string Action { get; set; } = "";
        public Guid? StudentId { get; set; }
        [MaxLength(150)]
        public string? StudentName { get; set; }
        [MaxLength(300)]
        public string? Detail { get; set; }
        public DateTime At { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Consultation d'une fiche de cours (les épreuves et quiz ont déjà leur propre historique).</summary>
    public class ContentView
    {
        public const string TypeLesson = "lesson";

        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        [MaxLength(16)]
        public string Type { get; set; } = TypeLesson;
        public Guid ItemId { get; set; }
        public Guid? UserId { get; set; }
        public DateTime ViewedAt { get; set; } = DateTime.UtcNow;
    }
}
