using System.Text.Json;
using ElearningAPI.Models.Engagement;
using Microsoft.EntityFrameworkCore;
using WebPush;
using PushSub = ElearningAPI.Models.Engagement.PushSubscription;

namespace ElearningAPI.Services
{
    /// <summary>Web Push (VAPID) : clés générées au premier usage et conservées en base.</summary>
    public class PushService
    {
        public record Keys(string PublicKey, string PrivateKey);

        private readonly AppDbContext _db;
        private readonly IConfiguration _config;
        private readonly ILogger<PushService> _log;
        private readonly FcmClient _fcm;
        private static readonly SemaphoreSlim KeyLock = new(1, 1);

        public PushService(AppDbContext db, IConfiguration config, ILogger<PushService> log, FcmClient fcm)
        { _db = db; _config = config; _log = log; _fcm = fcm; }

        public async Task<Keys> GetKeysAsync()
        {
            var pub = _config["Push:PublicKey"]; var priv = _config["Push:PrivateKey"];
            if (!string.IsNullOrWhiteSpace(pub) && !string.IsNullOrWhiteSpace(priv)) return new Keys(pub, priv);

            await KeyLock.WaitAsync();
            try
            {
                var rows = await _db.AppSettings.Where(s => s.Key == "vapid.public" || s.Key == "vapid.private").ToListAsync();
                var p = rows.FirstOrDefault(r => r.Key == "vapid.public")?.Value;
                var s = rows.FirstOrDefault(r => r.Key == "vapid.private")?.Value;
                if (p != null && s != null) return new Keys(p, s);
                var gen = VapidHelper.GenerateVapidKeys();
                _db.AppSettings.RemoveRange(rows);
                _db.AppSettings.Add(new AppSetting { Key = "vapid.public", Value = gen.PublicKey });
                _db.AppSettings.Add(new AppSetting { Key = "vapid.private", Value = gen.PrivateKey });
                await _db.SaveChangesAsync();
                return new Keys(gen.PublicKey, gen.PrivateKey);
            }
            finally { KeyLock.Release(); }
        }

        /// <summary>Envoie une notification à tous les appareils d'un utilisateur ; supprime les abonnements expirés. Renvoie le nombre de livraisons.</summary>
        public async Task<int> SendAsync(Guid userId, string title, string body, string url = "/app")
        {
            var subs = await _db.PushSubscriptions.Where(p => p.UserId == userId).ToListAsync();
            if (subs.Count == 0) return 0;
            var keys = await GetKeysAsync();
            var sent = 0;
            var subject = _config["Push:Subject"] ?? "mailto:contact@topzenou.com";
            var details = new VapidDetails(subject, keys.PublicKey, keys.PrivateKey);
            var client = new WebPushClient();
            var payload = JsonSerializer.Serialize(new { title, body, url });
            foreach (var s in subs)
            {
                if (s.Endpoint.StartsWith("fcm:"))
                {
                    var r = await _fcm.SendAsync(s.Endpoint[4..], title, body, url);
                    if (r == FcmClient.Result.Sent) sent++;
                    else if (r == FcmClient.Result.Unregistered) _db.PushSubscriptions.Remove(s);
                    continue;
                }
                try
                {
                    await client.SendNotificationAsync(new WebPush.PushSubscription(s.Endpoint, s.P256dh, s.Auth), payload, details);
                    sent++;
                }
                catch (WebPushException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Gone || ex.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    _db.PushSubscriptions.Remove(s);
                }
                catch (Exception ex) { _log.LogWarning(ex, "Échec d'envoi push"); }
            }
            await _db.SaveChangesAsync();
            return sent;
        }
    }
}
