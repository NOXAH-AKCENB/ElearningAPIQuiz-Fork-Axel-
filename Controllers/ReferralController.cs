using ElearningAPI.Helpers;
using ElearningAPI.Models.Billing;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>PHASE 2 : espace parrainage de l'élève.</summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "Student")]
    public class ReferralController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly SubscriptionService _subs;
        private readonly IConfiguration _config;

        public ReferralController(AppDbContext db, SubscriptionService subs, IConfiguration config)
        {
            _config = config;
            _db = db;
            _subs = subs;
        }

        // GET /api/Referral/me
        [HttpGet("me")]
        public async Task<IActionResult> Me()
        {
            var userId = User.GetUserId();
            var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == userId);
            if (student == null) return NotFound("Student profile not found");

            var code = await _subs.EnsureReferralCodeAsync(student);

            var filleuls = await _db.Students
                .Where(s => s.ReferredById == student.Id)
                .Select(s => new
                {
                    s.Name,
                    s.CreatedAt,
                    subscribed = _db.Payments.Any(p => p.UserId == s.Id && p.Status == Payment.StatusPaid)
                })
                .OrderByDescending(s => s.CreatedAt)
                .ToListAsync();

            var rewards = await _db.ReferralRewards
                .Where(r => r.ReferrerId == student.Id)
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => new { r.Type, r.Description, r.CreatedAt })
                .ToListAsync();

            return Ok(new
            {
                code,
                // Adresse publique du site (App:PublicUrl) : sert à bâtir le lien partagé, sans dépendre de l'adresse technique utilisée.
                publicUrl = string.IsNullOrWhiteSpace(_config["App:PublicUrl"]) ? null : _config["App:PublicUrl"]!.TrimEnd('/'),
                invitedCount = filleuls.Count,
                subscribedCount = filleuls.Count(f => f.subscribed),
                filleuls = filleuls.Select(f => new { name = FirstName(f.Name), f.CreatedAt, f.subscribed }),
                rewards,
                rules = new
                {
                    signupBonusCorrections = _subs.SignupBonusCorrections,
                    signupBonusQuizzes = _subs.SignupBonusQuizzes,
                    subscriptionRewardDays = _subs.SubscriptionRewardDays,
                    filleulDiscountPercent = _subs.FilleulDiscountPercent
                }
            });
        }

        // Le parrain voit le prénom de ses filleuls, pas leur nom complet.
        private static string FirstName(string name) =>
            (name ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Ami";
    }
}
