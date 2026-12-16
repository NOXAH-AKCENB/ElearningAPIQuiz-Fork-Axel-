using System;
using System.Collections.Generic;
using ElearningAPI.Models.School;

namespace ElearningAPI.Models.Quiz
{
    public class Quizzes : ISerieScoped
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public string Title { get; set; } = default!;
        public int DurationMinutes { get; set; }

        // NEW dynamic subject
        public Guid SubjectId { get; set; }
        public Subject Subject { get; set; } = default!;

        // NEW dynamic level
        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;

        // PHASE 4 : série de la classe (facultative ; sans série = commun à toute la classe)
        public Guid? SerieId { get; set; }
        public Serie? Serie { get; set; }

        // PHASE 4 : chapitre du programme (facultatif, même matière et même niveau que le quiz)
        public Guid? ChapterId { get; set; }
        public Chapter? Chapter { get; set; }

        public float Coefficient { get; set; }
        public bool IsActive { get; set; } = true;

        /// <summary>Quiz privé d'un enseignant : jamais listé publiquement (IsActive = false), jouable seulement via un devoir.</summary>
        public Guid? OwnerTeacherId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<Question> Questions { get; set; } = new();
    }
}
