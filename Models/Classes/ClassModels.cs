using System.ComponentModel.DataAnnotations;
using ElearningAPI.Models.Quiz;

namespace ElearningAPI.Models.Classes
{
    /// <summary>Classe d'un enseignant : les élèves la rejoignent avec un code d'invitation.</summary>
    public class TeacherClass
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        /// <summary>Compte enseignant (Users, rôle « Teacher »).</summary>
        public Guid TeacherId { get; set; }
        public User Teacher { get; set; } = default!;
        [MaxLength(120)]
        public string Name { get; set; } = "";
        [MaxLength(12)]
        public string JoinCode { get; set; } = "";
        /// <summary>Faux : le code est fermé, plus personne ne peut rejoindre la classe.</summary>
        public bool JoinOpen { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<ClassMember> Members { get; set; } = new();
        public List<Assignment> Assignments { get; set; } = new();
    }

    /// <summary>Élève inscrit dans une classe (il a rejoint avec le code et accepté le partage de ses résultats aux devoirs).</summary>
    public class ClassMember
    {
        public Guid ClassId { get; set; }
        public TeacherClass Class { get; set; } = default!;
        public Guid StudentId { get; set; }
        public Student Student { get; set; } = default!;
        public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Devoir : un quiz attribué à une classe, avec une date limite facultative.</summary>
    public class Assignment
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid ClassId { get; set; }
        public TeacherClass Class { get; set; } = default!;
        public Guid QuizId { get; set; }
        public Quizzes Quiz { get; set; } = default!;
        [MaxLength(500)]
        public string? Instructions { get; set; }
        public DateTime? DueAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        /// <summary>Rappel « à rendre bientôt » déjà envoyé.</summary>
        public DateTime? ReminderSentAt { get; set; }
    }

    /// <summary>Journal des consultations des résultats d'une classe par son enseignant (visible par les élèves de la classe).</summary>
    public class TeacherAccessLog
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid ClassId { get; set; }
        [MaxLength(120)]
        public string ClassName { get; set; } = "";
        public Guid TeacherId { get; set; }
        [MaxLength(150)]
        public string TeacherName { get; set; } = "";
        [MaxLength(40)]
        public string Action { get; set; } = "";
        [MaxLength(300)]
        public string? Detail { get; set; }
        public DateTime At { get; set; } = DateTime.UtcNow;
    }
}
