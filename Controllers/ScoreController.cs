using ElearningAPI.Helpers;
using ElearningAPI.DTOs.Score;
using ElearningAPI.Models.Score;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ScoreController : ControllerBase
    {
        private readonly AppDbContext _db;

        public ScoreController(AppDbContext db)
        {
            _db = db;
        }

        // ----------------------------------------------------
        // 1. GET MY SCORES (Student only)
        // ----------------------------------------------------
        [Authorize(Roles = "Student")]
        [HttpGet("my")]
        public async Task<IActionResult> GetMyScores()
        {

            var userId = User.GetUserId();

            if (userId == null)
                return Unauthorized("Invalid token: missing user id claim.");

            var studentId = userId.Value;

            var scores = await _db.Scores
                .Where(s => s.StudentId == studentId)
                .Include(s => s.Quiz)
                .OrderByDescending(s => s.TakenAt)
                .Select(s => new ScoreHistoryDto
                {
                    ScoreId = s.Id,
                    QuizId = s.QuizId,
                    QuizTitle = s.Quiz.Title,
                    SubjectName = s.Quiz.Subject.Name,
                    LevelName = s.Quiz.Level.Name,
                    QuestionsCount = s.Quiz.Questions.Count,
                    SubjectId = s.Quiz.SubjectId,
                    LevelId = s.Quiz.LevelId,
                    Value = s.Value,
                    TimeUsedMinutes = s.TimeUsedMinutes,
                    TakenAt = s.TakenAt
                })
                .ToListAsync();

            return Ok(scores);
        }

        // ----------------------------------------------------
        // 1b. DÉTAIL D'UN RÉSULTAT AVEC CORRIGÉ (élève propriétaire ou admin)
        // ----------------------------------------------------
        [Authorize]
        [HttpGet("{scoreId:guid}")]
        public async Task<IActionResult> GetScoreDetail(Guid scoreId)
        {
            var score = await _db.Scores
                .Include(s => s.Quiz).ThenInclude(q => q.Questions)
                .Include(s => s.Quiz).ThenInclude(q => q.Subject)
                .Include(s => s.Quiz).ThenInclude(q => q.Level)
                .FirstOrDefaultAsync(s => s.Id == scoreId);

            if (score == null)
                return NotFound("Score not found");

            if (score.StudentId != User.GetUserId() && !User.IsInRole("Admin"))
                return StatusCode(StatusCodes.Status403Forbidden, "Not your score");

            List<ElearningAPI.DTOs.Quiz.FinishQuizAnswerDto> answers;
            try
            {
                answers = System.Text.Json.JsonSerializer.Deserialize<List<ElearningAPI.DTOs.Quiz.FinishQuizAnswerDto>>(
                    score.AnswersJson,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            }
            catch (System.Text.Json.JsonException)
            {
                answers = new();
            }

            var corrections = QuizController.BuildCorrections(score.Quiz.Questions, answers);

            return Ok(new
            {
                scoreId = score.Id,
                quizId = score.QuizId,
                quizTitle = score.Quiz.Title,
                subjectName = score.Quiz.Subject.Name,
                levelName = score.Quiz.Level.Name,
                score = score.Value,
                grade = ElearningAPI.Helpers.ExamRules.GradeFor(score.Quiz.Level, score.Value),
                timeUsedMinutes = score.TimeUsedMinutes,
                timeUsedSeconds = score.TimeUsedSeconds,
                takenAt = score.TakenAt,
                correctAnswers = corrections.Count(c => c.IsCorrect),
                questionsCount = corrections.Count,
                corrections
            });
        }

        // ----------------------------------------------------
        // 2. GET SCORES BY QUIZ (Admin only)
        // ----------------------------------------------------
        [Authorize(Roles = "Admin")]
        [HttpGet("quiz/{quizId}")]
        public async Task<IActionResult> GetScoresByQuiz(Guid quizId)
        {
            var scores = await _db.Scores
                .Where(s => s.QuizId == quizId)
                .Include(s => s.Student)
                .OrderByDescending(s => s.Value)
                .Select(s => new ScoreByQuizDto
                {
                    StudentId = s.StudentId,
                    StudentName = s.Student.Name,
                    Score = s.Value,
                    TimeUsedMinutes = s.TimeUsedMinutes,
                    TakenAt = s.TakenAt
                })
                .ToListAsync();

            return Ok(scores);
        }

        // ----------------------------------------------------
        // 3. GET ALL SCORES (Admin only)
        // ----------------------------------------------------
        [Authorize(Roles = "Admin")]
        [HttpGet("all")]
        public async Task<IActionResult> GetAllScores()
        {
            var scores = await _db.Scores
                .Include(s => s.Student)
                .Include(s => s.Quiz)
                .OrderByDescending(s => s.TakenAt)
                .Select(s => new ScoreAdminDto
                {
                    StudentId = s.StudentId,
                    StudentName = s.Student.Name,
                    QuizTitle = s.Quiz.Title,
                    SubjectId = s.Quiz.SubjectId,
                    LevelId = s.Quiz.LevelId,
                    Score = s.Value,
                    TimeUsedMinutes = s.TimeUsedMinutes,
                    TakenAt = s.TakenAt
                })
                .ToListAsync();

            return Ok(scores);
        }
    }
}
