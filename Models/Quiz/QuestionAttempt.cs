namespace ElearningAPI.Models.Quiz
{
    /// <summary>
    /// Réponse d'un élève à une question (quiz terminé ou entraînement).
    /// La dernière tentative d'une question dit si elle reste « à revoir » (mes erreurs).
    /// </summary>
    public class QuestionAttempt
    {
        public const string SourceQuiz = "quiz";
        public const string SourcePractice = "practice";

        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid StudentId { get; set; }
        public Guid QuestionId { get; set; }
        public Guid QuizId { get; set; }
        public bool IsCorrect { get; set; }
        public string? Answer { get; set; }
        /// <summary>Temps passé sur la question (secondes), null si inconnu.</summary>
        public int? Seconds { get; set; }
        public string Source { get; set; } = SourceQuiz;
        public DateTime AnsweredAt { get; set; } = DateTime.UtcNow;
    }
}
