using System.Globalization;
using ElearningAPI.Helpers;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Parcours de révision : répartit les chapitres de la classe de l'élève entre aujourd'hui et la date de l'examen.
    /// Priorité aux chapitres faibles (meilleur score &lt; 80 %), puis aux chapitres jamais travaillés, dans l'ordre du programme.
    /// L'avancement se déduit des quiz réalisés : aucun suivi manuel.
    /// </summary>
    [ApiController]
    [Authorize(Roles = "Student")]
    [Route("api/plan")]
    public class PlanController : ControllerBase
    {
        internal const float MasteredThreshold = 80f;
        private readonly AppDbContext _db;
        private readonly AccessService _access;
        public PlanController(AppDbContext db, AccessService access) { _db = db; _access = access; }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string? date = null)
        {
            var studentId = User.GetUserId();
            var viewer = await _access.GetViewerAsync(HttpContext);
            var levelId = viewer.FiliereId;
            var today = DateTime.UtcNow.Date;

            // Date d'examen : choix de l'élève (?date=) sinon prochain examen officiel de sa classe.
            string? examName = null; DateTime? examDate = null; var custom = false;
            if (!string.IsNullOrWhiteSpace(date))
            {
                if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return BadRequest("Date invalide (format AAAA-MM-JJ).");
                examDate = d.Date; examName = "Mon examen"; custom = true;
            }
            else
            {
                var ev = await _db.ExamEvents.AsNoTracking()
                    .Where(e => e.Date >= today && (e.LevelId == null || e.LevelId == levelId))
                    .OrderBy(e => e.Date).FirstOrDefaultAsync();
                if (ev != null) { examName = ev.Name; examDate = ev.Date.Date; }
            }

            if (levelId == null)
                return Ok(new { needsClass = true, exam = (object?)null, weeks = Array.Empty<object>(), summary = new { total = 0, done = 0, remaining = 0 } });
            if (examDate == null || examDate < today)
                return Ok(new { needsDate = true, exam = (object?)null, weeks = Array.Empty<object>(), summary = new { total = 0, done = 0, remaining = 0 } });

            var subjectIds = await (await _access.VisibleSubjectsAsync(viewer)).Select(s => s.Id).ToListAsync();
            var chapters = await _access.VisibleToSerie(_db.Chapters.AsNoTracking(), viewer)
                .Where(c => c.LevelId == levelId && subjectIds.Contains(c.SubjectId))
                .Select(c => new { c.Id, c.Name, c.Order, c.SubjectId, SubjectName = c.Subject.Name }).ToListAsync();
            var chapterIds = chapters.Select(c => c.Id).ToList();
            var quizzes = await _db.Quizzes.AsNoTracking()
                .Where(q => q.IsActive && q.ChapterId != null && chapterIds.Contains(q.ChapterId.Value))
                .Select(q => new { q.Id, q.Title, ChapterId = q.ChapterId!.Value }).ToListAsync();
            var quizIds = quizzes.Select(q => q.Id).ToList();
            var scores = await _db.Scores.AsNoTracking()
                .Where(s => s.StudentId == studentId && quizIds.Contains(s.QuizId))
                .Select(s => new { s.QuizId, s.Value }).ToListAsync();
            var bestByQuiz = scores.GroupBy(s => s.QuizId).ToDictionary(g => g.Key, g => g.Max(x => x.Value));

            var items = chapters.Where(c => quizzes.Any(q => q.ChapterId == c.Id)).Select(c =>
            {
                var qs = quizzes.Where(q => q.ChapterId == c.Id).ToList();
                var tried = qs.Where(q => bestByQuiz.ContainsKey(q.Id)).ToList();
                float? best = tried.Count == 0 ? null : tried.Max(q => bestByQuiz[q.Id]);
                // Quiz proposé : le moins bien réussi (ou le premier jamais tenté).
                var next = qs.OrderBy(q => bestByQuiz.TryGetValue(q.Id, out var v) ? v : -1f).First();
                var status = best == null ? "todo" : best >= MasteredThreshold ? "done" : "weak";
                return new { c.Id, c.Name, c.Order, c.SubjectId, c.SubjectName, QuizId = next.Id, QuizTitle = next.Title, Best = best, Status = status };
            }).ToList();

            var todo = items.Where(i => i.Status != "done")
                .OrderBy(i => i.Status == "weak" ? 0 : 1)
                .ThenBy(i => i.Status == "weak" ? i.Best ?? 0 : 0)
                .ThenBy(i => i.Order).ThenBy(i => i.SubjectName).ToList();
            var done = items.Count - todo.Count;

            var daysLeft = (int)(examDate.Value - today).TotalDays;
            var weekCount = Math.Clamp((int)Math.Ceiling(daysLeft / 7.0), 1, 26);
            // Dernières semaines : examens blancs et révision générale, donc moins de nouveaux chapitres.
            var workWeeks = weekCount >= 3 ? weekCount - Math.Min(2, weekCount / 3) : weekCount;
            var perWeek = todo.Count == 0 ? 0 : (int)Math.Ceiling(todo.Count / (double)workWeeks);

            var weeks = Enumerable.Range(0, weekCount).Select(w =>
            {
                var start = today.AddDays(w * 7);
                var end = start.AddDays(6) > examDate.Value ? examDate.Value : start.AddDays(6);
                var tasks = w < workWeeks ? todo.Skip(w * perWeek).Take(perWeek).Select(i => new
                {
                    chapterId = i.Id, chapterName = i.Name, subjectId = i.SubjectId, subjectName = i.SubjectName,
                    quizId = i.QuizId, quizTitle = i.QuizTitle, status = i.Status, best = i.Best,
                }).ToList() : null;
                return new
                {
                    index = w + 1, start, end,
                    current = w == 0,
                    focus = w >= workWeeks ? "mock" : "learn",
                    tasks = tasks ?? new(),
                };
            }).ToList();

            return Ok(new
            {
                exam = new { name = examName, date = examDate, daysLeft, custom },
                weeks,
                summary = new { total = items.Count, done, remaining = todo.Count, perWeek },
            });
        }
    }
}
