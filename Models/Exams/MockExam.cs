using ElearningAPI.Models.Quiz;
using ElearningAPI.Models.School;

namespace ElearningAPI.Models.Exams
{
    public enum ExamType
    {
        BEPC = 0,
        Probatoire = 1,
        Baccalaureat = 2,
        Autre = 3,
        /// <summary>GCE Ordinary Level (Form 5) : notes A–U par matière, pas de moyenne.</summary>
        GceOLevel = 4,
        /// <summary>GCE Advanced Level (Upper Sixth) : notes A–F par matière, pas de moyenne.</summary>
        GceALevel = 5,
    }

    /// <summary>
    /// Examen blanc : une épreuve par matière (chacune est un quiz), chronométrée matière par matière,
    /// notée sur 20 avec un coefficient par matière ; la moyenne générale est la moyenne pondérée.
    /// </summary>
    public class MockExam : ISerieScoped
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; } = default!;
        public string? Description { get; set; }
        public ExamType ExamType { get; set; }

        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;
        /// <summary>Série de la classe (facultative ; sans série = examen commun à la classe).</summary>
        public Guid? SerieId { get; set; }
        public Serie? Serie { get; set; }

        /// <summary>Moyenne (sur 20) à atteindre pour être admis.</summary>
        public float PassMark { get; set; } = 10;
        /// <summary>Examens GCE : nombre minimal de matières réussies pour être admis (4 en O Level, 2 en A Level par défaut).</summary>
        public int MinPasses { get; set; } = 4;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<MockExamPart> Parts { get; set; } = new();
    }

    /// <summary>Une matière de l'examen : un quiz et son coefficient. Une seule épreuve par matière.</summary>
    public class MockExamPart
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid MockExamId { get; set; }
        public MockExam MockExam { get; set; } = default!;
        public Guid QuizId { get; set; }
        public Quizzes Quiz { get; set; } = default!;
        public float Coefficient { get; set; } = 1;
        public int Order { get; set; }
    }

    /// <summary>Une composition d'un élève (un examen peut être repassé).</summary>
    public class MockExamAttempt
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid StudentId { get; set; }
        public Guid MockExamId { get; set; }
        public MockExam MockExam { get; set; } = default!;
        public DateTime StartedAt { get; set; } = DateTime.UtcNow;
        /// <summary>Renseigné quand toutes les épreuves sont rendues, ou quand l'élève termine l'examen.</summary>
        public DateTime? FinishedAt { get; set; }
        /// <summary>Moyenne générale sur 20 (épreuves non composées = 0), calculée à la fin.</summary>
        public float? Average20 { get; set; }
        /// <summary>Examens GCE : nombre de matières réussies, calculé à la fin.</summary>
        public int? Passes { get; set; }

        public List<MockExamPartResult> Results { get; set; } = new();
    }

    public class MockExamPartResult
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid AttemptId { get; set; }
        public MockExamAttempt Attempt { get; set; } = default!;
        public Guid PartId { get; set; }
        public MockExamPart Part { get; set; } = default!;
        public Guid ScoreId { get; set; }
        /// <summary>Note sur 20 de cette matière.</summary>
        public float Score20 { get; set; }
        public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
    }
}
