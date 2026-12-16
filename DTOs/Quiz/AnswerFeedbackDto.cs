namespace ElearningAPI.DTOs.Quiz
{
    public class AnswerFeedbackDto
    {
        public bool Correct { get; set; }
        /// <summary>Crédit de 0 à 1 (points partiels pour les associations, classements et textes à trous).</summary>
        public double Credit { get; set; }
        public string Explanation { get; set; } = default!;
        /// <summary>Bonne réponse, renvoyée après la réponse de l'élève (mode entraînement).</summary>
        public string CorrectAnswer { get; set; } = default!;
    }
}
