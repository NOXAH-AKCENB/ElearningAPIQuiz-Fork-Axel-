using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>
    /// Questions à revoir d'après le temps de réponse : agrégé sur tous les élèves, jamais nominatif.
    /// « trap » = ratée par beaucoup et très vite (piège, faute dans l'énoncé) ;
    /// « hard » = ratée par beaucoup après un long temps (ambiguë ou trop difficile).
    /// </summary>
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("api/admin/stats/questions-review")]
    public class QuestionTimingAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        public QuestionTimingAdminController(AppDbContext db) => _db = db;

        private static double Median(List<int> v)
        {
            v.Sort();
            return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2.0;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] Guid? quizId, [FromQuery] int minAttempts = 5)
        {
            minAttempts = Math.Clamp(minAttempts, 3, 1000);
            var q = _db.QuestionAttempts.AsNoTracking().Where(a => a.Seconds != null);
            if (quizId.HasValue) q = q.Where(a => a.QuizId == quizId);
            var rows = await q.Select(a => new { a.QuestionId, a.IsCorrect, Seconds = a.Seconds!.Value }).ToListAsync();

            var stats = rows.GroupBy(r => r.QuestionId)
                .Where(g => g.Count() >= minAttempts)
                .Select(g => new
                {
                    QuestionId = g.Key,
                    Attempts = g.Count(),
                    WrongRate = Math.Round(g.Count(x => !x.IsCorrect) * 100.0 / g.Count(), 1),
                    MedianSeconds = Math.Round(Median(g.Select(x => x.Seconds).ToList()), 1),
                }).ToList();
            var ids = stats.Select(s => s.QuestionId).ToList();
            var info = await _db.Questions.AsNoTracking().Where(x => ids.Contains(x.Id))
                .Select(x => new { x.Id, x.Statement, x.QuizId, QuizTitle = x.Quiz.Title, Subject = x.Quiz.Subject.Name })
                .ToDictionaryAsync(x => x.Id);

            var list = stats.Where(s => info.ContainsKey(s.QuestionId)).Select(s =>
            {
                var i = info[s.QuestionId];
                string? flag = s.WrongRate >= 60 ? (s.MedianSeconds <= 10 ? "trap" : s.MedianSeconds >= 45 ? "hard" : null) : null;
                return new
                {
                    questionId = s.QuestionId, statement = i.Statement.Length > 160 ? i.Statement[..160] + "…" : i.Statement,
                    quizId = i.QuizId, quizTitle = i.QuizTitle, subject = i.Subject,
                    s.Attempts, s.WrongRate, s.MedianSeconds, flag,
                };
            }).OrderByDescending(x => x.flag != null).ThenByDescending(x => x.WrongRate).Take(100).ToList();
            return Ok(new { minAttempts, items = list });
        }
    }
}
