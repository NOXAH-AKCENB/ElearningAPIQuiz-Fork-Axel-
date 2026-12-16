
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
        Numeric = 3,
        /// <summary>Association : relier chaque élément de gauche à son correspondant (CorrectAnswer = paires JSON [["a","1"],…]).</summary>
        Matching = 4,
        /// <summary>Glisser-déposer : même modèle que l'association, présenté sous forme d'étiquettes à glisser dans des zones.</summary>
        DragDrop = 5,
        /// <summary>Classement : remettre les propositions dans l'ordre (CorrectAnswer = tableau JSON dans le bon ordre).</summary>
        Ordering = 6,
        /// <summary>Saisie libre : CorrectAnswer = tableau JSON des réponses acceptées (casse, accents et ponctuation ignorés).</summary>
        FreeText = 7,
        /// <summary>Texte à trous : l'énoncé contient des {{réponse|variante}} ; Options = mots intrus facultatifs (banque de mots).</summary>
        FillBlanks = 8
    }
}
