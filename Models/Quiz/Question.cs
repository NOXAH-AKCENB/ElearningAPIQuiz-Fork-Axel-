using System;
using System.Collections.Generic;

namespace ElearningAPI.Models.Quiz
{
    public class Question
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Statement { get; set; } = default!;
        public QuestionType Type { get; set; }

        // Stored as JSON in database
        public List<string> Options { get; set; } = new();

        public string CorrectAnswer { get; set; } = default!;
        public string Explanation { get; set; } = default!;
        public float Points { get; set; }

        /// <summary>Schéma / figure illustrant l'énoncé (/Uploads/QuestionImages/...).</summary>
        public string? ImageUrl { get; set; }

        /// <summary>Questions numériques : unité attendue (« m/s ») et tolérance absolue.</summary>
        public string? Unit { get; set; }
        public double? Tolerance { get; set; }

        // Foreign key
        public Guid QuizId { get; set; }
        public Quizzes Quiz { get; set; } = default!;

        // Navigation
        public List<Answer> Answers { get; set; } = new();
    }
}