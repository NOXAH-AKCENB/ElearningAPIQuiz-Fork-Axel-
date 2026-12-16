using ElearningAPI.Models.Quiz;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Représentations publiques partagées par les nouvelles routes de la PWA.
    /// </summary>
    public class EpreuveCatalogItem
    {
        public Guid? SerieId { get; set; }
        public string? SerieName { get; set; }
        public Guid Id { get; set; }
        public string Title { get; set; } = default!;
        public int? Year { get; set; }
        public bool IsCorrected { get; set; }
        public Guid SubjectId { get; set; }
        public string SubjectName { get; set; } = default!;
        public Guid LevelId { get; set; }
        public string LevelName { get; set; } = default!;

        // PHASE 2 : les PDF s'ouvrent uniquement via POST /api/Epreuve/{id}/open
        // (contrôle des quotas, lien signé temporaire). Toujours null dans le catalogue.
        public string? PdfUrl { get; set; }

        // PHASE 2 : lien sujet <-> corrigé
        public Guid? CorrigeId { get; set; }
        public Guid? SujetId { get; set; }
        public string? SujetTitle { get; set; }
    }

    public class QuizCatalogItem
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = default!;
        public int DurationMinutes { get; set; }
        public int QuestionsCount { get; set; }
        public Guid? ChapterId { get; set; }
        public string? ChapterName { get; set; }
        public Guid? SerieId { get; set; }
        public string? SerieName { get; set; }
        public Guid SubjectId { get; set; }
        public string SubjectName { get; set; } = default!;
        public Guid LevelId { get; set; }
        public string LevelName { get; set; } = default!;
        public DateTime CreatedAt { get; set; }
    }

    public class QuestionCorrectionDto
    {
        public Guid QuestionId { get; set; }
        public string Statement { get; set; } = default!;
        public List<string> Options { get; set; } = new();
        public QuestionType Type { get; set; }
        public string? ImageUrl { get; set; }
        public string? Unit { get; set; }
        public string CorrectAnswer { get; set; } = default!;
        public string? UserAnswer { get; set; }
        public bool IsCorrect { get; set; }
        /// <summary>Crédit de 0 à 1 (points partiels).</summary>
        public double Credit { get; set; }
        public string? Explanation { get; set; }
        /// <summary>Temps passé sur la question (secondes), si mesuré.</summary>
        public int? Seconds { get; set; }
    }
}
