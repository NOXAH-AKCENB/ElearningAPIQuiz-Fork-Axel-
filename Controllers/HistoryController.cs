using ElearningAPI.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Historique de l'utilisateur connecté : épreuves consultées et quiz passés.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class HistoryController : ControllerBase
    {
        private readonly AppDbContext _db;

        public HistoryController(AppDbContext db)
        {
            _db = db;
        }

        // GET /api/History
        [HttpGet]
        public async Task<IActionResult> GetHistory()
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized("Invalid token");

            // Dernière consultation de chaque épreuve
            var views = await _db.EpreuveViews
                .Where(v => v.UserId == userId.Value)
                .GroupBy(v => v.EpreuveId)
                .Select(g => new { EpreuveId = g.Key, LastViewedAt = g.Max(v => v.ViewedAt), Count = g.Count() })
                .ToListAsync();

            var ids = views.Select(v => v.EpreuveId).ToList();
            var epreuves = await _db.Epreuves
                .Where(e => ids.Contains(e.Id))
                .Select(e => new { e.Id, e.Title, e.Year, e.IsCorrected, SubjectName = e.Subject.Name, LevelName = e.Level.Name })
                .ToDictionaryAsync(e => e.Id);

            var epreuveHistory = views
                .Where(v => epreuves.ContainsKey(v.EpreuveId))
                .OrderByDescending(v => v.LastViewedAt)
                .Select(v =>
                {
                    var e = epreuves[v.EpreuveId];
                    return new
                    {
                        epreuveId = v.EpreuveId,
                        title = e.Title,
                        year = e.Year,
                        isCorrected = e.IsCorrected,
                        subjectName = e.SubjectName,
                        levelName = e.LevelName,
                        lastViewedAt = v.LastViewedAt,
                        viewsCount = v.Count
                    };
                })
                .ToList();

            var quizHistory = await _db.Scores
                .Where(s => s.StudentId == userId.Value)
                .OrderByDescending(s => s.TakenAt)
                .Select(s => new
                {
                    scoreId = s.Id,
                    quizId = s.QuizId,
                    title = s.Quiz.Title,
                    subjectName = s.Quiz.Subject.Name,
                    levelName = s.Quiz.Level.Name,
                    score = s.Value,
                    questionsCount = s.Quiz.Questions.Count,
                    takenAt = s.TakenAt
                })
                .ToListAsync();

            return Ok(new { epreuves = epreuveHistory, quizzes = quizHistory });
        }
    }
}
