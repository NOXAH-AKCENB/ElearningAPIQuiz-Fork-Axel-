namespace ElearningAPI.DTOs.Quiz
{
    public class FinishQuizDto
    {
        public Guid QuizId { get; set; }
        public int TimeUsedMinutes { get; set; }
        /// <summary>Temps d'écran global du quiz, en secondes (onglet actif).</summary>
        public int? TimeUsedSeconds { get; set; }
        public List<FinishQuizAnswerDto> Answers { get; set; } = new();
        /// <summary>« entrainement » : les réponses ont déjà été enregistrées une à une (pas de doublon).</summary>
        public string? Mode { get; set; }
        /// <summary>Composition d'examen blanc à laquelle rattacher ce quiz (mode examen uniquement).</summary>
        public Guid? ExamAttemptId { get; set; }
    }

    public class FinishQuizAnswerDto
    {
        public Guid QuestionId { get; set; }
        public string Answer { get; set; } = default!;
        /// <summary>Temps passé sur la question, en secondes (onglet actif, cumulé si l'élève y revient).</summary>
        public int? Seconds { get; set; }
    }
}
