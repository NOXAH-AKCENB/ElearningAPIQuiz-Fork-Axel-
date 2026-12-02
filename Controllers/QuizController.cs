using ElearningAPI.Helpers;
using ElearningAPI.DTOs.Quiz;
using ElearningAPI.Models;
using ElearningAPI.Models.Quiz;
using ElearningAPI.Models.Score;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class QuizController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IConfiguration _config;

        public QuizController(AppDbContext db, IConfiguration config)
        {
            _db = db;
            _config = config;
        }

        // -----------------------------
        // CATALOGUE (public) : quiz actifs, filtres optionnels
        // GET /api/Quiz/catalog?levelId=&subjectId=&search=
        // -----------------------------
        [HttpGet("catalog")]
        public async Task<IActionResult> GetCatalog(
            [FromQuery] Guid? levelId,
            [FromQuery] Guid? subjectId,
            [FromQuery] string? search)
        {
            var query = _db.Quizzes.Where(q => q.IsActive);

            if (levelId.HasValue) query = query.Where(q => q.LevelId == levelId.Value);
            if (subjectId.HasValue) query = query.Where(q => q.SubjectId == subjectId.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(q => q.Title.ToLower().Contains(term) || q.Subject.Name.ToLower().Contains(term));
            }

            var quizzes = await query
                .OrderByDescending(q => q.CreatedAt)
                .Select(q => new QuizCatalogItem
                {
                    Id = q.Id,
                    Title = q.Title,
                    DurationMinutes = q.DurationMinutes,
                    QuestionsCount = q.Questions.Count,
                    SubjectId = q.SubjectId,
                    SubjectName = q.Subject.Name,
                    LevelId = q.LevelId,
                    LevelName = q.Level.Name,
                    CreatedAt = q.CreatedAt
                })
                .ToListAsync();

            return Ok(quizzes);
        }

        /// <summary>
        /// Invité : un quiz déjà commencé reste accessible ; sinon il faut rester
        /// sous le quota de quiz corrigés (GuestLimits:CorrectedQuizzes).
        /// </summary>
        private async Task<(bool allowed, int limit, int used)> GuestQuizAccessAsync(Guid quizId, bool register)
        {
            var ip = GuestAccess.ClientIp(HttpContext);
            var limit = GuestAccess.CorrectedQuizzesLimit(_config);

            var started = await _db.GuestQuizAttempts
                .Where(a => a.IpAddress == ip)
                .Select(a => a.QuizId)
                .Distinct()
                .ToListAsync();

            if (started.Contains(quizId))
                return (true, limit, started.Count);

            if (!register || started.Count >= limit)
                return (false, limit, started.Count);

            _db.GuestQuizAttempts.Add(new GuestQuizAttempt { IpAddress = ip, QuizId = quizId, TakenAt = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return (true, limit, started.Count + 1);
        }

        // -----------------------------
        // 1. GET LEVELS (public)
        // -----------------------------
        [HttpGet("levels")]
        public async Task<IActionResult> GetLevels()
        {
            var levels = await _db.Levels
                .OrderBy(l => l.Name.ToLower())
                .Select(l => new {
                    l.Id,
                    l.Name
                })
                .ToListAsync();

            return Ok(levels);
        }

        // -----------------------------
        // 2. GET SUBJECTS (public)
        // -----------------------------
        [HttpGet("subjects")]
        public async Task<IActionResult> GetSubjects()
        {
            var subjects = await _db.Subjects
                .OrderBy(s => s.Name.ToLower())
                .Select(s => new {
                    s.Id,
                    s.Name
                })
                .ToListAsync();

            return Ok(subjects);
        }

        // -----------------------------
        // 3. GET QUIZZES BY LEVEL + SUBJECT (public)
        // -----------------------------
        [HttpGet]
        public async Task<IActionResult> GetQuizzes([FromQuery] Guid levelId, [FromQuery] Guid subjectId)
        {
            var quizzes = await _db.Quizzes
                .Where(q => q.LevelId == levelId && q.SubjectId == subjectId && q.IsActive)
                .OrderBy(q => q.Title.ToLower())
                .Select(q => new QuizListDto
                {
                    Id = q.Id,
                    Title = q.Title,
                    DurationMinutes = q.DurationMinutes,
                    QuestionsCount = q.Questions.Count
                })
                .ToListAsync();

            return Ok(quizzes);
        }

        // -----------------------------
        // 4. START QUIZ (public)
        // -----------------------------
        [HttpPost("start/{quizId}")]
        public async Task<IActionResult> StartQuiz(Guid quizId)
        {
            var quiz = await _db.Quizzes
                .Include(q => q.Questions)
                .FirstOrDefaultAsync(q => q.Id == quizId);

            if (quiz == null)
                return NotFound("Quiz not found");

            var isAuthenticated = User.Identity?.IsAuthenticated ?? false;

            if (!isAuthenticated)
            {
                var (allowed, limit, _) = await GuestQuizAccessAsync(quizId, register: true);
                if (!allowed)
                    return StatusCode(StatusCodes.Status403Forbidden, GuestAccess.LimitReached(
                        "Créez un compte gratuit pour faire plus de quiz corrigés.", limit));
            }

            return Ok(new QuizStartDto
            {
                QuizId = quiz.Id,
                Title = quiz.Title,
                DurationMinutes = quiz.DurationMinutes,
                Questions = quiz.Questions.Select(q => new QuizQuestionDto
                {
                    QuestionId = q.Id,
                    Statement = q.Statement,
                    Options = q.Options
                }).ToList()
            });
        }

        // -----------------------------
        // 5. ANSWER QUESTION (public)
        // -----------------------------
        [HttpPost("answer")]
        public async Task<IActionResult> AnswerQuestion(AnswerQuestionDto dto)
        {
            var question = await _db.Questions.FirstOrDefaultAsync(q => q.Id == dto.QuestionId);

            if (question == null)
                return NotFound("Question not found");

            if (!(User.Identity?.IsAuthenticated ?? false))
            {
                var (allowed, limit, _) = await GuestQuizAccessAsync(question.QuizId, register: false);
                if (!allowed)
                    return StatusCode(StatusCodes.Status403Forbidden, GuestAccess.LimitReached(
                        "Créez un compte gratuit pour faire plus de quiz corrigés.", limit));
            }

            bool correct = question.CorrectAnswer.Trim().ToLower() ==
                           dto.Answer.Trim().ToLower();

            return Ok(new AnswerFeedbackDto
            {
                Correct = correct,
                Explanation = question.Explanation
            });
        }

        // -----------------------------
        // 6. FINISH QUIZ (public + students)
        // -----------------------------
        [HttpPost("finish")]
        public async Task<IActionResult> FinishQuiz(FinishQuizDto dto)
        {
            var quiz = await _db.Quizzes
                .Include(q => q.Questions)
                .FirstOrDefaultAsync(q => q.Id == dto.QuizId);

            if (quiz == null)
                return NotFound("Quiz not found");

            var isAuthenticated = User.Identity?.IsAuthenticated ?? false;
            Guid? userId = null;

            if (isAuthenticated)
            {
                userId = User.GetUserId();
                if (userId == null)
                    return Unauthorized("Invalid token");
            }
            else
            {
                var (allowed, limit, _) = await GuestQuizAccessAsync(quiz.Id, register: false);
                if (!allowed)
                    return StatusCode(StatusCodes.Status403Forbidden, GuestAccess.LimitReached(
                        "Créez un compte gratuit pour obtenir la correction.", limit));
            }

            var corrections = BuildCorrections(quiz.Questions, dto.Answers);
            int correct = corrections.Count(c => c.IsCorrect);
            int wrong = corrections.Count - correct;

            float scoreValue = quiz.Questions.Count == 0
                ? 0
                : (float)Math.Round(correct * 100.0 / quiz.Questions.Count, 1);

            var isStudent = isAuthenticated && User.IsInRole("Student");

            Guid? scoreId = null;

            if (isStudent)
            {
                var score = new Score
                {
                    StudentId = userId!.Value,
                    QuizId = quiz.Id,
                    Value = scoreValue,
                    TimeUsedMinutes = dto.TimeUsedMinutes,
                    AnswersJson = System.Text.Json.JsonSerializer.Serialize(dto.Answers)
                };

                _db.Scores.Add(score);
                await _db.SaveChangesAsync();
                scoreId = score.Id;
            }

            return Ok(new
            {
                correctAnswers = correct,
                wrongAnswers = wrong,
                score = scoreValue,
                scoreId,
                questionsCount = quiz.Questions.Count,
                corrections
            });
        }

        /// <summary>
        /// Corrigé détaillé : une entrée par question du quiz, dans l'ordre du quiz.
        /// </summary>
        internal static List<QuestionCorrectionDto> BuildCorrections(
            IEnumerable<Question> questions,
            IEnumerable<FinishQuizAnswerDto> answers)
        {
            var byQuestion = answers
                .GroupBy(a => a.QuestionId)
                .ToDictionary(g => g.Key, g => g.Last().Answer);

            return questions.Select(q =>
            {
                byQuestion.TryGetValue(q.Id, out var userAnswer);
                var isCorrect = !string.IsNullOrWhiteSpace(q.CorrectAnswer)
                    && !string.IsNullOrWhiteSpace(userAnswer)
                    && q.CorrectAnswer.Trim().ToLower() == userAnswer.Trim().ToLower();

                return new QuestionCorrectionDto
                {
                    QuestionId = q.Id,
                    Statement = q.Statement,
                    Options = q.Options,
                    CorrectAnswer = q.CorrectAnswer,
                    UserAnswer = userAnswer,
                    IsCorrect = isCorrect,
                    Explanation = q.Explanation
                };
            }).ToList();
        }

        // -----------------------------
        // 7. GET ALL QUIZZES (Admin)
        // -----------------------------
        [HttpGet("all")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllQuizzes(
            [FromQuery] Guid? levelId,
            [FromQuery] Guid? subjectId,
            [FromQuery] bool? isActive)
        {
            var query = _db.Quizzes
                .Include(q => q.Level)
                .Include(q => q.Subject)
                .Include(q => q.Questions)
                .AsQueryable();

            if (levelId.HasValue)
                query = query.Where(q => q.LevelId == levelId.Value);

            if (subjectId.HasValue)
                query = query.Where(q => q.SubjectId == subjectId.Value);

            if (isActive.HasValue)
                query = query.Where(q => q.IsActive == isActive.Value);

            var quizzes = await query
                .OrderBy(q => q.Title.ToLower())
                .Select(q => new {
                    q.Id,
                    q.Title,
                    q.DurationMinutes,
                    q.IsActive,
                    q.CreatedAt,
                    LevelId = q.LevelId,
                    SubjectId = q.SubjectId,
                    QuestionsCount = q.Questions.Count
                })
                .ToListAsync();

            return Ok(quizzes);
        }

        // -----------------------------
        // 8. GET ALL QUESTIONS (Admin)
        // -----------------------------
        [HttpGet("questions-all")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllQuestions(
            [FromQuery] Guid? quizId,
            [FromQuery] Guid? levelId,
            [FromQuery] Guid? subjectId)
        {
            var query = _db.Questions
                .Include(q => q.Quiz)
                .ThenInclude(z => z.Level)
                .Include(q => q.Quiz)
                .ThenInclude(z => z.Subject)
                .AsQueryable();

            if (quizId.HasValue)
                query = query.Where(q => q.QuizId == quizId.Value);

            if (levelId.HasValue)
                query = query.Where(q => q.Quiz.LevelId == levelId.Value);

            if (subjectId.HasValue)
                query = query.Where(q => q.Quiz.SubjectId == subjectId.Value);

            var questions = await query
                .OrderBy(q => q.Quiz.Title.ToLower())
                .Select(q => new {
                    q.Id,
                    q.Statement,
                    q.Type,
                    q.Options,
                    q.CorrectAnswer,
                    q.Explanation,
                    q.Points,
                    QuizId = q.QuizId,
                    LevelId = q.Quiz.LevelId,
                    SubjectId = q.Quiz.SubjectId
                })
                .ToListAsync();

            return Ok(questions);
        }
    }
}