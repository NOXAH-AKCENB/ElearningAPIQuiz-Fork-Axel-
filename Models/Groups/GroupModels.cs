using System.ComponentModel.DataAnnotations;
using ElearningAPI.Models.Quiz;

namespace ElearningAPI.Models.Groups
{
    /// <summary>Groupe d'étude créé par un élève : un petit cercle de révision avec activités communes et discussion modérée.</summary>
    public class StudyGroup
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid OwnerId { get; set; }
        public Student Owner { get; set; } = default!;
        [MaxLength(80)]
        public string Name { get; set; } = "";
        [MaxLength(12)]
        public string JoinCode { get; set; } = "";
        /// <summary>Faux : le code est fermé, plus personne ne peut rejoindre.</summary>
        public bool JoinOpen { get; set; } = true;
        /// <summary>Faux : la discussion est désactivée (activités seules).</summary>
        public bool PostsEnabled { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<GroupMember> Members { get; set; } = new();
        public List<GroupActivity> Activities { get; set; } = new();
        public List<GroupPost> Posts { get; set; } = new();
    }

    /// <summary>Membre d'un groupe. Les résultats ne sont visibles des autres que si ShareResults est vrai (choix libre, révocable).</summary>
    public class GroupMember
    {
        public Guid GroupId { get; set; }
        public StudyGroup Group { get; set; } = default!;
        public Guid StudentId { get; set; }
        public Student Student { get; set; } = default!;
        public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
        public bool ShareResults { get; set; }
        public DateTime? ShareChangedAt { get; set; }
        /// <summary>Modération : un membre « muet » lit mais ne peut plus écrire.</summary>
        public bool Muted { get; set; }
    }

    /// <summary>Élève exclu : il ne peut plus rejoindre le groupe tant que le créateur ne le réintègre pas.</summary>
    public class GroupBan
    {
        public Guid GroupId { get; set; }
        public StudyGroup Group { get; set; } = default!;
        public Guid StudentId { get; set; }
        public Student Student { get; set; } = default!;
        public DateTime At { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Activité commune : un quiz proposé à tout le groupe, avec un message et une date limite facultative.</summary>
    public class GroupActivity
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid GroupId { get; set; }
        public StudyGroup Group { get; set; } = default!;
        public Guid QuizId { get; set; }
        public Quizzes Quiz { get; set; } = default!;
        public Guid CreatedById { get; set; }
        [MaxLength(300)]
        public string? Message { get; set; }
        public DateTime? DueAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Message de la discussion du groupe.</summary>
    public class GroupPost
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid GroupId { get; set; }
        public StudyGroup Group { get; set; } = default!;
        public Guid AuthorId { get; set; }
        public Student Author { get; set; } = default!;
        [MaxLength(500)]
        public string Text { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        /// <summary>Masqué automatiquement après plusieurs signalements, en attendant l'avis de l'administrateur.</summary>
        public bool Hidden { get; set; }
        public List<GroupReport> Reports { get; set; } = new();
    }

    /// <summary>Signalement d'un message par un membre. Traité par l'administrateur.</summary>
    public class GroupReport
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid PostId { get; set; }
        public GroupPost Post { get; set; } = default!;
        public Guid ReporterId { get; set; }
        [MaxLength(200)]
        public string? Reason { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ResolvedAt { get; set; }
    }
}
