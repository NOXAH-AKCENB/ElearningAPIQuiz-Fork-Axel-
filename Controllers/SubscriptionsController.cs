using ElearningAPI.Helpers;
using ElearningAPI.Models.Billing;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace ElearningAPI.Controllers
{
    /// <summary>PHASE 2 : formules, souscription et paiement (Fapshi).</summary>
    [ApiController]
    [Route("api/[controller]")]
    public class SubscriptionsController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IConfiguration _config;
        private readonly FapshiClient _fapshi;
        private readonly SubscriptionService _subs;
        private readonly ILogger<SubscriptionsController> _logger;

        public SubscriptionsController(AppDbContext db, IConfiguration config, FapshiClient fapshi,
            SubscriptionService subs, ILogger<SubscriptionsController> logger)
        {
            _db = db;
            _config = config;
            _fapshi = fapshi;
            _subs = subs;
            _logger = logger;
        }

        // GET /api/Subscriptions/plans  (public) ; ?levelId= pour afficher le prix remisé
        [HttpGet("plans")]
        public async Task<IActionResult> Plans()
        {
            var plans = await _db.SubscriptionPlans
                .Where(p => p.IsActive)
                .OrderBy(p => p.Order).ThenBy(p => p.DurationDays)
                .ToListAsync();

            Student? student = null;
            var userId = User.GetUserId();
            if (userId != null && User.IsInRole("Student"))
                student = await _db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == userId);

            var items = new List<object>();
            var discountPercent = 0;
            foreach (var p in plans)
            {
                var discount = student == null ? 0 : await _subs.DiscountForAsync(student, p.Price);
                if (discount > 0) discountPercent = _subs.FilleulDiscountPercent;
                items.Add(new { p.Id, p.Name, p.Description, p.DurationDays, p.Price, discount, amount = p.Price - discount });
            }

            return Ok(new { paymentsEnabled = _fapshi.IsConfigured, discountPercent, plans = items });
        }

        public class CheckoutDto
        {
            public Guid PlanId { get; set; }
            public Guid? LevelId { get; set; }
        }

        // POST /api/Subscriptions/checkout  { planId, levelId? }  -> { paymentId, link }
        [HttpPost("checkout")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Checkout(CheckoutDto dto)
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized();

            if (!_fapshi.IsConfigured)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    code = "PAYMENT_UNAVAILABLE",
                    message = "Le paiement en ligne n'est pas encore disponible. Réessaie plus tard."
                });

            var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == userId);
            if (student == null) return NotFound("Student profile not found");

            var levelId = dto.LevelId ?? student.LevelId;
            if (levelId == null)
                return BadRequest(new { code = AccessService.CodeFiliereRequired, message = "Choisis d'abord ta filière." });

            var level = await _db.Levels.FindAsync(levelId.Value);
            if (level == null) return BadRequest("Filière inconnue.");

            var plan = await _db.SubscriptionPlans.FirstOrDefaultAsync(p => p.Id == dto.PlanId && p.IsActive);
            if (plan == null) return BadRequest("Formule inconnue.");
            if (plan.Price < 100) return BadRequest("Montant minimum : 100 FCFA.");

            var discount = await _subs.DiscountForAsync(student, plan.Price);
            var payment = new Payment
            {
                UserId = student.Id,
                PlanId = plan.Id,
                PlanName = plan.Name,
                DurationDays = plan.DurationDays,
                LevelId = level.Id,
                BasePrice = plan.Price,
                Discount = discount,
                Amount = plan.Price - discount
            };
            _db.Payments.Add(payment);
            await _db.SaveChangesAsync();

            var configuredUrl = _config["App:PublicUrl"];
            var publicUrl = (string.IsNullOrWhiteSpace(configuredUrl) ? $"{Request.Scheme}://{Request.Host}" : configuredUrl).TrimEnd('/');
            try
            {
                var res = await _fapshi.InitiatePayAsync(new FapshiClient.InitiatePayRequest
                {
                    Amount = payment.Amount,
                    Email = string.IsNullOrWhiteSpace(student.Email) ? null : student.Email,
                    RedirectUrl = $"{publicUrl}/app/abonnement/retour?paiement={payment.Id:N}",
                    UserId = student.Id.ToString("N"),
                    ExternalId = payment.Id.ToString("N"),
                    Message = $"Topzenou - {plan.Name} - {level.Name}"
                });

                payment.TransId = res.TransId;
                await _db.SaveChangesAsync();
                return Ok(new { paymentId = payment.Id, link = res.Link, amount = payment.Amount });
            }
            catch (Exception ex) when (ex is FapshiClient.FapshiException or HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "Échec de l'initialisation du paiement {Id}", payment.Id);
                payment.Status = Payment.StatusFailed;
                await _db.SaveChangesAsync();
                return StatusCode(StatusCodes.Status502BadGateway, new
                {
                    code = "PAYMENT_ERROR",
                    message = ex is FapshiClient.FapshiException ? ex.Message : "Le service de paiement ne répond pas. Réessaie dans un instant."
                });
            }
        }

        // GET /api/Subscriptions/payments/{id} : état d'un paiement (vérifié auprès de Fapshi)
        [HttpGet("payments/{id:guid}")]
        [Authorize]
        public async Task<IActionResult> GetPayment(Guid id)
        {
            var userId = User.GetUserId();
            var payment = await _db.Payments.AsNoTracking().Include(p => p.Level)
                .FirstOrDefaultAsync(p => p.Id == id && (p.UserId == userId || User.IsInRole("Admin")));
            if (payment == null) return NotFound();

            payment = await _subs.RefreshAsync(payment);
            return Ok(ToDto(payment));
        }

        // GET /api/Subscriptions/me : abonnements + reçus
        [HttpGet("me")]
        [Authorize]
        public async Task<IActionResult> Me()
        {
            var userId = User.GetUserId();
            var now = DateTime.UtcNow;

            var subscriptions = await _db.Subscriptions
                .Where(s => s.UserId == userId)
                .OrderByDescending(s => s.EndsAt)
                .Select(s => new
                {
                    s.Id, s.LevelId, levelName = s.Level.Name, s.StartsAt, s.EndsAt, s.Source,
                    active = s.StartsAt <= now && s.EndsAt > now
                })
                .ToListAsync();

            var payments = await _db.Payments.AsNoTracking().Include(p => p.Level)
                .Where(p => p.UserId == userId)
                .OrderByDescending(p => p.CreatedAt)
                .Take(50)
                .ToListAsync();

            return Ok(new { subscriptions, payments = payments.Select(ToDto) });
        }

        // POST /api/Subscriptions/webhook/fapshi
        // URL à renseigner dans le tableau de bord Fapshi. Le corps n'est jamais cru sur parole :
        // on relit le statut de la transaction auprès de Fapshi avec nos identifiants.
        [HttpPost("webhook/fapshi")]
        [AllowAnonymous]
        public async Task<IActionResult> FapshiWebhook([FromBody] JsonElement body)
        {
            string? transId = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("transId", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(transId) || transId.Length > 64) return Ok();

            var payment = await _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.TransId == transId);
            if (payment != null)
                await _subs.RefreshAsync(payment);

            return Ok();
        }

        private static object ToDto(Payment p) => new
        {
            id = p.Id,
            planName = p.PlanName,
            durationDays = p.DurationDays,
            levelId = p.LevelId,
            levelName = p.Level?.Name,
            basePrice = p.BasePrice,
            discount = p.Discount,
            amount = p.Amount,
            status = p.Status,
            medium = p.Medium,
            transId = p.TransId,
            createdAt = p.CreatedAt,
            paidAt = p.PaidAt
        };
    }
}
