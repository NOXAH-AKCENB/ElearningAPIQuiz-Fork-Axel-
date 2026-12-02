using ElearningAPI.DTOs.Quiz;
using ElearningAPI.DTOs.QuizAdmin;
using ElearningAPI.Models.Quiz;
using ElearningAPI.Models.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    [ApiController]
    [Route("api/admin/quiz")]
    [Authorize(Roles = "Admin")]
    public class QuizAdminController : ControllerBase
    {
        private readonly AppDbContext _db;

        public QuizAdminController(AppDbContext db)
        {
            _db = db;
        }

        // ----------------------------------------------------
        // 1. CREATE QUIZ
        // ----------------------------------------------------
        [HttpPost("create")]
        public async Task<IActionResult> CreateQuiz(QuizCreateDto dto)
        {
            if (dto.SubjectId == null)
                return BadRequest("subjectId is required");

            if (dto.LevelId == null)
                return BadRequest("levelId is required");

            var subject = await _db.Subjects.FindAsync(dto.SubjectId);
            if (subject == null)
                return BadRequest("Invalid subjectId");

            var level = await _db.Levels.FindAsync(dto.LevelId);
            if (level == null)
                return BadRequest("Invalid levelId");

            var quiz = new Quizzes
            {
                Title = dto.Title,
                DurationMinutes = dto.DurationMinutes,
                SubjectId = dto.SubjectId.Value,
                LevelId = dto.LevelId.Value,
                Coefficient = dto.Coefficient,
                IsActive = true
            };

            _db.Quizzes.Add(quiz);
            await _db.SaveChangesAsync();

            return Ok(new { message = "Quiz created", quizId = quiz.Id });
        }

        // ----------------------------------------------------
        // 2. ADD QUESTION
        // ----------------------------------------------------
        [HttpPost("{quizId}/add-question")]
        public async Task<IActionResult> AddQuestion(Guid quizId, AddQuestionDto dto)
        {
            var quiz = await _db.Quizzes.FindAsync(quizId);
            if (quiz == null)
                return NotFound("Quiz not found");

            var question = new Question
            {
                QuizId = quizId,
                Statement = dto.Statement,
                Type = dto.Type,
                Options = dto.Options,
                CorrectAnswer = dto.CorrectAnswer,
                Explanation = dto.Explanation,
                Points = dto.Points
            };

            _db.Questions.Add(question);
            await _db.SaveChangesAsync();

            return Ok(new { message = "Question added", questionId = question.Id });
        }

        // ----------------------------------------------------
        // 3. UPDATE QUESTION
        // ----------------------------------------------------
        [HttpPut("question/{questionId}")]
        public async Task<IActionResult> UpdateQuestion(Guid questionId, UpdateQuestionDto dto)
        {
            var question = await _db.Questions.FindAsync(questionId);
            if (question == null)
                return NotFound("Question not found");

            question.Statement = dto.Statement;
            question.Type = dto.Type;
            question.Options = dto.Options;
            question.CorrectAnswer = dto.CorrectAnswer;
            question.Explanation = dto.Explanation;
            question.Points = dto.Points;

            await _db.SaveChangesAsync();

            return Ok(new { message = "Question updated" });
        }

        // ----------------------------------------------------
        // 4. DELETE QUESTION
        // ----------------------------------------------------
        [HttpDelete("question/{questionId}")]
        public async Task<IActionResult> DeleteQuestion(Guid questionId)
        {
            var question = await _db.Questions.FindAsync(questionId);
            if (question == null)
                return NotFound("Question not found");

            _db.Questions.Remove(question);
            await _db.SaveChangesAsync();

            return Ok(new { message = "Question deleted" });
        }

        // ----------------------------------------------------
        // 5. TOGGLE QUIZ
        // ----------------------------------------------------
        [HttpPut("{quizId}/toggle")]
        public async Task<IActionResult> ToggleQuiz(Guid quizId)
        {
            var quiz = await _db.Quizzes.FindAsync(quizId);
            if (quiz == null)
                return NotFound("Quiz not found");

            quiz.IsActive = !quiz.IsActive;
            await _db.SaveChangesAsync();

            return Ok(new { message = "Quiz status updated", isActive = quiz.IsActive });
        }

        // ----------------------------------------------------
        // 6. DELETE QUIZ
        // ----------------------------------------------------
        [HttpDelete("{quizId}")]
        public async Task<IActionResult> DeleteQuiz(Guid quizId)
        {
            var quiz = await _db.Quizzes
                .Include(q => q.Questions)
                .FirstOrDefaultAsync(q => q.Id == quizId);

            if (quiz == null)
                return NotFound("Quiz not found");

            _db.Questions.RemoveRange(quiz.Questions);
            _db.Quizzes.Remove(quiz);

            await _db.SaveChangesAsync();

            return Ok(new { message = "Quiz deleted" });
        }

        // ----------------------------------------------------
        // 7. QUIZ STATS
        // ----------------------------------------------------
        [HttpGet("{quizId}/stats")]
        public async Task<IActionResult> GetQuizStats(Guid quizId)
        {
            var quiz = await _db.Quizzes
                .Include(q => q.Questions)
                .FirstOrDefaultAsync(q => q.Id == quizId);

            if (quiz == null)
                return NotFound("Quiz not found");

            var scores = await _db.Scores
                .Where(s => s.QuizId == quizId)
                .ToListAsync();

            if (!scores.Any())
                return Ok(new QuizStatsDto
                {
                    QuizId = quizId,
                    Title = quiz.Title,
                    TotalAttempts = 0,
                    AverageScore = 0,
                    MaxScore = 0,
                    MinScore = 0,
                    SuccessRate = 0,
                    Difficulty = "Unknown",
                    ScoreDistribution = new Dictionary<string, int>(),
                    AverageTimeUsed = 0
                });

            int total = scores.Count;
            float avg = scores.Average(s => s.Value);
            float max = scores.Max(s => s.Value);
            float min = scores.Min(s => s.Value);
            float successRate = scores.Count(s => s.Value >= 50) * 100f / total;

            string difficulty =
                avg >= 80 ? "Very Easy" :
                avg >= 60 ? "Easy" :
                avg >= 40 ? "Medium" :
                avg >= 20 ? "Hard" :
                "Very Hard";

            var distribution = new Dictionary<string, int>
            {
                { "0-50", scores.Count(s => s.Value < 50) },
                { "50-70", scores.Count(s => s.Value >= 50 && s.Value < 70) },
                { "70-90", scores.Count(s => s.Value >= 70 && s.Value < 90) },
                { "90-100", scores.Count(s => s.Value >= 90) }
            };

            int avgTime = (int)scores.Average(s => s.TimeUsedMinutes);

            return Ok(new QuizStatsDto
            {
                QuizId = quizId,
                Title = quiz.Title,
                TotalAttempts = total,
                AverageScore = avg,
                MaxScore = max,
                MinScore = min,
                SuccessRate = successRate,
                Difficulty = difficulty,
                ScoreDistribution = distribution,
                AverageTimeUsed = avgTime
            });
        }

        // ----------------------------------------------------
        // 8. UPDATE QUIZ (Admin)
        // ----------------------------------------------------
        [HttpPut("{quizId}")]
        public async Task<IActionResult> UpdateQuiz(Guid quizId, QuizUpdateDto dto)
        {
            var quiz = await _db.Quizzes.FirstOrDefaultAsync(q => q.Id == quizId);
            if (quiz == null)
                return NotFound("Quiz not found");

            // Vérifier la matière
            var subject = await _db.Subjects.FindAsync(dto.SubjectId);
            if (subject == null)
                return BadRequest("Invalid subjectId");

            // Vérifier le niveau
            var level = await _db.Levels.FindAsync(dto.LevelId);
            if (level == null)
                return BadRequest("Invalid levelId");

            // Mise à jour
            quiz.Title = dto.Title;
            quiz.DurationMinutes = dto.DurationMinutes;
            quiz.SubjectId = dto.SubjectId;
            quiz.LevelId = dto.LevelId;

            await _db.SaveChangesAsync();

            return Ok(new
            {
                message = "Quiz updated successfully",
                quiz = new
                {
                    quiz.Id,
                    quiz.Title,
                    quiz.DurationMinutes,
                    quiz.SubjectId,
                    quiz.LevelId
                }
            });
        }


    
        // ----------------------------------------------------
        // IMPORT : banque de quiz (filière et matière désignées par leur nom).
        // Idempotent : un quiz de même titre, filière et matière est ignoré.
        // ----------------------------------------------------
        public class ImportQuestionDto
        {
            public string Statement { get; set; } = "";
            public List<string> Options { get; set; } = new();
            public string CorrectAnswer { get; set; } = "";
            public string? Explanation { get; set; }
            public float Points { get; set; } = 1;
        }

        public class ImportQuizDto
        {
            public string Title { get; set; } = "";
            public string Level { get; set; } = "";
            public string Subject { get; set; } = "";
            public int DurationMinutes { get; set; } = 10;
            public float Coefficient { get; set; } = 1;
            public List<ImportQuestionDto> Questions { get; set; } = new();
        }

        [HttpPost("import")]
        [RequestSizeLimit(5_000_000)]
        public async Task<IActionResult> Import(List<ImportQuizDto> quizzes)
        {
            static string Key(string s) => s.Trim().ToLowerInvariant();
            var levels = (await _db.Levels.ToListAsync()).GroupBy(l => Key(l.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var subjects = (await _db.Subjects.ToListAsync()).GroupBy(x => Key(x.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var existing = (await _db.Quizzes.Select(q => new { q.Title, q.LevelId, q.SubjectId }).ToListAsync())
                .Select(q => (Key(q.Title), q.LevelId, q.SubjectId)).ToHashSet();

            var created = new List<string>();
            var skipped = new List<string>();
            foreach (var dto in quizzes ?? new())
            {
                var label = $"{dto.Title} ({dto.Level}, {dto.Subject})";
                if (string.IsNullOrWhiteSpace(dto.Title)) { skipped.Add("(sans titre) : titre manquant"); continue; }
                if (!levels.TryGetValue(Key(dto.Level), out var levelId)) { skipped.Add($"{label} : filière introuvable"); continue; }
                if (!subjects.TryGetValue(Key(dto.Subject), out var subjectId)) { skipped.Add($"{label} : matière introuvable"); continue; }
                if (existing.Contains((Key(dto.Title), levelId, subjectId))) { skipped.Add($"{label} : déjà présent"); continue; }
                var invalid = dto.Questions.FirstOrDefault(q => string.IsNullOrWhiteSpace(q.Statement) || q.Options.Count < 2 || !q.Options.Contains(q.CorrectAnswer));
                if (dto.Questions.Count == 0 || invalid != null) { skipped.Add($"{label} : question invalide"); continue; }

                var quiz = new Quizzes
                {
                    Title = dto.Title.Trim(),
                    DurationMinutes = Math.Clamp(dto.DurationMinutes, 1, 300),
                    LevelId = levelId,
                    SubjectId = subjectId,
                    Coefficient = dto.Coefficient,
                    IsActive = true,
                };
                foreach (var q in dto.Questions)
                {
                    quiz.Questions.Add(new Question
                    {
                        Statement = q.Statement.Trim(),
                        Type = QuestionType.QCM,
                        Options = q.Options,
                        CorrectAnswer = q.CorrectAnswer,
                        Explanation = q.Explanation?.Trim() ?? "",
                        Points = q.Points > 0 ? q.Points : 1,
                    });
                }
                _db.Quizzes.Add(quiz);
                existing.Add((Key(quiz.Title), levelId, subjectId));
                created.Add(label);
            }
            await _db.SaveChangesAsync();
            return Ok(new { created = created.Count, skipped = skipped.Count, createdQuizzes = created, skippedQuizzes = skipped });
        }
}
}
