using ElearningAPI.Models.Engagement;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Rappels de révision : un élève inactif depuis N jours (3 par défaut) reçoit une notification push
    /// (ou un e-mail à défaut d'appareil abonné), au plus une fois tous les N jours, jamais la nuit.
    /// Réglages : Reminders:Enabled, Reminders:InactiveDays, Reminders:IntervalMinutes, Reminders:QuietStartHour/QuietEndHour (heure UTC).
    /// </summary>
    public class ReminderService : BackgroundService
    {
        private readonly IServiceProvider _sp;
        private readonly IConfiguration _config;
        private readonly ILogger<ReminderService> _log;

        public ReminderService(IServiceProvider sp, IConfiguration config, ILogger<ReminderService> log)
        { _sp = sp; _config = config; _log = log; }

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            if (!_config.GetValue("Reminders:Enabled", true)) return;
            var every = TimeSpan.FromMinutes(Math.Max(5, _config.GetValue("Reminders:IntervalMinutes", 60)));
            try { await Task.Delay(TimeSpan.FromMinutes(2), ct); } catch (OperationCanceledException) { return; }
            while (!ct.IsCancellationRequested)
            {
                try { await RunOnceAsync(DateTime.UtcNow, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Erreur du service de rappels"); }
                try { await Task.Delay(every, ct); } catch (OperationCanceledException) { break; }
            }
        }

        public async Task<int> RunOnceAsync(DateTime now, CancellationToken ct = default)
        {
            var qs = _config.GetValue("Reminders:QuietStartHour", 20);
            var qe = _config.GetValue("Reminders:QuietEndHour", 6);
            var h = now.Hour;
            if (qs > qe ? (h >= qs || h < qe) : (h >= qs && h < qe)) return 0;

            var days = Math.Max(1, _config.GetValue("Reminders:InactiveDays", 3));
            var limit = now.AddDays(-days);

            using var scope = _sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var push = scope.ServiceProvider.GetRequiredService<PushService>();
            var email = scope.ServiceProvider.GetRequiredService<IEmailService>();

            var count = await RemindAssignmentsAsync(db, push, now, ct);

            var candidates = await db.Students
                .Where(s => s.IsActive && s.RemindersEnabled && (s.LastReminderAt == null || s.LastReminderAt < limit))
                .Where(s => !db.Scores.Any(x => x.StudentId == s.Id && x.TakenAt >= limit)
                         && !db.QuestionAttempts.Any(a => a.StudentId == s.Id && a.AnsweredAt >= limit)
                         && !db.EpreuveViews.Any(v => v.UserId == s.Id && v.ViewedAt >= limit))
                .Where(s => s.CreatedAt < limit)
                .Take(200).ToListAsync(ct);

            foreach (var s in candidates)
            {
                var first = string.IsNullOrWhiteSpace(s.FirstName) ? s.Name.Split(' ')[0] : s.FirstName;
                var en = s.Language == "en";
                var title = en ? "Topzenou: time to study?" : "Topzenou : on révise ?";
                var body = en ? $"{first}, you haven't studied for {days} days. How about a quick 5-minute quiz?" : $"{first}, tu n'as pas révisé depuis {days} jours. Un petit quiz de 5 minutes ?";
                var delivered = await push.SendAsync(s.Id, title, body, "/app");
                if (delivered == 0 && !string.IsNullOrWhiteSpace(s.Email))
                {
                    try { await email.SendAsync(s.Email, title, body); delivered = 1; }
                    catch (Exception ex) { _log.LogWarning(ex, "Rappel e-mail non envoyé"); }
                }
                if (delivered > 0) { s.LastReminderAt = now; count++; }
            }
            await db.SaveChangesAsync(ct);
            return count;
        }

        /// <summary>Devoirs à rendre dans les 24 h : un rappel (une seule fois) aux élèves qui n'ont pas encore rendu.</summary>
        private async Task<int> RemindAssignmentsAsync(AppDbContext db, PushService push, DateTime now, CancellationToken ct)
        {
            var soon = now.AddHours(24);
            var due = await db.Assignments
                .Where(a => a.ReminderSentAt == null && a.DueAt != null && a.DueAt > now && a.DueAt <= soon)
                .Include(a => a.Quiz).Include(a => a.Class)
                .Take(100).ToListAsync(ct);
            var sent = 0;
            foreach (var a in due)
            {
                var members = await db.ClassMembers.Where(m => m.ClassId == a.ClassId)
                    .Where(m => !db.Scores.Any(x => x.StudentId == m.StudentId && x.QuizId == a.QuizId && x.TakenAt >= a.CreatedAt))
                    .Select(m => new { m.StudentId, m.Student.Language }).ToListAsync(ct);
                foreach (var m in members)
                {
                    try
                    {
                        var en = m.Language == "en";
                        var title = en ? "Assignment due soon" : "Devoir à rendre bientôt";
                        var body = en ? $"{a.Class.Name}: {a.Quiz.Title} is due within 24 hours." : $"{a.Class.Name} : « {a.Quiz.Title} » est à rendre dans moins de 24 h.";
                        if (await push.SendAsync(m.StudentId, title, body, "/app/devoirs") > 0) sent++;
                    }
                    catch (Exception ex) { _log.LogWarning(ex, "Rappel de devoir non envoyé"); }
                }
                a.ReminderSentAt = now;
            }
            await db.SaveChangesAsync(ct);
            return sent;
        }
    }
}
