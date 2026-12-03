using ElearningAPI.Models.Institutions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>Contenus les plus consultés : épreuves (ouvertures), quiz (passages) et fiches de cours (lectures).</summary>
    [ApiController]
    [Route("api/admin/stats/popular")]
    [Authorize(Roles = "Admin")]
    public class PopularAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        public PopularAdminController(AppDbContext db) => _db = db;

        // GET /api/admin/stats/popular?days=30&top=10   (days=0 : depuis toujours)
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int days = 30, [FromQuery] int top = 10)
        {
            days = Math.Clamp(days, 0, 3650);
            top = Math.Clamp(top, 1, 50);
            var since = days == 0 ? DateTime.MinValue : DateTime.UtcNow.AddDays(-days);

            var epreuveGroups = await _db.EpreuveViews.AsNoTracking().Where(v => v.ViewedAt >= since)
                .GroupBy(v => v.EpreuveId)
                .Select(g => new { Id = g.Key, Views = g.Count(), Users = g.Select(x => x.UserId).Distinct().Count() })
                .OrderByDescending(x => x.Views).Take(top).ToListAsync();
            var eIds = epreuveGroups.Select(x => x.Id).ToList();
            var epreuves = await _db.Epreuves.AsNoTracking().Where(e => eIds.Contains(e.Id))
                .Select(e => new { e.Id, e.Title, e.IsCorrected, Subject = e.Subject.Name, Level = e.Level.Name }).ToDictionaryAsync(e => e.Id);

            var quizGroups = await _db.Scores.AsNoTracking().Where(s => s.TakenAt >= since)
                .GroupBy(s => s.QuizId)
                .Select(g => new { Id = g.Key, Plays = g.Count(), Users = g.Select(x => x.StudentId).Distinct().Count(), Avg = g.Average(x => x.Value) })
                .OrderByDescending(x => x.Plays).Take(top).ToListAsync();
            var qIds = quizGroups.Select(x => x.Id).ToList();
            var quizzes = await _db.Quizzes.AsNoTracking().Where(q => qIds.Contains(q.Id))
                .Select(q => new { q.Id, q.Title, Subject = q.Subject.Name, Level = q.Level.Name }).ToDictionaryAsync(q => q.Id);

            var lessonGroups = await _db.ContentViews.AsNoTracking().Where(v => v.Type == ContentView.TypeLesson && v.ViewedAt >= since)
                .GroupBy(v => v.ItemId)
                .Select(g => new { Id = g.Key, Views = g.Count(), Users = g.Where(x => x.UserId != null).Select(x => x.UserId).Distinct().Count() })
                .OrderByDescending(x => x.Views).Take(top).ToListAsync();
            var lIds = lessonGroups.Select(x => x.Id).ToList();
            var lessons = await _db.Lessons.AsNoTracking().Where(l => lIds.Contains(l.Id))
                .Select(l => new { l.Id, l.Title, Chapter = l.Chapter.Name, Subject = l.Chapter.Subject.Name, Level = l.Chapter.Level.Name }).ToDictionaryAsync(l => l.Id);

            return Ok(new
            {
                days,
                totals = new
                {
                    epreuveViews = await _db.EpreuveViews.CountAsync(v => v.ViewedAt >= since),
                    quizPlays = await _db.Scores.CountAsync(s => s.TakenAt >= since),
                    lessonViews = await _db.ContentViews.CountAsync(v => v.Type == ContentView.TypeLesson && v.ViewedAt >= since),
                },
                epreuves = epreuveGroups.Where(g => epreuves.ContainsKey(g.Id)).Select(g => new
                {
                    id = g.Id, title = epreuves[g.Id].Title, subject = epreuves[g.Id].Subject, level = epreuves[g.Id].Level,
                    kind = epreuves[g.Id].IsCorrected ? "Corrigé" : "Sujet", count = g.Views, students = g.Users,
                }),
                quizzes = quizGroups.Where(g => quizzes.ContainsKey(g.Id)).Select(g => new
                {
                    id = g.Id, title = quizzes[g.Id].Title, subject = quizzes[g.Id].Subject, level = quizzes[g.Id].Level,
                    count = g.Plays, students = g.Users, averageScore = Math.Round(g.Avg, 1),
                }),
                lessons = lessonGroups.Where(g => lessons.ContainsKey(g.Id)).Select(g => new
                {
                    id = g.Id, title = lessons[g.Id].Title, subject = lessons[g.Id].Subject, level = lessons[g.Id].Level,
                    chapter = lessons[g.Id].Chapter, count = g.Views, students = g.Users,
                }),
            });
        }
    }
}
