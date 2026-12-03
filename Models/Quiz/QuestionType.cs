
namespace ElearningAPI.Models.Quiz
{
    public enum QuestionType
    {
        /// <summary>Une seule bonne réponse parmi 2 à 6 propositions.</summary>
        QCM = 0,
        /// <summary>Vrai / Faux (propositions « Vrai » et « Faux »).</summary>
        TrueFalse = 1,
        /// <summary>Plusieurs bonnes réponses : CorrectAnswer est un tableau JSON de propositions.</summary>
        MultipleChoice = 2,
        /// <summary>Réponse numérique avec tolérance et unité facultative.</summary>
        Numeric = 3
    }
}
