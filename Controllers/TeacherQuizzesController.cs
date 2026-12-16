using ElearningAPI.DTOs.Quiz;
using ElearningAPI.DTOs.QuizAdmin;
using ElearningAPI.Helpers;
using ElearningAPI.Models.Quiz;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Quiz privés d'un enseignant : il les crée et les modifie, puis les attribue à ses classes.
    /// Ils n'apparaissent jamais dans le catalogue public (IsActive = false, OwnerTeacherId renseigné) :
    /// un élève ne peut les jouer que si un devoir de sa classe les utilise.
    /// </summary>
    [ApiController]
    [Route("api/teacher/my-quizzes")]
    [Authorize(Roles = "Teacher")]
    public class TeacherQuizzesController : ControllerBase
    {
        public const int MaxQuizzes = 50;
        public const int MaxQuestions = 60;

        private readonly AppDbContext _db;
        public TeacherQuizzesController(AppDbContext db) { _db = db; }

        private Guid Me => User.GetUserId() ?? Guid.Empty;

        private Task<Quizzes?> OwnQuizAsync(Guid id) =>
            _db.Quizzes.FirstOrDefaultAsync(q => q.Id == id && q.OwnerTeacherId == Me);

        /// <summary>Même forme que l'API admin (AdminQuiz) pour réutiliser l'éditeur.</summary>
        [HttpGet]
        public async Task<IActionResult> List() =>
            Ok(await _db.Quizzes.AsNoTracking().Where(q => q.OwnerTeacherId == Me)
                .OrderByDescending(q => q.CreatedAt)
                .Select(q => new
                {
                    q.Id, q.Title, q.DurationMinutes, IsActive = true, q.CreatedAt, q.ChapterId, q.SerieId, q.LevelId, q.SubjectId,
                    QuestionsCount = q.Questions.Count,
                    AssignmentsCount = _db.Assignments.Count(a => a.QuizId == q.Id),
                }).ToListAsync());

        public class QuizBody { public string? Title { get; set; } public int DurationMinutes { get; set; } public Guid? SubjectId { get; set; } public Guid? LevelId { get; set; } }

        private async Task<string?> CheckAsync(QuizBody dto)
        {
            var title = (dto.Title ?? "").Trim();
            if (title.Length < 2 || title.Length > 150) return "Le titre doit faire de 2 à 150 caractères.";
            if (dto.DurationMinutes < 1 || dto.DurationMinutes > 180) return "La durée doit être comprise entre 1 et 180 minutes.";
            if (dto.SubjectId == null || !await _db.Subjects.AnyAsync(s => s.Id == dto.SubjectId)) return "Choisis une matière.";
            if (dto.LevelId == null || !await _db.Levels.AnyAsync(l => l.Id == dto.LevelId)) return "Choisis une classe.";
            return null;
        }

        [HttpPost]
        public async Task<IActionResult> Create(QuizBody dto)
        {
            var error = await CheckAsync(dto);
            if (error != null) return BadRequest(error);
            if (await _db.Quizzes.CountAsync(q => q.OwnerTeacherId == Me) >= MaxQuizzes)
                return BadRequest($"Tu as atteint la limite de {MaxQuizzes} quiz : supprime les anciens.");
            var quiz = new Quizzes
            {
                Title = dto.Title!.Trim(), DurationMinutes = dto.DurationMinutes, SubjectId = dto.SubjectId!.Value, LevelId = dto.LevelId!.Value,
                Coefficient = 1, IsActive = false, OwnerTeacherId = Me,
            };
            _db.Quizzes.Add(quiz);
            await _db.SaveChangesAsync();
            return Ok(new { quizId = quiz.Id });
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, QuizBody dto)
        {
            var quiz = await OwnQuizAsync(id);
            if (quiz == null) return NotFound();
            var error = await CheckAsync(dto);
            if (error != null) return BadRequest(error);
            quiz.Title = dto.Title!.Trim();
            quiz.DurationMinutes = dto.DurationMinutes;
            quiz.SubjectId = dto.SubjectId!.Value;
            quiz.LevelId = dto.LevelId!.Value;
            await _db.SaveChangesAsync();
            return Ok(new { message = "ok" });
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var quiz = await _db.Quizzes.Include(q => q.Questions).FirstOrDefaultAsync(q => q.Id == id && q.OwnerTeacherId == Me);
            if (quiz == null) return NotFound();
            await ExamRules.RemovePartsOfQuizzesAsync(_db, _db.Quizzes.Where(q => q.Id == id).Select(q => q.Id));
            await _db.Assignments.Where(a => a.QuizId == id).ExecuteDeleteAsync();
            _db.Questions.RemoveRange(quiz.Questions);
            _db.Quizzes.Remove(quiz);
            await _db.SaveChangesAsync();
            return Ok(new { message = "ok" });
        }

        /// <summary>Questions d'un quiz, avec les réponses (même forme que /api/Quiz/questions-all).</summary>
        [HttpGet("{id:guid}/questions")]
        public async Task<IActionResult> Questions(Guid id)
        {
            if (await OwnQuizAsync(id) == null) return NotFound();
            var list = await _db.Questions.AsNoTracking().Where(q => q.QuizId == id).OrderBy(q => q.Id)
                .Select(q => new { q.Id, q.Statement, q.Type, q.Options, q.CorrectAnswer, q.Explanation, q.Points, q.ImageUrl, q.Unit, q.Tolerance, q.QuizId })
                .ToListAsync();
            return Ok(list);
        }

        private static QuestionRules.Fields ToFields(AddQuestionDto d) => new()
        {
            Statement = d.Statement, Type = d.Type, Options = d.Options, CorrectAnswer = d.CorrectAnswer,
            ImageUrl = null, Unit = d.Unit, Tolerance = d.Tolerance,
        };

        [HttpPost("{id:guid}/questions")]
        public async Task<IActionResult> AddQuestion(Guid id, AddQuestionDto dto)
        {
            if (await OwnQuizAsync(id) == null) return NotFound();
            if (await _db.Questions.CountAsync(q => q.QuizId == id) >= MaxQuestions)
                return BadRequest($"Un quiz est limité à {MaxQuestions} questions.");
            var f = ToFields(dto);
            var error = QuestionRules.Validate(f);
            if (error != null) return BadRequest(error);
            if (dto.Points < 0.5f || dto.Points > 20) return BadRequest("Les points doivent être compris entre 0,5 et 20.");
            var q = new Question
            {
                QuizId = id, Statement = f.Statement!, Type = f.Type, Options = f.Options, CorrectAnswer = f.CorrectAnswer,
                Explanation = dto.Explanation ?? "", Points = dto.Points, ImageUrl = null, Unit = f.Unit, Tolerance = f.Tolerance,
            };
            _db.Questions.Add(q);
            await _db.SaveChangesAsync();
            return Ok(new { questionId = q.Id });
        }

        [HttpPut("questions/{questionId:guid}")]
        public async Task<IActionResult> UpdateQuestion(Guid questionId, UpdateQuestionDto dto)
        {
            var q = await _db.Questions.FirstOrDefaultAsync(x => x.Id == questionId && x.Quiz.OwnerTeacherId == Me);
            if (q == null) return NotFound();
            var f = ToFields(new AddQuestionDto { Statement = dto.Statement, Type = dto.Type, Options = dto.Options, CorrectAnswer = dto.CorrectAnswer, Unit = dto.Unit, Tolerance = dto.Tolerance });
            var error = QuestionRules.Validate(f);
            if (error != null) return BadRequest(error);
            if (dto.Points < 0.5f || dto.Points > 20) return BadRequest("Les points doivent être compris entre 0,5 et 20.");
            q.Statement = f.Statement!; q.Type = f.Type; q.Options = f.Options; q.CorrectAnswer = f.CorrectAnswer;
            q.Explanation = dto.Explanation ?? ""; q.Points = dto.Points; q.ImageUrl = null; q.Unit = f.Unit; q.Tolerance = f.Tolerance;
            await _db.SaveChangesAsync();
            return Ok(new { message = "ok" });
        }

        [HttpDelete("questions/{questionId:guid}")]
        public async Task<IActionResult> DeleteQuestion(Guid questionId)
        {
            var q = await _db.Questions.FirstOrDefaultAsync(x => x.Id == questionId && x.Quiz.OwnerTeacherId == Me);
            if (q == null) return NotFound();
            _db.Questions.Remove(q);
            await _db.SaveChangesAsync();
            return Ok(new { message = "ok" });
        }
    }
}
