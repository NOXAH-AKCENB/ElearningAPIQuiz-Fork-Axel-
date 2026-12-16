using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Espace des administrateurs d'établissement : données détaillées des élèves de LEUR établissement
    /// (jamais ceux d'un autre) — activité, résultats, temps passé, points faibles, examens blancs.
    /// </summary>
    [ApiController]
    [Authorize(Roles = "SchoolAdmin")]
    [Route("api/school")]
    public class SchoolController : ControllerBase, Microsoft.AspNetCore.Mvc.Filters.IAsyncActionFilter
    {
        private readonly AppDbContext _db;
        private readonly Microsoft.Extensions.Caching.Memory.IMemoryCache _cache;
        public SchoolController(AppDbContext db, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) { _db = db; _cache = cache; }

        // Compte créé par un administrateur : le mot de passe provisoire doit d'abord être changé.
        [NonAction] public async Task OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context, Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
        {
            if (Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)
                && await _db.Users.AsNoTracking().AnyAsync(u => u.Id == uid && u.MustChangePassword))
            {
                context.Result = StatusCode(StatusCodes.Status403Forbidden, new { code = "PASSWORD_CHANGE_REQUIRED", message = "Change d'abord ton mot de passe provisoire." });
                return;
            }
            await next();
        }

        private async Task<Guid?> InstitutionIdAsync()
        {
            var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(raw, out var uid)) return null;
            return await _db.InstitutionAdmins.AsNoTracking().Where(a => a.UserId == uid).Select(a => (Guid?)a.InstitutionId).FirstOrDefaultAsync();
        }

        /// <summary>Dernière activité réelle : le plus récent entre le dernier quiz joué et LastActivityAt.</summary>
        private async Task<Dictionary<Guid, DateTime?>> LastActivityAsync(List<Guid> ids)
        {
            var played = await _db.Scores.AsNoTracking().Where(x => ids.Contains(x.StudentId))
                .GroupBy(x => x.StudentId).Select(g => new { Id = g.Key, Last = g.Max(x => x.TakenAt) }).ToDictionaryAsync(x => x.Id, x => x.Last);
            var stored = await _db.Students.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.LastActivityAt }).ToListAsync();
            return stored.ToDictionary(x => x.Id, x =>
            {
                played.TryGetValue(x.Id, out var p);
                DateTime? a = p == default ? null : p;
                return a == null ? x.LastActivityAt : x.LastActivityAt == null || a > x.LastActivityAt ? a : x.LastActivityAt;
            });
        }

        /// <summary>Filtres communs de l'espace établissement (tous facultatifs, cumulables).</summary>
        public class SchoolFilter
        {
            /// <summary>Classes (ids séparés par des virgules).</summary>
            public string? LevelIds { get; set; }
            public Guid? SerieId { get; set; }
            /// <summary>Sous-système : fr ou en.</summary>
            public string? System { get; set; }
            /// <summary>ok, risk ou inactive.</summary>
            public string? Status { get; set; }
            public string? Gender { get; set; }
            /// <summary>given ou missing : consentement enregistré ou non.</summary>
            public string? Consent { get; set; }
            public string? Q { get; set; }
        }

        private IQueryable<Student> ApplyFilter(IQueryable<Student> query, SchoolFilter f)
        {
            var levelIds = (f.LevelIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => Guid.TryParse(x, out var g) ? g : (Guid?)null).Where(g => g != null).Select(g => g!.Value).ToList();
            if (levelIds.Count > 0) query = query.Where(s => s.LevelId != null && levelIds.Contains(s.LevelId.Value));
            if (f.SerieId.HasValue) query = query.Where(s => s.SerieId == f.SerieId);
            if (f.System == "fr" || f.System == "en")
            {
                var sys = f.System;
                query = query.Where(s => s.LevelId != null && _db.Levels.Any(l => l.Id == s.LevelId && l.System == sys));
            }
            if (f.Consent == "given") query = query.Where(s => s.ConsentAt != null);
            if (f.Consent == "missing") query = query.Where(s => s.ConsentAt == null);
            if (!string.IsNullOrWhiteSpace(f.Gender)) { var g = f.Gender.Trim(); query = query.Where(s => s.Gender == g); }
            if (!string.IsNullOrWhiteSpace(f.Q)) { var t = f.Q.Trim().ToLower(); query = query.Where(s => s.Name.ToLower().Contains(t) || (s.Email != null && s.Email.ToLower().Contains(t))); }
            return query;
        }

        private static string StatusOf(DateTime? last, double? avg) =>
            last == null || last < DateTime.UtcNow.AddDays(-14) ? "inactive" : (avg != null && avg < 50 ? "risk" : "ok");

        private static double? Avg(IEnumerable<float> v) { var l = v.ToList(); return l.Count == 0 ? null : Math.Round(l.Average(), 1); }

        [HttpGet("me")]
        public async Task<IActionResult> Me()
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound("Aucun établissement rattaché à ce compte.");
            var inst = await _db.Institutions.AsNoTracking().Include(i => i.Levels).ThenInclude(l => l.Level).FirstAsync(i => i.Id == id);
            return Ok(new
            {
                inst.Id, inst.Name, inst.JoinCode, inst.Seats, inst.EndsAt, inst.IsActive,
                digestEnabled = await _db.InstitutionAdmins.Where(a => a.UserId == CurrentUserId()).Select(a => a.DigestEnabled).FirstOrDefaultAsync(),
                members = await _db.Students.CountAsync(s => s.InstitutionId == id),
                levels = inst.Levels.Select(l => new { l.LevelId, l.Level.Name, l.Level.System, l.Level.Order }).OrderBy(l => l.Order).ThenBy(l => l.Name).ToList(),
                series = await _db.Series.AsNoTracking().Where(x => inst.Levels.Select(l => l.LevelId).Contains(x.LevelId))
                    .OrderBy(x => x.Order).ThenBy(x => x.Name).Select(x => new { x.Id, x.Name, x.LevelId }).ToListAsync(),
            });
        }

        /// <summary>Vue d'ensemble : indicateurs, classes, matières, répartition des niveaux, évolution hebdomadaire.</summary>
        [HttpGet("overview")]
        public async Task<IActionResult> Overview([FromQuery] SchoolFilter f, [FromQuery] int days = 30)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            days = Math.Clamp(days, 1, 365);
            var since = DateTime.UtcNow.AddDays(-days);
            var members = await ApplyFilter(_db.Students.AsNoTracking().Where(s => s.InstitutionId == id), f)
                .Select(s => new { s.Id, s.Name, s.ClassName, s.LevelId, s.LastActivityAt, s.ConsentAt }).ToListAsync();
            var ids = members.Select(m => m.Id).ToList();
            var lastAct = await LastActivityAsync(ids);
            var scores = await _db.Scores.AsNoTracking().Where(x => ids.Contains(x.StudentId) && x.TakenAt >= since)
                .Select(x => new { x.StudentId, x.Value, x.TakenAt, x.TimeUsedSeconds, x.TimeUsedMinutes, Subject = x.Quiz.Subject.Name }).ToListAsync();
            if (!string.IsNullOrEmpty(f.Status))
            {
                var keep = members.Where(m => StatusOf(lastAct[m.Id], Avg(scores.Where(x => x.StudentId == m.Id).Select(x => x.Value))) == f.Status).ToList();
                var keepIds = keep.Select(m => m.Id).ToHashSet();
                members = keep;
                scores = scores.Where(x => keepIds.Contains(x.StudentId)).ToList();
            }
            var active = scores.Select(x => x.StudentId).Distinct().Count();
            var perStudent = members.Select(m => new { m.Id, avg = Avg(scores.Where(x => x.StudentId == m.Id).Select(x => x.Value)), n = scores.Count(x => x.StudentId == m.Id) }).ToList();
            var bands = new[]
            {
                new { label = "Moins de 50 %", count = perStudent.Count(x => x.avg != null && x.avg < 50) },
                new { label = "50 à 70 %", count = perStudent.Count(x => x.avg != null && x.avg >= 50 && x.avg < 70) },
                new { label = "70 % et plus", count = perStudent.Count(x => x.avg != null && x.avg >= 70) },
                new { label = "Sans activité", count = perStudent.Count(x => x.avg == null) },
            };
            var classes = members.GroupBy(m => string.IsNullOrEmpty(m.ClassName) ? "Sans classe" : m.ClassName).Select(g =>
            {
                var gs = scores.Where(x => g.Any(m => m.Id == x.StudentId)).ToList();
                return new { className = g.Key, students = g.Count(), active = gs.Select(x => x.StudentId).Distinct().Count(), quizzes = gs.Count, average = Avg(gs.Select(x => x.Value)) };
            }).OrderBy(c => c.className).ToList();
            var bySubject = scores.GroupBy(x => x.Subject).Select(g => new { subject = g.Key, plays = g.Count(), average = Avg(g.Select(x => x.Value)) }).OrderBy(x => x.average).ToList();
            var weekly = scores.GroupBy(x => x.TakenAt.Date.AddDays(-(((int)x.TakenAt.DayOfWeek + 6) % 7)))
                .OrderBy(g => g.Key).Select(g => new { week = g.Key.ToString("yyyy-MM-dd"), quizzes = g.Count(), average = Avg(g.Select(x => x.Value)) }).ToList();
            var seconds = scores.Sum(x => x.TimeUsedSeconds ?? x.TimeUsedMinutes * 60);
            return Ok(new
            {
                days, students = members.Count, activeStudents = active, quizzes = scores.Count,
                average = Avg(scores.Select(x => x.Value)), totalMinutes = seconds / 60,
                inactiveStudents = members.Count(m => lastAct[m.Id] == null || lastAct[m.Id] < since),
                consentMissing = members.Count(m => m.ConsentAt == null),
                bands, classes, bySubject, weekly,
            });
        }

        /// <summary>Liste détaillée des élèves, avec filtres et tri côté client.</summary>
        [HttpGet("students")]
        public async Task<IActionResult> Students([FromQuery] SchoolFilter f, [FromQuery] int days = 30)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            return Ok(await BuildStudentRows(id.Value, Math.Clamp(days, 1, 365), f));
        }

        private async Task<List<StudentRow>> BuildStudentRows(Guid institutionId, int days, SchoolFilter f)
        {
            var since = DateTime.UtcNow.AddDays(-days);
            var query = ApplyFilter(_db.Students.AsNoTracking().Where(s => s.InstitutionId == institutionId), f);
            var members = await query.OrderBy(s => s.Name).Select(s => new { s.Id, s.Name, s.FirstName, s.Email, s.Phone, s.ClassName, s.LastActivityAt, s.CreatedAt, s.ConsentAt, s.IsActive }).ToListAsync();
            var ids = members.Select(m => m.Id).ToList();
            var lastAct = await LastActivityAsync(ids);
            var scores = await _db.Scores.AsNoTracking().Where(x => ids.Contains(x.StudentId) && x.TakenAt >= since)
                .Select(x => new { x.StudentId, x.Value, x.TimeUsedSeconds, x.TimeUsedMinutes }).ToListAsync();
            var exams = await _db.MockExamAttempts.AsNoTracking().Where(a => ids.Contains(a.StudentId) && a.FinishedAt != null && a.FinishedAt >= since)
                .Select(a => new { a.StudentId, a.Average20 }).ToListAsync();
            return members.Select(m =>
            {
                var mine = scores.Where(x => x.StudentId == m.Id).ToList();
                var ex = exams.Where(x => x.StudentId == m.Id).ToList();
                var avg = Avg(mine.Select(x => x.Value));
                var last = lastAct[m.Id];
                var status = StatusOf(last, avg);
                return new StudentRow
                {
                    Id = m.Id, Name = m.Name, FirstName = m.FirstName, Email = m.Email, Phone = m.Phone, ClassName = m.ClassName,
                    Quizzes = mine.Count, Average = avg, Minutes = mine.Sum(x => x.TimeUsedSeconds ?? x.TimeUsedMinutes * 60) / 60,
                    Exams = ex.Count, ExamAverage = Avg(ex.Where(x => x.Average20 != null).Select(x => x.Average20!.Value)),
                    LastActivity = last, Status = status, Consent = m.ConsentAt != null, Suspended = !m.IsActive,
                };
            }).Where(r => string.IsNullOrEmpty(f.Status) || r.Status == f.Status).ToList();
        }

        public class StudentRow
        {
            public Guid Id { get; set; }
            public string Name { get; set; } = "";
            public string? FirstName { get; set; }
            public string? Email { get; set; }
            public string? Phone { get; set; }
            public string ClassName { get; set; } = "";
            public int Quizzes { get; set; }
            public double? Average { get; set; }
            public int Minutes { get; set; }
            public int Exams { get; set; }
            public double? ExamAverage { get; set; }
            public DateTime? LastActivity { get; set; }
            /// <summary>ok, risk (moyenne &lt; 50 %), inactive (aucune activité depuis 14 jours).</summary>
            public string Status { get; set; } = "ok";
            public bool Consent { get; set; }
            public bool Suspended { get; set; }
        }

        /// <summary>Fiche détaillée d'un élève de l'établissement.</summary>
        [HttpGet("students/{studentId:guid}")]
        public async Task<IActionResult> Student(Guid studentId, [FromQuery] int days = 90)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            var s = await _db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == studentId && x.InstitutionId == id);
            if (s == null) return NotFound("Élève introuvable dans votre établissement.");
            await AuditAsync(id.Value, "view_student", s.Id, s.Name);
            days = Math.Clamp(days, 1, 365);
            var since = DateTime.UtcNow.AddDays(-days);

            var scores = await _db.Scores.AsNoTracking().Where(x => x.StudentId == studentId && x.TakenAt >= since).OrderByDescending(x => x.TakenAt)
                .Select(x => new { x.Id, x.Value, x.TakenAt, x.TimeUsedSeconds, x.TimeUsedMinutes, x.QuizId, Title = x.Quiz.Title, Subject = x.Quiz.Subject.Name }).ToListAsync();
            var attempts = await _db.QuestionAttempts.AsNoTracking().Where(a => a.StudentId == studentId && a.AnsweredAt >= since && a.Source == "quiz")
                .Select(a => new { a.QuizId, a.IsCorrect, a.Seconds }).ToListAsync();
            var timed = attempts.Where(a => a.Seconds != null).ToList();
            var wrong = attempts.Where(a => !a.IsCorrect).ToList();

            var chapterByQuiz = await _db.Quizzes.AsNoTracking().Where(q => q.ChapterId != null)
                .Select(q => new { q.Id, Chapter = _db.Chapters.Where(c => c.Id == q.ChapterId).Select(c => c.Name).FirstOrDefault(), Subject = q.Subject.Name, q.Title })
                .ToDictionaryAsync(x => x.Id);
            var quizInfo = await _db.Quizzes.AsNoTracking().Where(q => wrong.Select(w => w.QuizId).Contains(q.Id)).Select(q => new { q.Id, q.Title, Subject = q.Subject.Name }).ToDictionaryAsync(x => x.Id);
            var weak = wrong.GroupBy(w => w.QuizId).Select(g =>
            {
                chapterByQuiz.TryGetValue(g.Key, out var c);
                quizInfo.TryGetValue(g.Key, out var qi);
                var total = attempts.Count(a => a.QuizId == g.Key);
                return new { label = c?.Chapter ?? qi?.Title ?? "Quiz", subject = c?.Subject ?? qi?.Subject, wrong = g.Count(), total, rate = Math.Round(g.Count() * 100.0 / Math.Max(1, total), 0) };
            }).OrderByDescending(x => x.wrong).Take(6).ToList();

            var exams = await _db.MockExamAttempts.AsNoTracking().Where(a => a.StudentId == studentId && a.FinishedAt != null)
                .OrderByDescending(a => a.FinishedAt)
                .Select(a => new { a.Id, Title = a.MockExam.Title, Type = (int)a.MockExam.ExamType, a.FinishedAt, a.Average20, a.Passes, a.MockExam.PassMark }).Take(10).ToListAsync();

            var weekly = scores.GroupBy(x => x.TakenAt.Date.AddDays(-(((int)x.TakenAt.DayOfWeek + 6) % 7)))
                .OrderBy(g => g.Key).Select(g => new { week = g.Key.ToString("yyyy-MM-dd"), quizzes = g.Count(), average = Avg(g.Select(x => x.Value)) }).ToList();

            return Ok(new
            {
                profile = new { s.Id, s.Name, s.FirstName, s.Email, s.Phone, s.ClassName, s.CreatedAt, s.IsActive, consent = s.ConsentAt != null, consentAt = s.ConsentAt, consentNote = s.ConsentNote, LastActivityAt = (await LastActivityAsync(new List<Guid> { studentId }))[studentId], s.LastConnectedAt },
                days,
                summary = new
                {
                    quizzes = scores.Count,
                    average = Avg(scores.Select(x => x.Value)),
                    best = scores.Count > 0 ? Math.Round(scores.Max(x => x.Value), 0) : (double?)null,
                    minutes = scores.Sum(x => x.TimeUsedSeconds ?? x.TimeUsedMinutes * 60) / 60,
                    avgSecondsPerQuestion = timed.Count > 0 ? Math.Round(timed.Average(a => a.Seconds!.Value), 0) : (double?)null,
                    hastyWrongRate = wrong.Count(w => w.Seconds != null) > 0 ? Math.Round(wrong.Count(w => w.Seconds != null && w.Seconds <= 5) * 100.0 / wrong.Count(w => w.Seconds != null), 0) : (double?)null,
                    questionsAnswered = attempts.Count,
                    successRate = attempts.Count > 0 ? Math.Round(attempts.Count(a => a.IsCorrect) * 100.0 / attempts.Count, 0) : (double?)null,
                },
                bySubject = scores.GroupBy(x => x.Subject).Select(g => new { subject = g.Key, plays = g.Count(), average = Avg(g.Select(x => x.Value)), last = g.Max(x => x.TakenAt) }).OrderBy(x => x.average).ToList(),
                weakChapters = weak,
                recent = scores.Take(20).Select(x => new { x.Id, x.Title, x.Subject, value = Math.Round(x.Value, 0), x.TakenAt, seconds = x.TimeUsedSeconds ?? x.TimeUsedMinutes * 60 }).ToList(),
                exams,
                weekly,
            });
        }

        // -------- Actions sur les comptes élèves, consentement, journal, récapitulatif --------

        private Guid? CurrentUserId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var g) ? g : null;

        private async Task AuditAsync(Guid institutionId, string action, Guid? studentId, string? studentName, string? detail = null)
        {
            var uid = CurrentUserId();
            if (uid == null) return;
            var name = await _db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Name).FirstOrDefaultAsync() ?? "";
            _db.SchoolAuditLogs.Add(new ElearningAPI.Models.Institutions.SchoolAuditLog
            {
                InstitutionId = institutionId, UserId = uid.Value, UserName = name, Action = action,
                StudentId = studentId, StudentName = studentName, Detail = detail,
            });
            await _db.SaveChangesAsync();
        }

        private async Task<Student?> OwnStudentAsync(Guid institutionId, Guid studentId) =>
            await _db.Students.FirstOrDefaultAsync(x => x.Id == studentId && x.InstitutionId == institutionId);

        /// <summary>Génère un mot de passe provisoire (affiché une seule fois) ; l'élève devra le changer.</summary>
        [HttpPost("students/{studentId:guid}/reset-password")]
        public async Task<IActionResult> ResetPassword(Guid studentId)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            var s = await OwnStudentAsync(id.Value, studentId);
            if (s == null) return NotFound("Élève introuvable dans votre établissement.");
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == studentId);
            if (user == null) return NotFound();
            const string alphabet = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var temp = new string(Enumerable.Range(0, 10).Select(_ => alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray()) + "7";
            var hash = ElearningAPI.Helpers.PasswordHasher.Hash(temp);
            user.PasswordHash = hash; s.PasswordHash = hash; user.MustChangePassword = true;
            var tokens = await _db.RefreshTokens.Where(r => r.UserId == studentId && r.RevokedAt == null).ToListAsync();
            foreach (var t in tokens) t.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await AuditAsync(id.Value, "reset_password", s.Id, s.Name);
            return Ok(new { temporaryPassword = temp });
        }

        public class SuspendDto { public bool Suspended { get; set; } }

        /// <summary>Suspend (ou rétablit) l'accès d'un élève de l'établissement. Réversible.</summary>
        [HttpPost("students/{studentId:guid}/suspend")]
        public async Task<IActionResult> Suspend(Guid studentId, SuspendDto dto)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            var s = await OwnStudentAsync(id.Value, studentId);
            if (s == null) return NotFound("Élève introuvable dans votre établissement.");
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == studentId);
            s.IsActive = !dto.Suspended;
            if (user != null) user.IsActive = !dto.Suspended;
            if (dto.Suspended)
                foreach (var t in await _db.RefreshTokens.Where(r => r.UserId == studentId && r.RevokedAt == null).ToListAsync()) t.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            _cache.Remove($"acct-active:{studentId}");
            await AuditAsync(id.Value, dto.Suspended ? "suspend" : "reactivate", s.Id, s.Name);
            return Ok(new { suspended = dto.Suspended });
        }

        public class ConsentDto { public bool Given { get; set; } public string? Note { get; set; } }

        /// <summary>Enregistre (ou retire) le consentement de l'élève / de ses parents pour le suivi nominatif.</summary>
        [HttpPut("students/{studentId:guid}/consent")]
        public async Task<IActionResult> Consent(Guid studentId, ConsentDto dto)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            var s = await OwnStudentAsync(id.Value, studentId);
            if (s == null) return NotFound("Élève introuvable dans votre établissement.");
            s.ConsentAt = dto.Given ? DateTime.UtcNow : null;
            var note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
            s.ConsentNote = dto.Given ? (note != null && note.Length > 200 ? note[..200] : note) : null;
            await _db.SaveChangesAsync();
            await AuditAsync(id.Value, dto.Given ? "consent_given" : "consent_removed", s.Id, s.Name, s.ConsentNote);
            return Ok(new { consent = dto.Given, consentAt = s.ConsentAt, consentNote = s.ConsentNote });
        }

        /// <summary>Journal des consultations et actions de tous les administrateurs de l'établissement.</summary>
        [HttpGet("audit")]
        public async Task<IActionResult> Audit([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            pageSize = Math.Clamp(pageSize, 10, 200); page = Math.Max(1, page);
            var q = _db.SchoolAuditLogs.AsNoTracking().Where(a => a.InstitutionId == id);
            var total = await q.CountAsync();
            var items = await q.OrderByDescending(a => a.At).Skip((page - 1) * pageSize).Take(pageSize)
                .Select(a => new { a.Id, a.At, a.UserName, a.Action, a.StudentId, a.StudentName, a.Detail }).ToListAsync();
            return Ok(new { total, page, pageSize, items });
        }

        public class DigestDto { public bool Enabled { get; set; } }

        /// <summary>Active ou coupe le récapitulatif hebdomadaire reçu par e-mail.</summary>
        [HttpPut("digest")]
        public async Task<IActionResult> SetDigest(DigestDto dto)
        {
            var uid = CurrentUserId();
            var a = await _db.InstitutionAdmins.FirstOrDefaultAsync(x => x.UserId == uid);
            if (a == null) return NotFound();
            a.DigestEnabled = dto.Enabled;
            await _db.SaveChangesAsync();
            return Ok(new { enabled = a.DigestEnabled });
        }

        /// <summary>Envoie tout de suite le récapitulatif à l'administrateur connecté (aperçu).</summary>
        [HttpPost("digest/send-now")]
        public async Task<IActionResult> SendDigestNow([FromServices] ElearningAPI.Services.SchoolDigestService digest)
        {
            var uid = CurrentUserId();
            if (uid == null) return Unauthorized();
            var ok = await digest.SendToAsync(uid.Value, DateTime.UtcNow);
            return ok ? Ok(new { sent = true }) : BadRequest("Envoi impossible : adresse e-mail absente ou service d'e-mail non configuré.");
        }

        /// <summary>Export CSV (ouvrable dans Excel) de la liste des élèves.</summary>
        [HttpGet("students.csv")]
        public async Task<IActionResult> Export([FromQuery] SchoolFilter f, [FromQuery] int days = 30)
        {
            var id = await InstitutionIdAsync();
            if (id == null) return NotFound();
            var rows = await BuildStudentRows(id.Value, Math.Clamp(days, 1, 365), f);
            await AuditAsync(id.Value, "export_csv", null, null, $"{rows.Count} élève(s)");
            string C(string? v) => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
            string N(double? v) => v?.ToString("0.#", CultureInfo.InvariantCulture) ?? "";
            var sb = new StringBuilder("Nom;Prénom;Classe;Email;Téléphone;Quiz;Moyenne %;Minutes;Examens blancs;Moyenne examens /20;Dernière activité;Statut;Consentement\r\n");
            foreach (var r in rows)
                sb.Append(string.Join(';', C(r.Name), C(r.FirstName), C(r.ClassName), C(r.Email), C(r.Phone), r.Quizzes, N(r.Average), r.Minutes, r.Exams, N(r.ExamAverage), r.LastActivity?.ToString("yyyy-MM-dd") ?? "", r.Status, r.Consent ? "oui" : "non")).Append("\r\n");
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", "eleves.csv");
        }
    }
}
