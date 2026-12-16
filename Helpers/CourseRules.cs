using ElearningAPI.Models.School;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Helpers
{
    public class CourseActivityView
    {
        public Guid Id { get; set; }
        public string Kind { get; set; } = "";
        public Guid RefId { get; set; }
        public string Title { get; set; } = "";
        public int Order { get; set; }
        public bool Required { get; set; }
        public int PassMark { get; set; }
        /// <summary>done | todo | locked</summary>
        public string Status { get; set; } = "todo";
        public float? Best { get; set; }
        public int? DurationMinutes { get; set; }
        public int? QuestionsCount { get; set; }
    }

    public class CourseState
    {
        public Guid ChapterId { get; set; }
        public bool IsSequential { get; set; }
        public List<CourseActivityView> Activities { get; set; } = new();
        public int Percent { get; set; }
        public bool Completed { get; set; }
        public Guid? NextActivityId { get; set; }
    }

    /// <summary>Règles des cours structurés : statut des étapes, déblocage progressif, achèvement, reprise.</summary>
    public static class CourseRules
    {
        public const int DefaultPassMark = 70, MaxActivities = 60;

        /// <summary>Calcule l'état d'un cours (fonction pure, testable).</summary>
        public static void Evaluate(CourseState state, ISet<Guid> doneLessons, IReadOnlyDictionary<Guid, float> bestByQuiz)
        {
            var blocked = false;
            foreach (var a in state.Activities)
            {
                if (a.Kind == ChapterActivity.KindLesson)
                    a.Status = doneLessons.Contains(a.RefId) ? "done" : "todo";
                else
                {
                    a.Best = bestByQuiz.TryGetValue(a.RefId, out var b) ? b : null;
                    var done = a.Best != null && (a.Kind == ChapterActivity.KindExercise || a.Best >= a.PassMark);
                    a.Status = done ? "done" : "todo";
                }
                if (a.Status != "done" && state.IsSequential && blocked) a.Status = "locked";
                if (a.Status != "done" && a.Required) blocked = true;
            }
            var required = state.Activities.Where(a => a.Required).ToList();
            state.Completed = state.Activities.Count > 0 && required.All(a => a.Status == "done");
            state.Percent = required.Count == 0 ? (state.Activities.Count == 0 ? 0 : 100)
                : (int)Math.Round(required.Count(a => a.Status == "done") * 100.0 / required.Count);
            state.NextActivityId = state.Activities.FirstOrDefault(a => a.Status == "todo")?.Id;
        }

        /// <summary>Charge un cours et l'évalue pour un élève (null = aperçu sans progression ni verrou).</summary>
        public static async Task<CourseState?> LoadAsync(AppDbContext db, Guid chapterId, Guid? studentId)
        {
            var chapter = await db.Chapters.AsNoTracking().Where(c => c.Id == chapterId).Select(c => new { c.Id, c.IsSequential }).FirstOrDefaultAsync();
            if (chapter == null) return null;

            var rows = await db.ChapterActivities.AsNoTracking()
                .Where(a => a.ChapterId == chapterId
                    && (a.LessonId != null ? a.Lesson!.IsPublished : a.Quiz!.IsActive && a.Quiz.OwnerTeacherId == null && a.Quiz.ChapterId == a.ChapterId))
                .OrderBy(a => a.Order)
                .Select(a => new CourseActivityView
                {
                    Id = a.Id, Kind = a.Kind, RefId = a.LessonId ?? a.QuizId!.Value, Order = a.Order, Required = a.Required, PassMark = a.PassMark,
                    Title = a.LessonId != null ? a.Lesson!.Title : a.Quiz!.Title,
                    DurationMinutes = a.QuizId != null ? a.Quiz!.DurationMinutes : null,
                    QuestionsCount = a.QuizId != null ? a.Quiz!.Questions.Count : null,
                })
                .ToListAsync();
            if (rows.Count == 0) return null;

            var state = new CourseState { ChapterId = chapterId, IsSequential = chapter.IsSequential && studentId != null, Activities = rows };
            var done = new HashSet<Guid>();
            var best = new Dictionary<Guid, float>();
            if (studentId != null)
            {
                var lessonIds = rows.Where(r => r.Kind == ChapterActivity.KindLesson).Select(r => r.RefId).ToList();
                var quizIds = rows.Where(r => r.Kind != ChapterActivity.KindLesson).Select(r => r.RefId).ToList();
                done = (await db.LessonCompletions.AsNoTracking().Where(c => c.StudentId == studentId && lessonIds.Contains(c.LessonId)).Select(c => c.LessonId).ToListAsync()).ToHashSet();
                var scores = await db.Scores.AsNoTracking().Where(s => s.StudentId == studentId && quizIds.Contains(s.QuizId))
                    .GroupBy(s => s.QuizId).Select(g => new { g.Key, Best = g.Max(x => x.Value) }).ToListAsync();
                best = scores.ToDictionary(s => s.Key, s => s.Best);
            }
            Evaluate(state, done, best);
            return state;
        }

        /// <summary>Vrai si cette fiche / ce quiz est une étape verrouillée d'un cours séquentiel pour l'élève.</summary>
        public static async Task<bool> IsLockedAsync(AppDbContext db, Guid studentId, Guid? lessonId, Guid? quizId)
        {
            var act = await db.ChapterActivities.AsNoTracking()
                .Where(a => (lessonId != null && a.LessonId == lessonId) || (quizId != null && a.QuizId == quizId))
                .Where(a => a.Chapter.IsSequential)
                .Select(a => new { a.Id, a.ChapterId }).ToListAsync();
            foreach (var a in act)
            {
                var state = await LoadAsync(db, a.ChapterId, studentId);
                if (state?.Activities.FirstOrDefault(x => x.Id == a.Id)?.Status == "locked") return true;
            }
            return false;
        }

        public static string? Validate(IReadOnlyList<(string Kind, int PassMark)> items)
        {
            if (items.Count > MaxActivities) return $"Un cours est limité à {MaxActivities} étapes.";
            foreach (var (kind, pass) in items)
            {
                if (kind is not (ChapterActivity.KindLesson or ChapterActivity.KindTest or ChapterActivity.KindExercise)) return "Type d'étape inconnu.";
                if (kind == ChapterActivity.KindTest && (pass < 1 || pass > 100)) return "Le seuil de réussite doit être compris entre 1 et 100 %.";
            }
            return null;
        }
    }
}
