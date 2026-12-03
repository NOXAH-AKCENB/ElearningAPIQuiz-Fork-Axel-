namespace ElearningAPI.Models.School
{
    /// <summary>
    /// Chapitre du programme pour une matière et une filière (niveau) données.
    /// Il regroupe des fiches de cours et des quiz.
    /// </summary>
    public class Chapter : ISerieScoped
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
        /// <summary>Position dans le programme (1 = premier chapitre).</summary>
        public int Order { get; set; }

        public Guid SubjectId { get; set; }
        public Subject Subject { get; set; } = default!;
        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;

        /// <summary>Série de la classe (facultative ; sans série = commun à toute la classe).</summary>
        public Guid? SerieId { get; set; }
        public Serie? Serie { get; set; }

        public List<Lesson> Lessons { get; set; } = new();
    }

    /// <summary>Fiche de cours d'un chapitre : texte court (titres, listes, formules LaTeX).</summary>
    public class Lesson
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid ChapterId { get; set; }
        public Chapter Chapter { get; set; } = default!;
        public string Title { get; set; } = default!;
        public string Content { get; set; } = "";
        public int Order { get; set; }
        /// <summary>Brouillon tant que faux : invisible pour les élèves.</summary>
        public bool IsPublished { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
