using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Récapitulatif hebdomadaire envoyé par e-mail aux administrateurs d'établissement (le lundi, après SchoolDigest:Hour h UTC) :
    /// activité de la semaine, élèves à risque et inactifs, consentements manquants.
    /// Réglages : SchoolDigest:Enabled (défaut true), SchoolDigest:Hour (défaut 7). Chaque administrateur peut le couper.
    /// </summary>
    public class SchoolDigestService : BackgroundService
    {
        private readonly IServiceProvider _sp;
        private readonly IConfiguration _config;
        private readonly ILogger<SchoolDigestService> _log;

        public SchoolDigestService(IServiceProvider sp, IConfiguration config, ILogger<SchoolDigestService> log)
        { _sp = sp; _config = config; _log = log; }

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            if (!_config.GetValue("SchoolDigest:Enabled", true)) return;
            try { await Task.Delay(TimeSpan.FromMinutes(3), ct); } catch (OperationCanceledException) { return; }
            while (!ct.IsCancellationRequested)
            {
                try { await RunOnceAsync(DateTime.UtcNow, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Erreur du récapitulatif établissement"); }
                try { await Task.Delay(TimeSpan.FromMinutes(30), ct); } catch (OperationCanceledException) { break; }
            }
        }

        /// <summary>Envoie les récapitulatifs dus ; renvoie le nombre d'e-mails envoyés.</summary>
        public async Task<int> RunOnceAsync(DateTime now, CancellationToken ct = default)
        {
            if (now.DayOfWeek != DayOfWeek.Monday || now.Hour < _config.GetValue("SchoolDigest:Hour", 7)) return 0;
            using var scope = _sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var limit = now.AddDays(-6);
            var due = await db.InstitutionAdmins
                .Where(a => a.DigestEnabled && (a.LastDigestAt == null || a.LastDigestAt < limit) && a.Institution.IsActive)
                .Select(a => a.UserId).ToListAsync(ct);
            var sent = 0;
            foreach (var uid in due)
                if (await SendToAsync(uid, now, ct)) sent++;
            return sent;
        }

        public async Task<bool> SendToAsync(Guid userId, DateTime now, CancellationToken ct = default)
        {
            using var scope = _sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var email = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var admin = await db.InstitutionAdmins.Include(a => a.Institution).FirstOrDefaultAsync(a => a.UserId == userId, ct);
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (admin == null || user == null || string.IsNullOrWhiteSpace(user.Email)) return false;
            var d = await BuildAsync(db, admin.InstitutionId, now, ct);
            try { await email.SendAsync(user.Email, $"Topzenou — récapitulatif de la semaine : {admin.Institution.Name}", Render(admin.Institution.Name, d)); }
            catch (Exception ex) { _log.LogWarning(ex, "Récapitulatif non envoyé à {Id}", userId); return false; }
            admin.LastDigestAt = now;
            await db.SaveChangesAsync(ct);
            return true;
        }

        public record Digest(int Students, int ActiveWeek, int QuizzesWeek, double? AverageWeek, List<string> AtRisk, int AtRiskTotal, List<string> Inactive, int InactiveTotal, int ConsentMissing);

        public static async Task<Digest> BuildAsync(AppDbContext db, Guid institutionId, DateTime now, CancellationToken ct = default)
        {
            var members = await db.Students.AsNoTracking().Where(s => s.InstitutionId == institutionId && s.IsActive)
                .Select(s => new { s.Id, s.Name, s.LastActivityAt, s.ConsentAt }).ToListAsync(ct);
            var ids = members.Select(m => m.Id).ToList();
            var since30 = now.AddDays(-30); var since7 = now.AddDays(-7);
            var scores = await db.Scores.AsNoTracking().Where(x => ids.Contains(x.StudentId) && x.TakenAt >= since30)
                .Select(x => new { x.StudentId, x.Value, x.TakenAt }).ToListAsync(ct);
            var lastPlayed = await db.Scores.AsNoTracking().Where(x => ids.Contains(x.StudentId))
                .GroupBy(x => x.StudentId).Select(g => new { Id = g.Key, Last = g.Max(x => x.TakenAt) }).ToDictionaryAsync(x => x.Id, x => x.Last, ct);
            DateTime? Last(Guid id, DateTime? stored)
            {
                var has = lastPlayed.TryGetValue(id, out var p);
                if (!has) return stored;
                return stored == null || p > stored ? p : stored;
            }
            var week = scores.Where(x => x.TakenAt >= since7).ToList();
            var atRisk = new List<string>(); var inactive = new List<string>();
            foreach (var m in members.OrderBy(m => m.Name))
            {
                var last = Last(m.Id, m.LastActivityAt);
                if (last == null || last < now.AddDays(-14)) { inactive.Add(m.Name); continue; }
                var mine = scores.Where(x => x.StudentId == m.Id).Select(x => x.Value).ToList();
                if (mine.Count > 0 && mine.Average() < 50) atRisk.Add(m.Name);
            }
            return new Digest(members.Count, week.Select(x => x.StudentId).Distinct().Count(), week.Count,
                week.Count == 0 ? null : Math.Round(week.Average(x => x.Value), 1),
                atRisk.Take(10).ToList(), atRisk.Count, inactive.Take(10).ToList(), inactive.Count, members.Count(m => m.ConsentAt == null));
        }

        public static string Render(string school, Digest d)
        {
            string E(string s) => WebUtility.HtmlEncode(s);
            var sb = new StringBuilder();
            sb.Append($"<div style='font-family:Arial,sans-serif;color:#17332a;max-width:560px'><h2 style='color:#0b6b3a'>{E(school)} — la semaine en bref</h2>");
            sb.Append($"<p><b>{d.ActiveWeek}</b> élève(s) actif(s) sur <b>{d.Students}</b> · <b>{d.QuizzesWeek}</b> quiz joués");
            if (d.AverageWeek != null) sb.Append($" · moyenne <b>{d.AverageWeek:0.#} %</b>");
            sb.Append("</p>");
            void List(string title, List<string> names, int total)
            {
                if (total == 0) return;
                sb.Append($"<h3 style='margin-bottom:4px'>{title} ({total})</h3><ul>");
                foreach (var n in names) sb.Append($"<li>{E(n)}</li>");
                if (total > names.Count) sb.Append($"<li>… et {total - names.Count} autre(s)</li>");
                sb.Append("</ul>");
            }
            List("Élèves à risque (moyenne sous 50 %)", d.AtRisk, d.AtRiskTotal);
            List("Élèves inactifs (plus de 14 jours)", d.Inactive, d.InactiveTotal);
            if (d.ConsentMissing > 0) sb.Append($"<p>⚠️ Consentement non enregistré pour <b>{d.ConsentMissing}</b> élève(s).</p>");
            sb.Append("<p style='font-size:12px;color:#667'>Données nominatives réservées à l'établissement. Vous pouvez couper ce récapitulatif depuis l'espace établissement.</p></div>");
            return sb.ToString();
        }
    }
}
