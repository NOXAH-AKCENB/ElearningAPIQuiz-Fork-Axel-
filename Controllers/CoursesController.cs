using ElearningAPI.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>Cours structurés côté élève : reprise là où il s'est arrêté.</summary>
    [ApiController]
    [Route("api/courses")]
    [Authorize(Roles = "Student")]
    public class CoursesController : ControllerBase
    {
        private readonly AppDbContext _db;
        public CoursesController(AppDbContext db) { _db = db; }

        /// <summary>Le dernier cours entamé et non terminé, avec l'étape à reprendre (null si aucun).</summary>
        [HttpGet("continue")]
        public async Task<IActionResult> Continue()
        {
            var me = User.GetUserId() ?? Guid.Empty;
            var fromLessons = await _db.LessonCompletions.AsNoTracking().Where(c => c.StudentId == me)
                .Where(c => _db.ChapterActivities.Any(a => a.LessonId == c.LessonId))
                .OrderByDescending(c => c.CompletedAt).Take(20)
                .Select(c => new { ChapterId = c.Lesson.ChapterId, At = c.CompletedAt }).ToListAsync();
            var fromQuizzes = await _db.Scores.AsNoTracking().Where(s => s.StudentId == me)
                .Join(_db.ChapterActivities, s => s.QuizId, a => a.QuizId, (s, a) => new { a.ChapterId, At = s.TakenAt })
                .OrderByDescending(x => x.At).Take(20).ToListAsync();
            var chapters = fromLessons.Select(x => (x.ChapterId, x.At)).Concat(fromQuizzes.Select(x => (x.ChapterId, x.At)))
                .GroupBy(x => x.ChapterId).Select(g => (Id: g.Key, At: g.Max(x => x.At))).OrderByDescending(x => x.At).Take(10).ToList();
            foreach (var (id, _) in chapters)
            {
                var state = await CourseRules.LoadAsync(_db, id, me);
                if (state == null || state.Completed) continue;
                var next = state.Activities.FirstOrDefault(a => a.Id == state.NextActivityId);
                if (next == null) continue;
                var info = await _db.Chapters.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.Name, Subject = c.Subject.Name }).FirstAsync();
                return Ok(new { course = new { chapterId = id, chapterName = info.Name, subjectName = info.Subject, percent = state.Percent, next = new { kind = next.Kind, refId = next.RefId, title = next.Title } } });
            }
            return Ok(new { course = (object?)null });
        }
    }
}
