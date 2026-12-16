using ElearningAPI.DTOs.Quiz;
using ElearningAPI.Helpers;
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
        private readonly IWebHostEnvironment _env;

        private static readonly string[] AllowedImageExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
        private const long MaxImageBytes = 5 * 1024 * 1024;

        public QuizAdminController(AppDbContext db, IWebHostEnvironment env)
        {
            _db = db;
            _env = env;
        }

        /// <summary>Le chapitre d'un quiz doit être de la même matière et du même niveau que lui.</summary>
        private async Task<string?> CheckChapterAsync(Guid? chapterId, Guid subjectId, Guid levelId)
        {
            if (chapterId == null) return null;
            var chapter = await _db.Chapters.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chapterId);
            if (chapter == null) return "Chapitre introuvable.";
            if (chapter.SubjectId != subjectId || chapter.LevelId != levelId)
                return "Le chapitre doit être de la même matière et du même niveau que le quiz.";
            return null;
        }

        private string QuestionImagesFolder => Path.Combine(_env.ContentRootPath, "Uploads", "QuestionImages");

        /// <summary>Supprime le fichier d'un schéma s'il est dans Uploads/QuestionImages et plus utilisé.</summary>
        private async Task DeleteImageFileAsync(string? url, Guid exceptQuestionId)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith(QuestionRules.ImagePrefix, StringComparison.Ordinal)) return;
            if (await _db.Questions.AnyAsync(q => q.ImageUrl == url && q.Id != exceptQuestionId)) return;
            var path = Path.Combine(QuestionImagesFolder, Path.GetFileName(url));
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }

        // ----------------------------------------------------
        // UPLOAD d'un schéma / d'une figure pour une question
        // ----------------------------------------------------
        [HttpPost("question-image")]
        [RequestSizeLimit(MaxImageBytes + 1024)]
        public async Task<IActionResult> UploadQuestionImage(IFormFile file)
        {
            if (file == null || file.Length == 0) return BadRequest("Fichier manquant.");
            if (file.Length > MaxImageBytes) return BadRequest("Image trop lourde (5 Mo maximum).");
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedImageExtensions.Contains(ext)) return BadRequest("Formats acceptés : .jpg, .jpeg, .png, .webp.");

            Directory.CreateDirectory(QuestionImagesFolder);
            var fileName = $"{Guid.NewGuid():N}{ext}";
            await using (var stream = new FileStream(Path.Combine(QuestionImagesFolder, fileName), FileMode.Create))
                await file.CopyToAsync(stream);
            return Ok(new { url = QuestionRules.ImagePrefix + fileName });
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

            var chapterError = await CheckChapterAsync(dto.ChapterId, dto.SubjectId.Value, dto.LevelId.Value);
            if (chapterError != null)
                return BadRequest(chapterError);
            var serieError = await SerieRules.CheckContentAsync(_db, dto.SerieId, dto.LevelId.Value, dto.SubjectId);
            if (serieError != null)
                return BadRequest(serieError);

            var quiz = new Quizzes
            {
                Title = dto.Title,
                DurationMinutes = dto.DurationMinutes,
                SubjectId = dto.SubjectId.Value,
                LevelId = dto.LevelId.Value,
                ChapterId = dto.ChapterId,
                SerieId = dto.SerieId,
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

            var f = new QuestionRules.Fields
            {
                Statement = dto.Statement, Type = dto.Type, Options = dto.Options, CorrectAnswer = dto.CorrectAnswer,
                ImageUrl = dto.ImageUrl, Unit = dto.Unit, Tolerance = dto.Tolerance,
            };
            var error = QuestionRules.Validate(f);
            if (error != null) return BadRequest(error);

            var question = new Question
            {
                QuizId = quizId,
                Statement = f.Statement!,
                Type = f.Type,
                Options = f.Options,
                CorrectAnswer = f.CorrectAnswer,
                Explanation = dto.Explanation ?? "",
                Points = dto.Points,
                ImageUrl = f.ImageUrl,
                Unit = f.Unit,
                Tolerance = f.Tolerance,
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

            var f = new QuestionRules.Fields
            {
                Statement = dto.Statement, Type = dto.Type, Options = dto.Options, CorrectAnswer = dto.CorrectAnswer,
                ImageUrl = dto.ImageUrl, Unit = dto.Unit, Tolerance = dto.Tolerance,
            };
            var error = QuestionRules.Validate(f);
            if (error != null) return BadRequest(error);

            var oldImage = question.ImageUrl;
            question.Statement = f.Statement!;
            question.Type = f.Type;
            question.Options = f.Options;
            question.CorrectAnswer = f.CorrectAnswer;
            question.Explanation = dto.Explanation ?? "";
            question.Points = dto.Points;
            question.ImageUrl = f.ImageUrl;
            question.Unit = f.Unit;
            question.Tolerance = f.Tolerance;

            await _db.SaveChangesAsync();
            if (oldImage != question.ImageUrl) await DeleteImageFileAsync(oldImage, question.Id);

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

            var image = question.ImageUrl;
            _db.Questions.Remove(question);
            await _db.SaveChangesAsync();
            await DeleteImageFileAsync(image, question.Id);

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
            if (quiz.OwnerTeacherId != null)
                return BadRequest("Ce quiz est privé (créé par un enseignant) : il ne peut pas être publié.");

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

            // Un quiz retiré disparaît aussi des examens blancs qui l'utilisaient.
            await ExamRules.RemovePartsOfQuizzesAsync(_db, _db.Quizzes.Where(q => q.Id == quizId).Select(q => q.Id));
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

            var chapterError = await CheckChapterAsync(dto.ChapterId, dto.SubjectId, dto.LevelId);
            if (chapterError != null)
                return BadRequest(chapterError);
            var serieError = await SerieRules.CheckContentAsync(_db, dto.SerieId, dto.LevelId, dto.SubjectId);
            if (serieError != null)
                return BadRequest(serieError);

            // Mise à jour
            quiz.ChapterId = dto.ChapterId;
            quiz.SerieId = dto.SerieId;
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
            /// <summary>Facultatif : QCM (0, par défaut), TrueFalse (1), MultipleChoice (2) ou Numeric (3).</summary>
            public QuestionType Type { get; set; } = QuestionType.QCM;
            public List<string> Options { get; set; } = new();
            public string CorrectAnswer { get; set; } = "";
            public string? Explanation { get; set; }
            public float Points { get; set; } = 1;
            public string? ImageUrl { get; set; }
            public string? Unit { get; set; }
            public double? Tolerance { get; set; }
        }

        public class ImportQuizDto
        {
            public string Title { get; set; } = "";
            public string Level { get; set; } = "";
            public string Subject { get; set; } = "";
            public int DurationMinutes { get; set; } = 10;
            public float Coefficient { get; set; } = 1;
            /// <summary>Facultatif : nom du chapitre (créé s'il n'existe pas pour cette filière et cette matière).</summary>
            public string? Chapter { get; set; }
            /// <summary>Facultatif : nom de la série de la classe (elle doit exister) ; sans série, quiz commun à la classe.</summary>
            public string? Serie { get; set; }
            public List<ImportQuestionDto> Questions { get; set; } = new();
        }

        [HttpPost("import")]
        [RequestSizeLimit(5_000_000)]
        public async Task<IActionResult> Import(List<ImportQuizDto> quizzes)
        {
            static string Key(string s) => s.Trim().ToLowerInvariant();
            var levels = (await _db.Levels.ToListAsync()).GroupBy(l => Key(l.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var subjects = (await _db.Subjects.ToListAsync()).GroupBy(x => Key(x.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var existing = (await _db.Quizzes.ToListAsync())
                .GroupBy(q => (Key(q.Title), q.LevelId, q.SubjectId)).ToDictionary(g => g.Key, g => g.First());

            var seriesByName = (await _db.Series.ToListAsync()).ToDictionary(s => (s.LevelId, Key(s.Name)), s => s.Id);
            var chapters = (await _db.Chapters.ToListAsync())
                .GroupBy(c => (c.LevelId, c.SubjectId, c.SerieId, Key(c.Name))).ToDictionary(g => g.Key, g => g.First());

            var created = new List<string>();
            var skipped = new List<string>();
            foreach (var dto in quizzes ?? new())
            {
                var label = $"{dto.Title} ({dto.Level}, {dto.Subject})";
                if (string.IsNullOrWhiteSpace(dto.Title)) { skipped.Add("(sans titre) : titre manquant"); continue; }
                if (!levels.TryGetValue(Key(dto.Level), out var levelId)) { skipped.Add($"{label} : filière introuvable"); continue; }
                if (!subjects.TryGetValue(Key(dto.Subject), out var subjectId)) { skipped.Add($"{label} : matière introuvable"); continue; }
                Guid? serieId = null;
                if (!string.IsNullOrWhiteSpace(dto.Serie))
                {
                    if (!seriesByName.TryGetValue((levelId, Key(dto.Serie)), out var foundSerie)) { skipped.Add($"{label} : série introuvable"); continue; }
                    serieId = foundSerie;
                }
                Chapter? chapter = null;
                if (!string.IsNullOrWhiteSpace(dto.Chapter))
                {
                    var chapterName = dto.Chapter.Trim();
                    if (chapterName.Length > 150) { skipped.Add($"{label} : nom de chapitre trop long"); continue; }
                    if (!chapters.TryGetValue((levelId, subjectId, serieId, Key(chapterName)), out chapter))
                    {
                        var nextOrder = chapters.Values.Where(c => c.LevelId == levelId && c.SubjectId == subjectId).Select(c => c.Order).DefaultIfEmpty(0).Max() + 1;
                        chapter = new Chapter { Name = chapterName, LevelId = levelId, SubjectId = subjectId, SerieId = serieId, Order = nextOrder };
                        _db.Chapters.Add(chapter);
                        chapters[(levelId, subjectId, serieId, Key(chapterName))] = chapter;
                    }
                }

                if (existing.TryGetValue((Key(dto.Title), levelId, subjectId), out var present))
                {
                    // Quiz déjà là : on ne le recrée pas, mais on le range dans son chapitre s'il n'en a pas.
                    if (chapter != null && present.ChapterId == null) { present.Chapter = chapter; skipped.Add($"{label} : déjà présent (rangé dans « {chapter.Name} »)"); }
                    else skipped.Add($"{label} : déjà présent");
                    continue;
                }
                if (dto.Questions.Count == 0) { skipped.Add($"{label} : aucune question"); continue; }
                var fields = dto.Questions.Select(q => new QuestionRules.Fields
                {
                    Statement = q.Statement, Type = q.Type, Options = q.Options, CorrectAnswer = q.CorrectAnswer,
                    ImageUrl = q.ImageUrl, Unit = q.Unit, Tolerance = q.Tolerance,
                }).ToList();
                var problem = fields.Select((f, i) => (Error: QuestionRules.Validate(f), Number: i + 1)).FirstOrDefault(x => x.Error != null);
                if (problem.Error != null) { skipped.Add($"{label} : question {problem.Number} invalide ({problem.Error})"); continue; }

                var quiz = new Quizzes
                {
                    Chapter = chapter,
                    SerieId = serieId,
                    Title = dto.Title.Trim(),
                    DurationMinutes = Math.Clamp(dto.DurationMinutes, 1, 300),
                    LevelId = levelId,
                    SubjectId = subjectId,
                    Coefficient = dto.Coefficient,
                    IsActive = true,
                };
                for (var i = 0; i < dto.Questions.Count; i++)
                {
                    var q = dto.Questions[i];
                    var f = fields[i];
                    quiz.Questions.Add(new Question
                    {
                        Statement = f.Statement!,
                        Type = f.Type,
                        Options = f.Options,
                        CorrectAnswer = f.CorrectAnswer,
                        Explanation = q.Explanation?.Trim() ?? "",
                        Points = q.Points > 0 ? q.Points : 1,
                        ImageUrl = f.ImageUrl,
                        Unit = f.Unit,
                        Tolerance = f.Tolerance,
                    });
                }
                _db.Quizzes.Add(quiz);
                existing[(Key(quiz.Title), levelId, subjectId)] = quiz;
                created.Add(label);
            }
            await _db.SaveChangesAsync();
            return Ok(new { created = created.Count, skipped = skipped.Count, createdQuizzes = created, skippedQuizzes = skipped });
        }
}
}
