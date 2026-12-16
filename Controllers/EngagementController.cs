using ElearningAPI.Helpers;
using ElearningAPI.Models.Engagement;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>Motivation : badges, classement par filière, compte à rebours, préférences et rappels (Web Push).</summary>
    [ApiController]
    public class EngagementController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly BadgeService _badges;
        private readonly AccessService _access;
        private readonly PushService _push;

        public EngagementController(AppDbContext db, BadgeService badges, AccessService access, PushService push)
        {
            _db = db; _badges = badges; _access = access; _push = push;
        }

        // ---------------------------------------------------------------- Badges
        // GET /api/badges : catalogue complet, avec la date de déblocage des badges obtenus.
        [HttpGet("api/badges")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Badges()
        {
            var studentId = User.GetUserId()!.Value;
            await _badges.EvaluateAsync(studentId);
            var owned = await _db.StudentBadges.AsNoTracking().Where(b => b.StudentId == studentId).ToDictionaryAsync(b => b.Code, b => b.UnlockedAt);
            var items = BadgeService.Catalog.Select(b => new
            {
                b.Code, b.Title, b.Description, b.Icon,
                unlocked = owned.ContainsKey(b.Code),
                unlockedAt = owned.TryGetValue(b.Code, out var at) ? (DateTime?)at : null,
            }).ToList();
            return Ok(new { unlockedCount = owned.Count, total = items.Count, items });
        }

        // ---------------------------------------------------------------- Classement
        // GET /api/leaderboard?period=week|all&scope=level|serie
        // Points = somme, sur les quiz, du meilleur score de l'élève / 10 (10 points au plus par quiz).
        [HttpGet("api/leaderboard")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Leaderboard([FromQuery] string period = "week", [FromQuery] string scope = "level")
        {
            var me = await _db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == User.GetUserId()!.Value);
            if (me?.LevelId == null) return Ok(new { levelName = (string?)null, entries = Array.Empty<object>(), me = (object?)null });
            var weekly = !string.Equals(period, "all", StringComparison.OrdinalIgnoreCase);
            var bySerie = string.Equals(scope, "serie", StringComparison.OrdinalIgnoreCase) && me.SerieId != null;

            var students = _db.Students.AsNoTracking().Where(s => s.LevelId == me.LevelId && s.IsActive);
            if (bySerie) students = students.Where(s => s.SerieId == me.SerieId);

            var scores = _db.Scores.AsNoTracking().Where(s => students.Any(st => st.Id == s.StudentId) && s.Quiz.OwnerTeacherId == null);
            if (weekly) { var since = DateTime.UtcNow.AddDays(-7); scores = scores.Where(s => s.TakenAt >= since); }

            var best = await scores.GroupBy(s => new { s.StudentId, s.QuizId })
                .Select(g => new { g.Key.StudentId, Best = g.Max(x => x.Value) }).ToListAsync();
            var points = best.GroupBy(b => b.StudentId).ToDictionary(g => g.Key, g => Math.Round(g.Sum(x => x.Best) / 10.0, 1));

            var profiles = await students.Where(s => points.Keys.Contains(s.Id) || s.Id == me.Id)
                .Select(s => new { s.Id, s.Name, s.FirstName, s.AvatarUrl, s.ShowInLeaderboard, s.City }).ToListAsync();

            static string Display(string name, string? first)
            {
                var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var given = !string.IsNullOrWhiteSpace(first) ? first!.Trim() : parts.FirstOrDefault() ?? "Élève";
                var last = parts.Length > 1 ? parts[^1] : "";
                return last.Length > 0 && !last.Equals(given, StringComparison.OrdinalIgnoreCase) ? $"{given} {char.ToUpper(last[0])}." : given;
            }

            // Les élèves qui ont choisi de ne pas apparaître sont exclus (mais voient leur propre rang).
            var ranked = profiles.Where(p => points.ContainsKey(p.Id) && (p.ShowInLeaderboard || p.Id == me.Id))
                .Select(p => new { p.Id, Points = points[p.Id], Name = Display(p.Name, p.FirstName), p.AvatarUrl, p.City })
                .OrderByDescending(p => p.Points).ThenBy(p => p.Name).ToList();
            var entries = ranked.Select((p, i) => new { rank = i + 1, name = p.Name, avatar = p.AvatarUrl, p.City, points = p.Points, isMe = p.Id == me.Id }).ToList();
            var mine = entries.FirstOrDefault(e => e.isMe);

            var levelName = await _db.Levels.Where(l => l.Id == me.LevelId).Select(l => l.Name).FirstAsync();
            var serieName = bySerie ? await _db.Series.Where(s => s.Id == me.SerieId).Select(s => s.Name).FirstOrDefaultAsync() : null;
            return Ok(new
            {
                levelName, serieName, period = weekly ? "week" : "all", scope = bySerie ? "serie" : "level",
                participants = entries.Count,
                entries = entries.Take(20),
                me = mine,
                showInLeaderboard = me.ShowInLeaderboard,
            });
        }

        // ---------------------------------------------------------------- Compte à rebours
        // GET /api/exam-events : prochaines échéances de la classe de l'élève (toutes, pour un invité).
        [HttpGet("api/exam-events")]
        public async Task<IActionResult> ExamEvents()
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var today = DateTime.UtcNow.Date;
            var query = _db.ExamEvents.AsNoTracking().Where(e => e.Date >= today);
            if (viewer.FiliereId != null) query = query.Where(e => e.LevelId == null || e.LevelId == viewer.FiliereId);
            var items = await query.OrderBy(e => e.Date).Take(10)
                .Select(e => new { e.Id, e.Name, e.Date, e.LevelId, levelName = e.Level != null ? e.Level.Name : null })
                .ToListAsync();
            return Ok(items.Select(e => new { e.Id, e.Name, date = e.Date.ToString("yyyy-MM-dd"), e.LevelId, e.levelName, daysLeft = (int)(e.Date.Date - today).TotalDays }));
        }

        // ---------------------------------------------------------------- Préférences et rappels
        public class PreferencesDto
        {
            public bool? RemindersEnabled { get; set; }
            public bool? ShowInLeaderboard { get; set; }
            /// <summary>« fr » ou « en ».</summary>
            public string? Language { get; set; }
        }

        [HttpGet("api/preferences")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Preferences()
        {
            var id = User.GetUserId()!.Value;
            var s = await _db.Students.AsNoTracking().FirstAsync(x => x.Id == id);
            return Ok(new
            {
                s.RemindersEnabled, s.ShowInLeaderboard, s.Language,
                pushDevices = await _db.PushSubscriptions.CountAsync(p => p.UserId == id),
                hasEmail = !string.IsNullOrWhiteSpace(s.Email),
            });
        }

        [HttpPut("api/preferences")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> SetPreferences(PreferencesDto dto)
        {
            var s = await _db.Students.FirstAsync(x => x.Id == User.GetUserId()!.Value);
            if (dto.RemindersEnabled.HasValue) s.RemindersEnabled = dto.RemindersEnabled.Value;
            if (dto.ShowInLeaderboard.HasValue) s.ShowInLeaderboard = dto.ShowInLeaderboard.Value;
            if (dto.Language is "fr" or "en") s.Language = dto.Language;
            await _db.SaveChangesAsync();
            return Ok(new { s.RemindersEnabled, s.ShowInLeaderboard, s.Language });
        }

        public class SubscribeDto
        {
            public string Endpoint { get; set; } = "";
            public string P256dh { get; set; } = "";
            public string Auth { get; set; } = "";
        }

        // GET /api/push/key : clé publique VAPID (générée au premier démarrage).
        [HttpGet("api/push/key")]
        public async Task<IActionResult> PushKey() => Ok(new { publicKey = (await _push.GetKeysAsync()).PublicKey });

        [HttpPost("api/push/subscribe")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Subscribe(SubscribeDto dto)
        {
            if (!Uri.TryCreate(dto.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || dto.Endpoint.Length > 500
                || string.IsNullOrWhiteSpace(dto.P256dh) || string.IsNullOrWhiteSpace(dto.Auth))
                return BadRequest("Abonnement de notification invalide.");
            var userId = User.GetUserId()!.Value;
            var existing = await _db.PushSubscriptions.FirstOrDefaultAsync(p => p.Endpoint == dto.Endpoint);
            if (existing == null) _db.PushSubscriptions.Add(new PushSubscription { UserId = userId, Endpoint = dto.Endpoint, P256dh = dto.P256dh, Auth = dto.Auth });
            else { existing.UserId = userId; existing.P256dh = dto.P256dh; existing.Auth = dto.Auth; }
            await _db.SaveChangesAsync();
            return NoContent();
        }

        public class FcmTokenDto { public string Token { get; set; } = ""; }

        // Application Android : jeton Firebase de l'appareil (stocké avec le préfixe « fcm: »).
        [HttpPost("api/push/fcm-register")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> FcmRegister(FcmTokenDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto?.Token) || dto.Token.Length > 400) return BadRequest("Jeton de notification invalide.");
            var userId = User.GetUserId()!.Value;
            var endpoint = "fcm:" + dto.Token.Trim();
            var existing = await _db.PushSubscriptions.FirstOrDefaultAsync(p => p.Endpoint == endpoint);
            if (existing == null) _db.PushSubscriptions.Add(new PushSubscription { UserId = userId, Endpoint = endpoint, P256dh = "", Auth = "" });
            else existing.UserId = userId;
            await _db.SaveChangesAsync();
            return NoContent();
        }

        [HttpPost("api/push/fcm-unregister")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> FcmUnregister(FcmTokenDto dto)
        {
            var userId = User.GetUserId()!.Value;
            var endpoint = "fcm:" + (dto?.Token ?? "").Trim();
            await _db.PushSubscriptions.Where(p => p.UserId == userId && p.Endpoint == endpoint).ExecuteDeleteAsync();
            return NoContent();
        }

        [HttpPost("api/push/unsubscribe")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Unsubscribe(SubscribeDto dto)
        {
            var userId = User.GetUserId()!.Value;
            await _db.PushSubscriptions.Where(p => p.UserId == userId && p.Endpoint == dto.Endpoint).ExecuteDeleteAsync();
            return NoContent();
        }
    }
}
