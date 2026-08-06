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

        public QuizController(AppDbContext db)
        {
            _db = db;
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
                var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                int count = await _db.GuestQuizAttempts
                    .CountAsync(a => a.IpAddress == ip);

                if (count >= 3)
                    return Unauthorized("Veuillez vous connecter pour continuer.");

                _db.GuestQuizAttempts.Add(new GuestQuizAttempt
                {
                    IpAddress = ip,
                    QuizId = quizId,
                    TakenAt = DateTime.UtcNow
                });

                await _db.SaveChangesAsync();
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
                userId = Guid.Parse(
                    User.FindFirst("sub")?.Value ??
                    User.FindFirst("nameid")?.Value ??
                    User.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value ??
                    throw new Exception("User ID claim not found in token")
                );
            }
            else
            {
                var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                int count = await _db.GuestQuizAttempts
                    .CountAsync(a => a.IpAddress == ip);

                if (count > 3)
                    return Unauthorized("Veuillez vous connecter pour obtenir la correction.");
            }

            int correct = 0;
            int wrong = 0;

            foreach (var answer in dto.Answers)
            {
                var q = quiz.Questions.FirstOrDefault(x => x.Id == answer.QuestionId);
                if (q == null) continue;

                if (!string.IsNullOrWhiteSpace(q.CorrectAnswer) &&
                    !string.IsNullOrWhiteSpace(answer.Answer) &&
                    q.CorrectAnswer.Trim().ToLower() == answer.Answer.Trim().ToLower())
                    correct++;
                else
                    wrong++;
            }

            float scoreValue = quiz.Questions.Count == 0
                ? 0
                : (float)correct / quiz.Questions.Count * 100;

            if (isAuthenticated)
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
            }

            return Ok(new
            {
                correctAnswers = correct,
                wrongAnswers = wrong,
                score = scoreValue
            });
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