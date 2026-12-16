using ElearningAPI.Helpers;
using ElearningAPI.Models.Classes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>Côté élève : rejoindre la classe d'un enseignant, voir ses devoirs, savoir qui consulte ses résultats.</summary>
    [ApiController]
    [Route("api/classes")]
    [Authorize(Roles = "Student")]
    public class ClassesController : ControllerBase
    {
        private readonly AppDbContext _db;
        public ClassesController(AppDbContext db) { _db = db; }

        private Guid Me => User.GetUserId() ?? Guid.Empty;

        public class JoinDto
        {
            public string Code { get; set; } = "";
            /// <summary>L'élève a lu et accepté que son enseignant voie ses résultats aux devoirs.</summary>
            public bool Accepted { get; set; }
        }

        [HttpPost("join")]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Join(JoinDto dto)
        {
            if (dto == null || !dto.Accepted)
                return BadRequest("Tu dois accepter que ton enseignant voie tes résultats aux devoirs pour rejoindre sa classe.");
            var code = ClassRules.NormalizeCode(dto.Code);
            var c = await _db.TeacherClasses.Include(x => x.Teacher).FirstOrDefaultAsync(x => x.JoinCode == code);
            if (c == null || !c.JoinOpen || !c.Teacher.IsActive) return NotFound("Code invalide ou classe fermée.");

            if (await _db.ClassMembers.AnyAsync(m => m.ClassId == c.Id && m.StudentId == Me))
                return Ok(new { id = c.Id, name = c.Name, teacherName = c.Teacher.Name, alreadyMember = true });
            if (await _db.ClassMembers.CountAsync(m => m.StudentId == Me) >= ClassRules.MaxClassesPerStudent)
                return BadRequest($"Tu peux rejoindre {ClassRules.MaxClassesPerStudent} classes au plus : quitte-en une d'abord.");
            if (await _db.ClassMembers.CountAsync(m => m.ClassId == c.Id) >= ClassRules.MaxMembersPerClass)
                return BadRequest("Cette classe est complète.");

            _db.ClassMembers.Add(new ClassMember { ClassId = c.Id, StudentId = Me });
            await _db.SaveChangesAsync();
            return Ok(new { id = c.Id, name = c.Name, teacherName = c.Teacher.Name });
        }

        [HttpGet("mine")]
        public async Task<IActionResult> Mine()
        {
            var list = await _db.ClassMembers.AsNoTracking().Where(m => m.StudentId == Me)
                .OrderBy(m => m.Class.Name)
                .Select(m => new { id = m.ClassId, name = m.Class.Name, teacherName = m.Class.Teacher.Name, joinedAt = m.JoinedAt })
                .ToListAsync();
            return Ok(list);
        }

        [HttpDelete("{id:guid}/leave")]
        public async Task<IActionResult> Leave(Guid id)
        {
            var removed = await _db.ClassMembers.Where(m => m.ClassId == id && m.StudentId == Me).ExecuteDeleteAsync();
            return removed == 0 ? NotFound() : Ok(new { message = "Tu as quitté la classe." });
        }

        /// <summary>Devoirs de toutes mes classes, avec mon état pour chacun.</summary>
        [HttpGet("assignments")]
        public async Task<IActionResult> Assignments()
        {
            var classIds = await _db.ClassMembers.Where(m => m.StudentId == Me).Select(m => m.ClassId).ToListAsync();
            if (classIds.Count == 0) return Ok(new List<object>());
            var rows = await _db.Assignments.AsNoTracking().Where(a => classIds.Contains(a.ClassId))
                .Select(a => new
                {
                    Assignment = a, ClassName = a.Class.Name, TeacherName = a.Class.Teacher.Name,
                    QuizTitle = a.Quiz.Title, Subject = a.Quiz.Subject.Name, a.Quiz.DurationMinutes, Questions = a.Quiz.Questions.Count,
                }).ToListAsync();
            var quizIds = rows.Select(r => r.Assignment.QuizId).Distinct().ToList();
            var scores = await _db.Scores.AsNoTracking().Where(s => s.StudentId == Me && quizIds.Contains(s.QuizId))
                .Select(s => new { s.QuizId, s.Value, s.TakenAt }).ToListAsync();
            var now = DateTime.UtcNow;

            var list = rows.Select(r =>
            {
                var k = ClassRules.Evaluate(r.Assignment, scores.Where(s => s.QuizId == r.Assignment.QuizId).Select(s => (s.Value, s.TakenAt)), now);
                return new
                {
                    id = r.Assignment.Id, classId = r.Assignment.ClassId, className = r.ClassName, teacherName = r.TeacherName,
                    quizId = r.Assignment.QuizId, quizTitle = r.QuizTitle, subjectName = r.Subject, durationMinutes = r.DurationMinutes, questionsCount = r.Questions,
                    instructions = r.Assignment.Instructions, dueAt = r.Assignment.DueAt, createdAt = r.Assignment.CreatedAt,
                    status = k.Status, best = k.Best, submittedAt = k.SubmittedAt,
                };
            })
            // À faire d'abord (les plus urgents en premier), puis les devoirs rendus.
            .OrderBy(x => x.status is ClassRules.Done or ClassRules.DoneLate ? 1 : 0)
            .ThenBy(x => x.dueAt ?? DateTime.MaxValue).ThenByDescending(x => x.createdAt)
            .ToList();
            return Ok(list);
        }

        /// <summary>Qui a consulté les résultats de mes classes (transparence).</summary>
        [HttpGet("access-log")]
        public async Task<IActionResult> AccessLog()
        {
            var classIds = await _db.ClassMembers.Where(m => m.StudentId == Me).Select(m => m.ClassId).ToListAsync();
            var list = await _db.TeacherAccessLogs.AsNoTracking().Where(l => classIds.Contains(l.ClassId))
                .OrderByDescending(l => l.At).Take(50)
                .Select(l => new { teacherName = l.TeacherName, className = l.ClassName, action = l.Action, detail = l.Detail, at = l.At })
                .ToListAsync();
            return Ok(list);
        }
    }
}
