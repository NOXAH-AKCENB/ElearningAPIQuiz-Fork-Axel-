namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Représentations publiques partagées par les nouvelles routes de la PWA.
    /// </summary>
    public class EpreuveCatalogItem
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = default!;
        public int? Year { get; set; }
        public bool IsCorrected { get; set; }
        public Guid SubjectId { get; set; }
        public string SubjectName { get; set; } = default!;
        public Guid LevelId { get; set; }
        public string LevelName { get; set; } = default!;

        // Lien direct vers le PDF : épreuves non corrigées (et toutes pour un admin).
        // Les corrigés s'ouvrent via POST /api/Epreuve/{id}/open (quota invité).
        public string? PdfUrl { get; set; }
    }

    public class QuizCatalogItem
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = default!;
        public int DurationMinutes { get; set; }
        public int QuestionsCount { get; set; }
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
        public string CorrectAnswer { get; set; } = default!;
        public string? UserAnswer { get; set; }
        public bool IsCorrect { get; set; }
        public string? Explanation { get; set; }
    }
}
