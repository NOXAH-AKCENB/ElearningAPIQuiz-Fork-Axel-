using ElearningAPI.Models.Quiz;

namespace ElearningAPI.Models.School
{
    /// <summary>
    /// Étape d'un cours (un chapitre) : une fiche, un test avec seuil de réussite, ou un exercice libre.
    /// Les fiches portent déjà leurs médias ; les tests et exercices sont des quiz (tous formats, y compris interactifs).
    /// </summary>
    public class ChapterActivity
    {
        public const string KindLesson = "lesson", KindTest = "test", KindExercise = "exercise";

        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid ChapterId { get; set; }
        public Chapter Chapter { get; set; } = default!;
        public string Kind { get; set; } = KindLesson;
        public Guid? LessonId { get; set; }
        public Lesson? Lesson { get; set; }
        public Guid? QuizId { get; set; }
        public Quizzes? Quiz { get; set; }
        public int Order { get; set; }
        /// <summary>Une étape obligatoire doit être terminée pour achever le cours (et débloquer la suite en mode séquentiel).</summary>
        public bool Required { get; set; } = true;
        /// <summary>Test : note minimale (en %) pour réussir.</summary>
        public int PassMark { get; set; } = 70;
    }

    /// <summary>Fiche marquée « terminée » par un élève.</summary>
    public class LessonCompletion
    {
        public Guid StudentId { get; set; }
        public Guid LessonId { get; set; }
        public Lesson Lesson { get; set; } = default!;
        public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
    }
}
