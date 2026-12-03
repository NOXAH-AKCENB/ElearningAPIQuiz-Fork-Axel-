namespace ElearningAPI.DTOs.Quiz
{
    public class FinishQuizDto
    {
        public Guid QuizId { get; set; }
        public int TimeUsedMinutes { get; set; }
        public List<FinishQuizAnswerDto> Answers { get; set; } = new();
        /// <summary>« entrainement » : les réponses ont déjà été enregistrées une à une (pas de doublon).</summary>
        public string? Mode { get; set; }
    }

    public class FinishQuizAnswerDto
    {
        public Guid QuestionId { get; set; }
        public string Answer { get; set; } = default!;
    }
}
