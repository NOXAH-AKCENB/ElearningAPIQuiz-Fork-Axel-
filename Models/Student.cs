using System.ComponentModel.DataAnnotations;

public class Student
{
    [Key]
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? FirstName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = string.Empty;

    public string Country { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;

    public string SchoolName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;

    public string? Gender { get; set; }
    public int? BirthYear { get; set; }
    public string? FavoriteSubject { get; set; }

    public string Role { get; set; } = "Student";

    public string? AvatarUrl { get; set; }
    public bool IsMember { get; set; } = false;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastConnectedAt { get; set; }
    public DateTime? LastActivityAt { get; set; }

    // PHASE 2 : filière (classe + série) choisie par l'élève = un niveau du catalogue.
    public Guid? LevelId { get; set; }

    // PHASE 5 : préférences — classement (prénom + initiale) et rappels de révision.
    public bool ShowInLeaderboard { get; set; } = true;
    public bool RemindersEnabled { get; set; } = true;
    public DateTime? LastReminderAt { get; set; }

    // PHASE 6 : langue de l'interface et des messages (« fr » ou « en »).
    public string Language { get; set; } = "fr";

    // PHASE 6 : offre établissement (abonnement offert par l'école).
    public Guid? InstitutionId { get; set; }
    /// <summary>Consentement (parental pour un mineur) enregistré par l'établissement ; null = non recueilli.</summary>
    public DateTime? ConsentAt { get; set; }
    public string? ConsentNote { get; set; }

    // PHASE 4 : série de la classe (obligatoire si la classe en possède, vide sinon).
    public Guid? SerieId { get; set; }

    // PHASE 2 : parrainage.
    public string? ReferralCode { get; set; }
    public Guid? ReferredById { get; set; }

    // Crédits offerts (parrainage) en plus du pack découverte.
    public int BonusCorrections { get; set; }
    public int BonusQuizzes { get; set; }

}
