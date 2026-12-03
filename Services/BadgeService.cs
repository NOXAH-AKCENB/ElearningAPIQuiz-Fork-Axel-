using ElearningAPI.Models.Engagement;
using ElearningAPI.Models.Quiz;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Badges de motivation : catalogue fixe, débloqués automatiquement d'après l'activité de l'élève
    /// (évalués après un quiz, une composition d'examen, ou à l'ouverture de la page Badges).
    /// </summary>
    public class BadgeService
    {
        public record BadgeDef(string Code, string Title, string Description, string Icon);

        public static readonly IReadOnlyList<BadgeDef> Catalog = new List<BadgeDef>
        {
            new("first_quiz", "Premier pas", "Termine ton premier quiz.", "🚀"),
            new("quiz_10", "Assidu", "Termine 10 quiz.", "📚"),
            new("quiz_50", "Marathonien", "Termine 50 quiz.", "🏅"),
            new("perfect", "Sans faute", "Obtiens 100 % à un quiz d'au moins 5 questions.", "💯"),
            new("practice_20", "À l'entraînement", "Réponds à 20 questions en mode entraînement.", "🏋️"),
            new("streak_3", "Trois jours d'affilée", "Révise 3 jours de suite.", "🔥"),
            new("streak_7", "Semaine parfaite", "Révise 7 jours de suite.", "⚡"),
            new("streak_30", "Mois d'or", "Révise 30 jours de suite.", "👑"),
            new("chapter_master", "Maître du chapitre", "Maîtrise toutes les questions d'un chapitre.", "🎓"),
            new("exam_taker", "Candidat", "Rends ta première copie d'examen blanc.", "📝"),
            new("exam_pass", "Admis !", "Sois admis à un examen blanc.", "🏆"),
            new("ambassador", "Ambassadeur", "Parraine un ami qui s'inscrit.", "🤝"),
        };

        private readonly AppDbContext _db;
        public BadgeService(AppDbContext db) => _db = db;

        /// <summary>Jours consécutifs d'activité (jusqu'à aujourd'hui ou hier).</summary>
        public static async Task<int> StreakAsync(AppDbContext db, Guid studentId)
        {
            var days = (await db.Scores.Where(s => s.StudentId == studentId).Select(s => s.TakenAt).ToListAsync())
                .Concat(await db.EpreuveViews.Where(v => v.UserId == studentId).Select(v => v.ViewedAt).ToListAsync())
                .Concat(await db.QuestionAttempts.Where(a => a.StudentId == studentId).Select(a => a.AnsweredAt).ToListAsync())
                .Select(d => d.Date).ToHashSet();
            var streak = 0;
            var day = DateTime.UtcNow.Date;
            if (!days.Contains(day)) day = day.AddDays(-1);
            while (days.Contains(day)) { streak++; day = day.AddDays(-1); }
            return streak;
        }

        private async Task<bool> HasMasteredChapterAsync(Guid studentId)
        {
            var totals = await _db.Questions.AsNoTracking()
                .Where(q => q.Quiz.IsActive && q.Quiz.ChapterId != null)
                .GroupBy(q => q.Quiz.ChapterId!.Value)
                .Select(g => new { ChapterId = g.Key, Count = g.Count() })
                .ToListAsync();
            if (totals.Count == 0) return false;
            var attempts = await (
                from a in _db.QuestionAttempts.AsNoTracking()
                where a.StudentId == studentId
                join q in _db.Questions on a.QuestionId equals q.Id
                where q.Quiz.IsActive && q.Quiz.ChapterId != null
                select new { a.QuestionId, ChapterId = q.Quiz.ChapterId!.Value, a.IsCorrect, a.AnsweredAt }
            ).ToListAsync();
            var mastered = attempts.GroupBy(a => a.QuestionId).Select(g => g.OrderBy(a => a.AnsweredAt).Last())
                .Where(a => a.IsCorrect).GroupBy(a => a.ChapterId).ToDictionary(g => g.Key, g => g.Count());
            return totals.Any(t => t.Count > 0 && mastered.GetValueOrDefault(t.ChapterId) >= t.Count);
        }

        /// <summary>Débloque les badges mérités ; renvoie ceux qui viennent d'être obtenus.</summary>
        public async Task<List<BadgeDef>> EvaluateAsync(Guid studentId)
        {
            var owned = (await _db.StudentBadges.Where(b => b.StudentId == studentId).Select(b => b.Code).ToListAsync()).ToHashSet();
            if (owned.Count == Catalog.Count) return new();

            var earned = new HashSet<string>();
            var quizzes = await _db.Scores.CountAsync(s => s.StudentId == studentId);
            if (quizzes >= 1) earned.Add("first_quiz");
            if (quizzes >= 10) earned.Add("quiz_10");
            if (quizzes >= 50) earned.Add("quiz_50");
            if (!owned.Contains("perfect") && await _db.Scores.AnyAsync(s => s.StudentId == studentId && s.Value >= 100 && s.Quiz.Questions.Count >= 5))
                earned.Add("perfect");
            if (await _db.QuestionAttempts.CountAsync(a => a.StudentId == studentId && a.Source == QuestionAttempt.SourcePractice) >= 20)
                earned.Add("practice_20");
            if (owned.Contains("streak_30") == false)
            {
                var streak = await StreakAsync(_db, studentId);
                if (streak >= 3) earned.Add("streak_3");
                if (streak >= 7) earned.Add("streak_7");
                if (streak >= 30) earned.Add("streak_30");
            }
            if (!owned.Contains("chapter_master") && await HasMasteredChapterAsync(studentId)) earned.Add("chapter_master");
            if (await _db.MockExamAttempts.AnyAsync(a => a.StudentId == studentId && a.FinishedAt != null)) earned.Add("exam_taker");
            if (await _db.MockExamAttempts.AnyAsync(a => a.StudentId == studentId && a.FinishedAt != null && (a.MockExam.ExamType == ElearningAPI.Models.Exams.ExamType.GceOLevel || a.MockExam.ExamType == ElearningAPI.Models.Exams.ExamType.GceALevel ? a.Passes >= a.MockExam.MinPasses : a.Average20 >= a.MockExam.PassMark))) earned.Add("exam_pass");
            if (await _db.Students.AnyAsync(s => s.ReferredById == studentId)) earned.Add("ambassador");

            var fresh = Catalog.Where(b => earned.Contains(b.Code) && !owned.Contains(b.Code)).ToList();
            foreach (var b in fresh) _db.StudentBadges.Add(new StudentBadge { StudentId = studentId, Code = b.Code });
            if (fresh.Count > 0) await _db.SaveChangesAsync();
            return fresh;
        }
    }
}
