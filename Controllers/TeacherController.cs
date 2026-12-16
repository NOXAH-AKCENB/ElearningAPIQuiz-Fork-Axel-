using ElearningAPI.Helpers;
using ElearningAPI.Models.Classes;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Espace enseignant : classes, élèves inscrits avec le code, devoirs et résultats.
    /// Un enseignant ne voit jamais que ses propres classes et, dans chacune, les résultats des devoirs qu'il a attribués.
    /// </summary>
    [ApiController]
    [Route("api/teacher")]
    [Authorize(Roles = "Teacher")]
    public class TeacherController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly PushService _push;
        private readonly ILogger<TeacherController> _log;

        public TeacherController(AppDbContext db, PushService push, ILogger<TeacherController> log)
        { _db = db; _push = push; _log = log; }

        private Guid Me => User.GetUserId() ?? Guid.Empty;

        private Task<TeacherClass?> OwnClassAsync(Guid id) =>
            _db.TeacherClasses.FirstOrDefaultAsync(c => c.Id == id && c.TeacherId == Me);

        private async Task LogAsync(TeacherClass c, string action, string? detail = null)
        {
            // Une même consultation répétée en peu de temps n'est consignée qu'une fois (journal lisible pour l'élève).
            var since = DateTime.UtcNow.AddMinutes(-30);
            var dup = await _db.TeacherAccessLogs.AnyAsync(l => l.TeacherId == Me && l.ClassId == c.Id && l.Action == action && l.Detail == detail && l.At >= since);
            if (dup) return;
            var name = await _db.Users.Where(u => u.Id == Me).Select(u => u.Name).FirstOrDefaultAsync() ?? "";
            _db.TeacherAccessLogs.Add(new TeacherAccessLog
            {
                ClassId = c.Id, ClassName = c.Name, TeacherId = Me, TeacherName = name, Action = action,
                Detail = detail != null && detail.Length > 300 ? detail[..300] : detail,
            });
        }

        // ---------------- Classes ----------------

        [HttpGet("classes")]
        public async Task<IActionResult> Classes()
        {
            var list = await _db.TeacherClasses.AsNoTracking().Where(c => c.TeacherId == Me)
                .OrderBy(c => c.Name)
                .Select(c => new
                {
                    id = c.Id, name = c.Name, joinCode = c.JoinCode, joinOpen = c.JoinOpen, createdAt = c.CreatedAt,
                    members = c.Members.Count, assignments = c.Assignments.Count,
                }).ToListAsync();
            return Ok(list);
        }

        public class ClassDto { public string Name { get; set; } = ""; public bool? JoinOpen { get; set; } }

        private static string? CleanName(string? name)
        {
            var n = (name ?? "").Trim();
            return n.Length is >= 2 and <= 120 ? n : null;
        }

        [HttpPost("classes")]
        public async Task<IActionResult> CreateClass(ClassDto dto)
        {
            var name = CleanName(dto?.Name);
            if (name == null) return BadRequest("Le nom de la classe doit faire entre 2 et 120 caractères.");
            if (await _db.TeacherClasses.CountAsync(c => c.TeacherId == Me) >= ClassRules.MaxClassesPerTeacher)
                return BadRequest($"Tu peux créer {ClassRules.MaxClassesPerTeacher} classes au plus.");
            var c = new TeacherClass { TeacherId = Me, Name = name, JoinCode = await UniqueCodeAsync() };
            _db.TeacherClasses.Add(c);
            await _db.SaveChangesAsync();
            return Ok(new { id = c.Id, name = c.Name, joinCode = c.JoinCode, joinOpen = c.JoinOpen });
        }

        private async Task<string> UniqueCodeAsync()
        {
            for (var i = 0; i < 10; i++)
            {
                var code = ClassRules.NewJoinCode();
                if (!await _db.TeacherClasses.AnyAsync(c => c.JoinCode == code)) return code;
            }
            throw new InvalidOperationException("Impossible de générer un code unique.");
        }

        [HttpPut("classes/{id:guid}")]
        public async Task<IActionResult> UpdateClass(Guid id, ClassDto dto)
        {
            var c = await OwnClassAsync(id);
            if (c == null) return NotFound();
            var name = CleanName(dto?.Name);
            if (name == null) return BadRequest("Le nom de la classe doit faire entre 2 et 120 caractères.");
            c.Name = name;
            if (dto!.JoinOpen != null) c.JoinOpen = dto.JoinOpen.Value;
            await _db.SaveChangesAsync();
            return Ok(new { id = c.Id, name = c.Name, joinOpen = c.JoinOpen });
        }

        /// <summary>Nouveau code : l'ancien ne fonctionne plus (utile s'il a circulé), les élèves déjà inscrits restent.</summary>
        [HttpPost("classes/{id:guid}/new-code")]
        public async Task<IActionResult> NewCode(Guid id)
        {
            var c = await OwnClassAsync(id);
            if (c == null) return NotFound();
            c.JoinCode = await UniqueCodeAsync();
            await _db.SaveChangesAsync();
            return Ok(new { joinCode = c.JoinCode });
        }

        [HttpDelete("classes/{id:guid}")]
        public async Task<IActionResult> DeleteClass(Guid id)
        {
            var c = await OwnClassAsync(id);
            if (c == null) return NotFound();
            _db.TeacherClasses.Remove(c);
            await _db.SaveChangesAsync();
            return Ok(new { message = "Classe supprimée." });
        }

        [HttpGet("classes/{id:guid}")]
        public async Task<IActionResult> ClassDetail(Guid id)
        {
            var c = await _db.TeacherClasses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.TeacherId == Me);
            if (c == null) return NotFound();

            var members = await _db.ClassMembers.AsNoTracking().Where(m => m.ClassId == id)
                .Select(m => new { m.StudentId, m.Student.Name, m.Student.FirstName, m.JoinedAt }).ToListAsync();
            var assignments = await _db.Assignments.AsNoTracking().Where(a => a.ClassId == id)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => new { Assignment = a, QuizTitle = a.Quiz.Title, Subject = a.Quiz.Subject.Name, Level = a.Quiz.Level.Name, Questions = a.Quiz.Questions.Count })
                .ToListAsync();

            var ids = members.Select(m => m.StudentId).ToList();
            var quizIds = assignments.Select(a => a.Assignment.QuizId).Distinct().ToList();
            var scores = ids.Count == 0 || quizIds.Count == 0 ? new() : (await _db.Scores.AsNoTracking()
                .Where(s => ids.Contains(s.StudentId) && quizIds.Contains(s.QuizId))
                .Select(s => new { s.StudentId, s.QuizId, s.Value, s.TakenAt }).ToListAsync());
            var now = DateTime.UtcNow;

            IEnumerable<ClassRules.Completion> Completions(Assignment a, IEnumerable<Guid> students) =>
                students.Select(st => ClassRules.Evaluate(a, scores.Where(s => s.StudentId == st && s.QuizId == a.QuizId).Select(s => (s.Value, s.TakenAt)), now));

            var assignmentRows = assignments.Select(x =>
            {
                var comps = Completions(x.Assignment, ids).ToList();
                var done = comps.Where(k => k.Best != null).ToList();
                return new
                {
                    id = x.Assignment.Id, quizId = x.Assignment.QuizId, quizTitle = x.QuizTitle, subjectName = x.Subject, levelName = x.Level, questionsCount = x.Questions,
                    instructions = x.Assignment.Instructions, dueAt = x.Assignment.DueAt, createdAt = x.Assignment.CreatedAt,
                    members = ids.Count, done = done.Count, late = comps.Count(k => k.Status == ClassRules.DoneLate),
                    average = done.Count == 0 ? (double?)null : Math.Round(done.Average(k => (double)k.Best!.Value), 1),
                };
            }).ToList();

            var memberRows = members.OrderBy(m => m.Name).Select(m => new
            {
                studentId = m.StudentId, name = ClassRules.DisplayName(m.Name, m.FirstName), joinedAt = m.JoinedAt,
                done = assignments.Count(a => scores.Any(s => s.StudentId == m.StudentId && s.QuizId == a.Assignment.QuizId && s.TakenAt >= a.Assignment.CreatedAt)),
                total = assignments.Count,
            }).ToList();

            return Ok(new { id = c.Id, name = c.Name, joinCode = c.JoinCode, joinOpen = c.JoinOpen, createdAt = c.CreatedAt, members = memberRows, assignments = assignmentRows });
        }

        [HttpDelete("classes/{id:guid}/members/{studentId:guid}")]
        public async Task<IActionResult> RemoveMember(Guid id, Guid studentId)
        {
            var c = await OwnClassAsync(id);
            if (c == null) return NotFound();
            var removed = await _db.ClassMembers.Where(m => m.ClassId == id && m.StudentId == studentId).ExecuteDeleteAsync();
            return removed == 0 ? NotFound() : Ok(new { message = "Élève retiré de la classe." });
        }

        // ---------------- Devoirs ----------------

        /// <summary>Quiz que l'enseignant peut attribuer : tous les quiz actifs, filtrables.</summary>
        [HttpGet("quizzes")]
        public async Task<IActionResult> Quizzes([FromQuery] string? search, [FromQuery] Guid? levelId, [FromQuery] Guid? subjectId)
        {
            var q = _db.Quizzes.AsNoTracking().Where(x => (x.IsActive || x.OwnerTeacherId == Me) && x.Questions.Any());
            if (levelId.HasValue) q = q.Where(x => x.LevelId == levelId.Value);
            if (subjectId.HasValue) q = q.Where(x => x.SubjectId == subjectId.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                q = q.Where(x => x.Title.ToLower().Contains(term) || x.Subject.Name.ToLower().Contains(term));
            }
            var list = await q.OrderByDescending(x => x.OwnerTeacherId == Me).ThenBy(x => x.Title.ToLower()).Take(40).Select(x => new
            {
                id = x.Id, title = x.Title, durationMinutes = x.DurationMinutes, questionsCount = x.Questions.Count,
                subjectName = x.Subject.Name, levelName = x.Level.Name, mine = x.OwnerTeacherId == Me,
            }).ToListAsync();
            return Ok(list);
        }

        public class AssignmentDto { public Guid QuizId { get; set; } public DateTime? DueAt { get; set; } public string? Instructions { get; set; } }

        [HttpPost("classes/{id:guid}/assignments")]
        public async Task<IActionResult> CreateAssignment(Guid id, AssignmentDto dto)
        {
            var c = await OwnClassAsync(id);
            if (c == null) return NotFound();
            var quiz = await _db.Quizzes.AsNoTracking().Where(q => q.Id == dto.QuizId && (q.IsActive || q.OwnerTeacherId == Me)).Select(q => new { q.Id, q.Title }).FirstOrDefaultAsync();
            if (quiz == null) return BadRequest("Quiz introuvable.");
            var due = dto.DueAt?.ToUniversalTime();
            if (due != null && due < DateTime.UtcNow) return BadRequest("La date limite doit être dans le futur.");
            var instructions = string.IsNullOrWhiteSpace(dto.Instructions) ? null : dto.Instructions.Trim();
            if (instructions != null && instructions.Length > 500) return BadRequest("Les consignes font 500 caractères au plus.");
            if (await _db.Assignments.CountAsync(a => a.ClassId == id) >= 200) return BadRequest("Cette classe a déjà trop de devoirs : supprime les anciens.");

            var a = new Assignment { ClassId = id, QuizId = quiz.Id, DueAt = due, Instructions = instructions };
            _db.Assignments.Add(a);
            await _db.SaveChangesAsync();

            // Notification aux élèves de la classe (au mieux : un échec d'envoi ne bloque pas le devoir).
            var students = await _db.ClassMembers.Where(m => m.ClassId == id).Select(m => new { m.StudentId, m.Student.Language }).ToListAsync();
            foreach (var s in students)
            {
                try
                {
                    var en = s.Language == "en";
                    var title = en ? "New assignment" : "Nouveau devoir";
                    var body = en ? $"{c.Name}: {quiz.Title}" + (due != null ? $" — due {due:yyyy-MM-dd}" : "") : $"{c.Name} : {quiz.Title}" + (due != null ? $" — à rendre le {due:dd/MM/yyyy}" : "");
                    await _push.SendAsync(s.StudentId, title, body, "/app/devoirs");
                }
                catch (Exception ex) { _log.LogWarning(ex, "Notification de devoir non envoyée"); }
            }
            return Ok(new { id = a.Id });
        }

        [HttpDelete("assignments/{id:guid}")]
        public async Task<IActionResult> DeleteAssignment(Guid id)
        {
            var removed = await _db.Assignments.Where(a => a.Id == id && a.Class.TeacherId == Me).ExecuteDeleteAsync();
            return removed == 0 ? NotFound() : Ok(new { message = "Devoir supprimé." });
        }

        [HttpGet("assignments/{id:guid}/results")]
        public async Task<IActionResult> Results(Guid id)
        {
            var a = await _db.Assignments.AsNoTracking().Include(x => x.Class).Include(x => x.Quiz)
                .FirstOrDefaultAsync(x => x.Id == id && x.Class.TeacherId == Me);
            if (a == null) return NotFound();

            var members = await _db.ClassMembers.AsNoTracking().Where(m => m.ClassId == a.ClassId)
                .Select(m => new { m.StudentId, m.Student.Name, m.Student.FirstName }).ToListAsync();
            var ids = members.Select(m => m.StudentId).ToList();
            var scores = await _db.Scores.AsNoTracking().Where(s => s.QuizId == a.QuizId && ids.Contains(s.StudentId) && s.TakenAt >= a.CreatedAt)
                .Select(s => new { s.StudentId, s.Value, s.TakenAt }).ToListAsync();
            var now = DateTime.UtcNow;

            var students = members.Select(m =>
            {
                var k = ClassRules.Evaluate(a, scores.Where(s => s.StudentId == m.StudentId).Select(s => (s.Value, s.TakenAt)), now);
                return new { studentId = m.StudentId, name = ClassRules.DisplayName(m.Name, m.FirstName), status = k.Status, best = k.Best, attempts = k.Attempts, submittedAt = k.SubmittedAt };
            }).OrderBy(s => s.name).ToList();

            var done = students.Where(s => s.best != null).ToList();

            // Questions les plus ratées par la classe depuis l'attribution du devoir.
            var attempts = await _db.QuestionAttempts.AsNoTracking()
                .Where(t => t.QuizId == a.QuizId && ids.Contains(t.StudentId) && t.AnsweredAt >= a.CreatedAt)
                .Select(t => new { t.QuestionId, t.IsCorrect }).ToListAsync();
            var hard = attempts.GroupBy(t => t.QuestionId)
                .Select(g => new { QuestionId = g.Key, Attempts = g.Count(), Wrong = g.Count(t => !t.IsCorrect) })
                .Where(x => x.Wrong > 0).OrderByDescending(x => (double)x.Wrong / x.Attempts).ThenByDescending(x => x.Attempts).Take(5).ToList();
            var hardIds = hard.Select(h => h.QuestionId).ToList();
            var statements = await _db.Questions.AsNoTracking().Where(q => hardIds.Contains(q.Id)).ToDictionaryAsync(q => q.Id, q => q.Statement);

            await LogAsync(a.Class, "view_results", a.Quiz.Title);
            await _db.SaveChangesAsync();

            return Ok(new
            {
                assignmentId = a.Id, classId = a.ClassId, className = a.Class.Name, quizId = a.QuizId, quizTitle = a.Quiz.Title,
                instructions = a.Instructions, dueAt = a.DueAt, createdAt = a.CreatedAt,
                summary = new
                {
                    members = students.Count, done = done.Count, late = students.Count(s => s.status == ClassRules.DoneLate),
                    overdue = students.Count(s => s.status == ClassRules.Overdue),
                    average = done.Count == 0 ? (double?)null : Math.Round(done.Average(s => (double)s.best!.Value), 1),
                },
                students,
                hardQuestions = hard.Select(h => new
                {
                    questionId = h.QuestionId, statement = ClassRules.PlainStatement(statements.GetValueOrDefault(h.QuestionId, "")),
                    attempts = h.Attempts, wrong = h.Wrong, wrongRate = Math.Round(100.0 * h.Wrong / h.Attempts),
                }),
            });
        }
    }
}
