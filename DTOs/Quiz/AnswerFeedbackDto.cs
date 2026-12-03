namespace ElearningAPI.DTOs.Quiz
{
    public class AnswerFeedbackDto
    {
        public bool Correct { get; set; }
        public string Explanation { get; set; } = default!;
        /// <summary>Bonne réponse, renvoyée après la réponse de l'élève (mode entraînement).</summary>
        public string CorrectAnswer { get; set; } = default!;
    }
}
