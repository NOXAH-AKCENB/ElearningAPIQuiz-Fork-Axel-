using ElearningAPI.Models.Billing;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Filet de sécurité des paiements : si le webhook Fapshi n'arrive pas (serveur injoignable, certificat
    /// non reconnu…) et que l'élève ferme l'appli avant la page de retour, les paiements « en attente »
    /// récents sont revérifiés auprès de Fapshi à intervalle régulier. L'abonnement est alors activé
    /// sans intervention. Réglages : Payments:ReconcileEnabled (true), Payments:ReconcileSeconds (120),
    /// Payments:ReconcileDays (3, ancienneté maximale d'un paiement revérifié), Payments:ReconcileGraceSeconds (30).
    /// </summary>
    public class PaymentReconcileService : BackgroundService
    {
        private readonly IServiceProvider _sp;
        private readonly IConfiguration _config;
        private readonly ILogger<PaymentReconcileService> _log;

        public PaymentReconcileService(IServiceProvider sp, IConfiguration config, ILogger<PaymentReconcileService> log)
        { _sp = sp; _config = config; _log = log; }

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            if (!_config.GetValue("Payments:ReconcileEnabled", true)) return;
            var every = TimeSpan.FromSeconds(Math.Max(5, _config.GetValue("Payments:ReconcileSeconds", 120)));
            try { await Task.Delay(every, ct); } catch (OperationCanceledException) { return; }
            while (!ct.IsCancellationRequested)
            {
                try { await RunOnceAsync(ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Erreur de la revérification des paiements"); }
                try { await Task.Delay(every, ct); } catch (OperationCanceledException) { break; }
            }
        }

        /// <summary>Revérifie les paiements en attente ; renvoie le nombre de paiements traités.</summary>
        public async Task<int> RunOnceAsync(CancellationToken ct = default)
        {
            using var scope = _sp.CreateScope();
            var fapshi = scope.ServiceProvider.GetRequiredService<FapshiClient>();
            if (!fapshi.IsConfigured) return 0;

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subs = scope.ServiceProvider.GetRequiredService<SubscriptionService>();
            var since = DateTime.UtcNow.AddDays(-Math.Max(1, _config.GetValue("Payments:ReconcileDays", 3)));
            // On laisse 30 s à l'élève pour terminer le paiement avant la première vérification.
            var settled = DateTime.UtcNow.AddSeconds(-Math.Max(0, _config.GetValue("Payments:ReconcileGraceSeconds", 30)));

            var pending = await db.Payments.AsNoTracking()
                .Where(p => p.Status == Payment.StatusPending && p.TransId != null && p.CreatedAt >= since && p.CreatedAt <= settled)
                .OrderBy(p => p.CreatedAt).Take(50).ToListAsync(ct);

            var changed = 0;
            foreach (var p in pending)
            {
                var after = await subs.RefreshAsync(p);
                if (after.Status != Payment.StatusPending) changed++;
            }
            if (changed > 0) _log.LogInformation("Revérification des paiements : {Count} paiement(s) mis à jour", changed);
            return changed;
        }
    }
}
