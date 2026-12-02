using ElearningAPI.Models.Billing;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>PHASE 2 : administration des formules, paiements et abonnements.</summary>
    [ApiController]
    [Route("api/admin/billing")]
    [Authorize(Roles = "Admin")]
    public class BillingAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly SubscriptionService _subs;

        public BillingAdminController(AppDbContext db, SubscriptionService subs)
        {
            _db = db;
            _subs = subs;
        }

        public class PlanDto
        {
            public string Name { get; set; } = default!;
            public string? Description { get; set; }
            public int DurationDays { get; set; }
            public int Price { get; set; }
            public int Order { get; set; }
            public bool IsActive { get; set; } = true;
        }

        [HttpGet("plans")]
        public async Task<IActionResult> Plans() =>
            Ok(await _db.SubscriptionPlans.OrderBy(p => p.Order).ThenBy(p => p.DurationDays).ToListAsync());

        [HttpPost("plans")]
        public async Task<IActionResult> CreatePlan(PlanDto dto)
        {
            var error = Validate(dto);
            if (error != null) return BadRequest(error);
            var plan = new SubscriptionPlan();
            Apply(plan, dto);
            _db.SubscriptionPlans.Add(plan);
            await _db.SaveChangesAsync();
            return Ok(plan);
        }

        [HttpPut("plans/{id:guid}")]
        public async Task<IActionResult> UpdatePlan(Guid id, PlanDto dto)
        {
            var plan = await _db.SubscriptionPlans.FindAsync(id);
            if (plan == null) return NotFound();
            var error = Validate(dto);
            if (error != null) return BadRequest(error);
            Apply(plan, dto);
            await _db.SaveChangesAsync();
            return Ok(plan);
        }

        [HttpDelete("plans/{id:guid}")]
        public async Task<IActionResult> DeletePlan(Guid id)
        {
            var plan = await _db.SubscriptionPlans.FindAsync(id);
            if (plan == null) return NotFound();
            // Une formule déjà payée reste en base (reçus) : on la désactive seulement.
            if (await _db.Payments.AnyAsync(p => p.PlanId == id))
                plan.IsActive = false;
            else
                _db.SubscriptionPlans.Remove(plan);
            await _db.SaveChangesAsync();
            return Ok(new { message = "Formule supprimée" });
        }

        private static string? Validate(PlanDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Name)) return "Le nom est obligatoire.";
            if (dto.DurationDays < 1 || dto.DurationDays > 3660) return "Durée invalide.";
            if (dto.Price < 100) return "Le prix minimum est de 100 FCFA (limite Fapshi).";
            return null;
        }

        private static void Apply(SubscriptionPlan plan, PlanDto dto)
        {
            plan.Name = dto.Name.Trim();
            plan.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
            plan.DurationDays = dto.DurationDays;
            plan.Price = dto.Price;
            plan.Order = dto.Order;
            plan.IsActive = dto.IsActive;
        }

        // GET /api/admin/billing/payments?status=
        [HttpGet("payments")]
        public async Task<IActionResult> Payments([FromQuery] string? status)
        {
            var query = _db.Payments.AsQueryable();
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(p => p.Status == status.ToUpper());

            var list = await query
                .OrderByDescending(p => p.CreatedAt)
                .Take(500)
                .Select(p => new
                {
                    p.Id, p.UserId, p.PlanName, p.DurationDays, levelName = p.Level.Name,
                    p.BasePrice, p.Discount, p.Amount, p.Status, p.Medium, p.TransId, p.CreatedAt, p.PaidAt,
                    studentName = _db.Users.Where(u => u.Id == p.UserId).Select(u => u.Name).FirstOrDefault(),
                    studentContact = _db.Users.Where(u => u.Id == p.UserId).Select(u => u.Email ?? u.Phone).FirstOrDefault()
                })
                .ToListAsync();

            var paid = list.Where(p => p.Status == Payment.StatusPaid).ToList();
            return Ok(new { totalPaid = paid.Sum(p => p.Amount), paidCount = paid.Count, payments = list });
        }

        // POST /api/admin/billing/payments/{id}/refresh : revérifier un paiement auprès de Fapshi
        [HttpPost("payments/{id:guid}/refresh")]
        public async Task<IActionResult> RefreshPayment(Guid id)
        {
            var payment = await _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
            if (payment == null) return NotFound();
            payment = await _subs.RefreshAsync(payment);
            return Ok(new { payment.Id, payment.Status });
        }

        public class GrantDto
        {
            public Guid UserId { get; set; }
            public Guid LevelId { get; set; }
            public int Days { get; set; }
        }

        // POST /api/admin/billing/grant : offrir des jours d'abonnement (geste commercial, paiement hors ligne)
        [HttpPost("grant")]
        public async Task<IActionResult> Grant(GrantDto dto)
        {
            if (dto.Days < 1 || dto.Days > 3660) return BadRequest("Nombre de jours invalide.");
            if (!await _db.Students.AnyAsync(s => s.Id == dto.UserId)) return BadRequest("Élève introuvable.");
            if (!await _db.Levels.AnyAsync(l => l.Id == dto.LevelId)) return BadRequest("Filière introuvable.");
            var sub = await _subs.AddPeriodAsync(dto.UserId, dto.LevelId, dto.Days, Subscription.SourceAdmin, null);
            return Ok(new { sub.Id, sub.StartsAt, sub.EndsAt });
        }
    }
}
