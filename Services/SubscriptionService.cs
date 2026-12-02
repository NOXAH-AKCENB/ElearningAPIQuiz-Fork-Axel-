using ElearningAPI.Models.Billing;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Activation des abonnements après paiement et récompenses de parrainage.
    /// Configuration "Referral" :
    ///   SignupBonusCorrections / SignupBonusQuizzes : crédits offerts au parrain à l'inscription d'un filleul ;
    ///   SubscriptionRewardDays : jours d'abonnement offerts au parrain au premier abonnement d'un filleul ;
    ///   FilleulDiscountPercent : réduction sur le premier abonnement d'un élève parrainé.
    /// </summary>
    public class SubscriptionService
    {
        private readonly AppDbContext _db;
        private readonly IConfiguration _config;
        private readonly FapshiClient _fapshi;
        private readonly ILogger<SubscriptionService> _logger;

        public SubscriptionService(AppDbContext db, IConfiguration config, FapshiClient fapshi, ILogger<SubscriptionService> logger)
        {
            _db = db;
            _config = config;
            _fapshi = fapshi;
            _logger = logger;
        }

        public int SignupBonusCorrections => _config.GetValue("Referral:SignupBonusCorrections", 1);
        public int SignupBonusQuizzes => _config.GetValue("Referral:SignupBonusQuizzes", 1);
        public int SubscriptionRewardDays => _config.GetValue("Referral:SubscriptionRewardDays", 7);
        public int FilleulDiscountPercent => Math.Clamp(_config.GetValue("Referral:FilleulDiscountPercent", 10), 0, 90);

        /// <summary>Réduction parrainage : premier abonnement payé d'un élève parrainé.</summary>
        public async Task<int> DiscountForAsync(Student student, int price)
        {
            if (student.ReferredById == null || FilleulDiscountPercent == 0) return 0;
            var alreadyPaid = await _db.Payments.AnyAsync(p => p.UserId == student.Id && p.Status == Payment.StatusPaid);
            if (alreadyPaid) return 0;
            // Fapshi : montant minimum 100 FCFA
            return Math.Min(price * FilleulDiscountPercent / 100, Math.Max(0, price - 100));
        }

        /// <summary>Ajoute une période d'abonnement à la suite de celle en cours pour cette filière.</summary>
        public async Task<Subscription> AddPeriodAsync(Guid userId, Guid levelId, int days, string source, Guid? paymentId)
        {
            var now = DateTime.UtcNow;
            var currentEnd = await _db.Subscriptions
                .Where(s => s.UserId == userId && s.LevelId == levelId && s.EndsAt > now)
                .Select(s => (DateTime?)s.EndsAt)
                .MaxAsync();

            var start = currentEnd ?? now;
            var sub = new Subscription
            {
                UserId = userId,
                LevelId = levelId,
                StartsAt = start,
                EndsAt = start.AddDays(days),
                Source = source,
                PaymentId = paymentId
            };
            _db.Subscriptions.Add(sub);
            await _db.SaveChangesAsync();
            return sub;
        }

        /// <summary>
        /// Interroge Fapshi (jamais le corps du webhook seul) et active l'abonnement si le
        /// paiement est confirmé. Idempotent : sans effet si déjà traité.
        /// </summary>
        public async Task<Payment> RefreshAsync(Payment payment)
        {
            if (payment.Status != Payment.StatusPending || string.IsNullOrEmpty(payment.TransId) || !_fapshi.IsConfigured)
                return payment;

            var tx = await _fapshi.GetPaymentStatusAsync(payment.TransId);
            if (tx == null) return payment;

            var status = (tx.Status ?? "").ToUpperInvariant();
            if (status == "SUCCESSFUL")
            {
                // Contrôles : même transaction, même référence, montant suffisant
                if (!string.Equals(tx.ExternalId, payment.Id.ToString("N"), StringComparison.OrdinalIgnoreCase)
                    || tx.Amount < payment.Amount)
                {
                    _logger.LogError("Paiement {Id} : transaction Fapshi {TransId} incohérente (externalId {Ext}, montant {Amount})",
                        payment.Id, payment.TransId, tx.ExternalId, tx.Amount);
                    return payment;
                }
                await ActivateAsync(payment, tx.Medium, tx.FinancialTransId);
            }
            else if (status == "FAILED" || status == "EXPIRED")
            {
                await _db.Payments
                    .Where(p => p.Id == payment.Id && p.Status == Payment.StatusPending)
                    .ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, status == "FAILED" ? Payment.StatusFailed : Payment.StatusExpired));
            }

            return await _db.Payments.AsNoTracking().Include(p => p.Level).FirstAsync(p => p.Id == payment.Id);
        }

        private async Task ActivateAsync(Payment payment, string? medium, string? financialTransId)
        {
            // Passage atomique PENDING -> PAID : le webhook et la page de retour peuvent arriver en même temps.
            var updated = await _db.Payments
                .Where(p => p.Id == payment.Id && p.Status == Payment.StatusPending)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(p => p.Status, Payment.StatusPaid)
                    .SetProperty(p => p.PaidAt, DateTime.UtcNow)
                    .SetProperty(p => p.Medium, medium)
                    .SetProperty(p => p.FinancialTransId, financialTransId));
            if (updated != 1) return;

            await AddPeriodAsync(payment.UserId, payment.LevelId, payment.DurationDays, Subscription.SourcePayment, payment.Id);
            _logger.LogInformation("Abonnement activé : paiement {Id}, élève {UserId}", payment.Id, payment.UserId);

            await RewardReferrerOnSubscriptionAsync(payment.UserId);
        }

        // ------------------------- PARRAINAGE -------------------------

        public static string NewReferralCode()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            Span<char> chars = stackalloc char[7];
            for (var i = 0; i < chars.Length; i++)
                chars[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];
            return "TZ" + new string(chars);
        }

        public async Task<string> EnsureReferralCodeAsync(Student student)
        {
            if (!string.IsNullOrEmpty(student.ReferralCode)) return student.ReferralCode;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var code = NewReferralCode();
                if (await _db.Students.AnyAsync(s => s.ReferralCode == code)) continue;
                student.ReferralCode = code;
                await _db.SaveChangesAsync();
                return code;
            }
            throw new InvalidOperationException("Impossible de générer un code de parrainage.");
        }

        /// <summary>Inscription d'un filleul : crédits offerts au parrain.</summary>
        public async Task RewardReferrerOnSignupAsync(Student filleul)
        {
            if (filleul.ReferredById == null) return;
            var referrer = await _db.Students.FirstOrDefaultAsync(s => s.Id == filleul.ReferredById);
            if (referrer == null) return;
            if (await _db.ReferralRewards.AnyAsync(r => r.FilleulId == filleul.Id && r.Type == ReferralReward.TypeSignup)) return;

            referrer.BonusCorrections += SignupBonusCorrections;
            referrer.BonusQuizzes += SignupBonusQuizzes;
            _db.ReferralRewards.Add(new ReferralReward
            {
                ReferrerId = referrer.Id,
                FilleulId = filleul.Id,
                Type = ReferralReward.TypeSignup,
                Description = $"Inscription de {filleul.Name} : +{SignupBonusCorrections} corrigé(s) et +{SignupBonusQuizzes} quiz offerts"
            });
            await _db.SaveChangesAsync();
        }

        /// <summary>Premier abonnement d'un filleul : jours d'abonnement offerts au parrain (sur sa filière).</summary>
        private async Task RewardReferrerOnSubscriptionAsync(Guid filleulId)
        {
            var filleul = await _db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == filleulId);
            if (filleul?.ReferredById == null || SubscriptionRewardDays <= 0) return;

            var referrer = await _db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == filleul.ReferredById);
            if (referrer == null) return;

            _db.ReferralRewards.Add(new ReferralReward
            {
                ReferrerId = referrer.Id,
                FilleulId = filleulId,
                Type = ReferralReward.TypeSubscription,
                Description = referrer.LevelId.HasValue
                    ? $"Abonnement de {filleul.Name} : +{SubscriptionRewardDays} jours d'abonnement offerts"
                    : $"Abonnement de {filleul.Name} : +{SubscriptionRewardDays} jours offerts (choisis ta filière pour en profiter)"
            });
            try
            {
                await _db.SaveChangesAsync(); // index unique (FilleulId, Type) : une seule fois
            }
            catch (DbUpdateException)
            {
                _db.ChangeTracker.Clear();
                return;
            }

            if (referrer.LevelId.HasValue)
                await AddPeriodAsync(referrer.Id, referrer.LevelId.Value, SubscriptionRewardDays, Subscription.SourceReferral, null);
        }
    }
}
