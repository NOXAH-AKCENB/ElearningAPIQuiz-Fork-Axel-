using ElearningAPI.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Chiffres des tableaux de bord de la PWA.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class StatsController : ControllerBase
    {
        private readonly AppDbContext _db;

        public StatsController(AppDbContext db)
        {
            _db = db;
        }

        // GET /api/Stats/public : chiffres de la page d'accueil
        [HttpGet("public")]
        public async Task<IActionResult> GetPublicStats()
        {
            return Ok(new
            {
                epreuves = await _db.Epreuves.CountAsync(),
                quizzes = await _db.Quizzes.CountAsync(q => q.IsActive),
                subjects = await _db.Subjects.CountAsync(),
                levels = await _db.Levels.CountAsync(),
                students = await _db.Students.CountAsync()
            });
        }

        // GET /api/Stats/me : progression de l'élève connecté
        [Authorize]
        [HttpGet("me")]
        public async Task<IActionResult> GetMyStats()
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized("Invalid token");

            var scores = await _db.Scores
                .Where(s => s.StudentId == userId.Value)
                .Select(s => new { s.Value, s.TakenAt, s.QuizId, s.TimeUsedMinutes })
                .ToListAsync();

            var epreuvesViewed = await _db.EpreuveViews
                .Where(v => v.UserId == userId.Value)
                .Select(v => v.EpreuveId)
                .Distinct()
                .CountAsync();

            var favorites = await _db.Favorites.CountAsync(f => f.UserId == userId.Value);

            // Série : nombre de jours consécutifs (jusqu'à aujourd'hui ou hier) avec une activité
            var viewDates = await _db.EpreuveViews
                .Where(v => v.UserId == userId.Value)
                .Select(v => v.ViewedAt)
                .ToListAsync();

            var activityDays = scores.Select(s => s.TakenAt.Date)
                .Concat(viewDates.Select(d => d.Date))
                .ToHashSet();

            var streak = 0;
            var day = DateTime.UtcNow.Date;
            if (!activityDays.Contains(day)) day = day.AddDays(-1);
            while (activityDays.Contains(day))
            {
                streak++;
                day = day.AddDays(-1);
            }

            return Ok(new
            {
                quizzesTaken = scores.Count,
                distinctQuizzes = scores.Select(s => s.QuizId).Distinct().Count(),
                averageScore = scores.Count == 0 ? 0 : Math.Round(scores.Average(s => s.Value), 1),
                bestScore = scores.Count == 0 ? 0 : Math.Round(scores.Max(s => s.Value), 1),
                totalMinutes = scores.Sum(s => s.TimeUsedMinutes),
                epreuvesViewed,
                favorites,
                streakDays = streak
            });
        }

        // GET /api/Stats/admin : vue d'ensemble pour les administrateurs
        [Authorize(Roles = "Admin")]
        [HttpGet("admin")]
        public async Task<IActionResult> GetAdminStats()
        {
            var since = DateTime.UtcNow.AddDays(-7);
            var scores = _db.Scores.AsQueryable();

            return Ok(new
            {
                students = await _db.Students.CountAsync(),
                activeStudents = await _db.Students.CountAsync(s => s.IsActive),
                admins = await _db.Users.CountAsync(u => u.Role == "Admin"),
                newStudentsLast7Days = await _db.Students.CountAsync(s => s.CreatedAt >= since),
                levels = await _db.Levels.CountAsync(),
                subjects = await _db.Subjects.CountAsync(),
                quizzes = await _db.Quizzes.CountAsync(),
                activeQuizzes = await _db.Quizzes.CountAsync(q => q.IsActive),
                questions = await _db.Questions.CountAsync(),
                epreuves = await _db.Epreuves.CountAsync(),
                correctedEpreuves = await _db.Epreuves.CountAsync(e => e.IsCorrected),
                quizAttempts = await scores.CountAsync(),
                quizAttemptsLast7Days = await scores.CountAsync(s => s.TakenAt >= since),
                averageScore = await scores.AnyAsync() ? Math.Round(await scores.AverageAsync(s => s.Value), 1) : 0,
                epreuveViews = await _db.EpreuveViews.CountAsync()
            });
        }
    }
}
