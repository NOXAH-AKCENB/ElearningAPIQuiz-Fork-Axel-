using ElearningAPI.Helpers;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>Offre établissement côté élève : rejoindre avec un code, consulter, quitter.</summary>
    [ApiController]
    [Route("api/institution")]
    [Authorize(Roles = "Student")]
    public class InstitutionsController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly InstitutionService _svc;
        public InstitutionsController(AppDbContext db, InstitutionService svc) { _db = db; _svc = svc; }

        public class JoinDto { public string Code { get; set; } = ""; }

        private async Task<object?> MineAsync(Guid studentId)
        {
            var s = await _db.Students.AsNoTracking().FirstAsync(x => x.Id == studentId);
            if (s.InstitutionId == null) return null;
            var i = await _db.Institutions.AsNoTracking().Include(x => x.Levels).ThenInclude(l => l.Level)
                .FirstOrDefaultAsync(x => x.Id == s.InstitutionId);
            if (i == null) return null;
            return new
            {
                i.Id, i.Name, endsAt = i.EndsAt, active = InstitutionService.IsOpen(i, DateTime.UtcNow),
                levels = i.Levels.Select(l => l.Level.Name).OrderBy(n => n).ToList(),
            };
        }

        [HttpGet("me")]
        public async Task<IActionResult> Me() => Ok(new { institution = await MineAsync(User.GetUserId()!.Value) });

        [HttpPost("join")]
        public async Task<IActionResult> Join(JoinDto dto)
        {
            var studentId = User.GetUserId()!.Value;
            var code = (dto.Code ?? "").Trim().ToUpperInvariant().Replace(" ", "").Replace("-", "");
            if (code.Length == 0) return BadRequest("Saisis le code de ton établissement.");
            var student = await _db.Students.FirstAsync(s => s.Id == studentId);
            if (student.InstitutionId != null) return BadRequest("Tu es déjà rattaché à un établissement. Quitte-le d'abord.");

            var inst = await _db.Institutions.Include(i => i.Levels).FirstOrDefaultAsync(i => i.JoinCode == code);
            if (inst == null) return NotFound("Code inconnu. Vérifie-le auprès de ton établissement.");
            if (!InstitutionService.IsOpen(inst, DateTime.UtcNow)) return BadRequest("Cette offre établissement n'est plus active.");
            if (await _svc.MembersCountAsync(inst.Id) >= inst.Seats) return BadRequest("Toutes les places de cet établissement sont prises.");

            student.InstitutionId = inst.Id;
            await _db.SaveChangesAsync();
            await _svc.GrantAsync(studentId, inst);
            return Ok(new { institution = await MineAsync(studentId) });
        }

        [HttpPost("leave")]
        public async Task<IActionResult> Leave()
        {
            var studentId = User.GetUserId()!.Value;
            var student = await _db.Students.FirstAsync(s => s.Id == studentId);
            if (student.InstitutionId == null) return NoContent();
            await _svc.RevokeAsync(student.InstitutionId.Value, studentId);
            student.InstitutionId = null;
            await _db.SaveChangesAsync();
            return NoContent();
        }
    }
}
