using System.ComponentModel.DataAnnotations;

public class User
{
    [Key]
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? FirstName { get; set; }

    public string? Email { get; set; } = default!;
    public string? Phone { get; set; } = default!;

    public string PasswordHash { get; set; } = string.Empty;

    public string Role { get; set; } = "Student";
    public string UserType { get; set; } = "Student";

    public string? AvatarUrl { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Mot de passe provisoire (compte créé par un administrateur) : à changer à la première connexion.</summary>
    public bool MustChangePassword { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? LastConnectedAt { get; set; }

    public DateTime? LastActivityAt { get; set; }
}
