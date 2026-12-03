using ElearningAPI.Models.Institutions;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    [ApiController]
    [Route("api/admin/institutions")]
    [Authorize(Roles = "Admin")]
    public class InstitutionsAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly InstitutionService _svc;
        public InstitutionsAdminController(AppDbContext db, InstitutionService svc) { _db = db; _svc = svc; }

        public class InstitutionDto
        {
            public string Name { get; set; } = "";
            public string? ContactName { get; set; }
            public string? ContactEmail { get; set; }
            public int Seats { get; set; }
            public DateTime EndsAt { get; set; }
            public bool IsActive { get; set; } = true;
            public List<Guid> LevelIds { get; set; } = new();
        }

        private async Task<string?> ValidateAsync(InstitutionDto d, Guid? id)
        {
            if (string.IsNullOrWhiteSpace(d.Name) || d.Name.Trim().Length > 150) return "Nom requis (150 caractères max).";
            if (d.Seats < 1 || d.Seats > 100000) return "Nombre de places invalide (1 à 100 000).";
            if (d.EndsAt.Date <= DateTime.UtcNow.Date && d.IsActive) return "La date de fin du contrat doit être dans le futur.";
            if (d.LevelIds.Count == 0) return "Choisis au moins une classe couverte.";
            var ids = d.LevelIds.Distinct().ToList();
            if (await _db.Levels.CountAsync(l => ids.Contains(l.Id)) != ids.Count) return "Classe introuvable.";
            var name = d.Name.Trim();
            if (await _db.Institutions.AnyAsync(i => i.Name == name && i.Id != id)) return "Un établissement porte déjà ce nom.";
            return null;
        }

        private async Task<object> RowAsync(Institution i) => new
        {
            i.Id, i.Name, i.JoinCode, i.ContactName, i.ContactEmail, i.Seats, i.IsActive,
            endsAt = i.EndsAt.ToString("yyyy-MM-dd"),
            expired = i.EndsAt <= DateTime.UtcNow,
            members = await _svc.MembersCountAsync(i.Id),
            levelIds = i.Levels.Select(l => l.LevelId).ToList(),
            levels = i.Levels.Select(l => l.Level.Name).OrderBy(n => n).ToList(),
        };

        [HttpGet]
        public async Task<IActionResult> List()
        {
            var list = await _db.Institutions.AsNoTracking().Include(i => i.Levels).ThenInclude(l => l.Level).OrderBy(i => i.Name).ToListAsync();
            var counts = await _db.Students.Where(s => s.InstitutionId != null).GroupBy(s => s.InstitutionId!.Value)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            return Ok(list.Select(i => new
            {
                i.Id, i.Name, i.JoinCode, i.ContactName, i.ContactEmail, i.Seats, i.IsActive,
                endsAt = i.EndsAt.ToString("yyyy-MM-dd"), expired = i.EndsAt <= DateTime.UtcNow,
                members = counts.GetValueOrDefault(i.Id),
                levelIds = i.Levels.Select(l => l.LevelId).ToList(),
                levels = i.Levels.Select(l => l.Level.Name).OrderBy(n => n).ToList(),
            }));
        }

        [HttpPost]
        public async Task<IActionResult> Create(InstitutionDto d)
        {
            if (await ValidateAsync(d, null) is { } err) return BadRequest(err);
            var inst = new Institution
            {
                Name = d.Name.Trim(), JoinCode = await _svc.UniqueCodeAsync(), ContactName = d.ContactName?.Trim(), ContactEmail = d.ContactEmail?.Trim(),
                Seats = d.Seats, EndsAt = d.EndsAt.Date.AddDays(1).AddSeconds(-1), IsActive = d.IsActive,
            };
            _db.Institutions.Add(inst);
            await _db.SaveChangesAsync();
            foreach (var lid in d.LevelIds.Distinct()) _db.InstitutionLevels.Add(new InstitutionLevel { InstitutionId = inst.Id, LevelId = lid });
            await _db.SaveChangesAsync();
            return Ok(new { inst.Id, inst.JoinCode });
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, InstitutionDto d)
        {
            var inst = await _db.Institutions.Include(i => i.Levels).FirstOrDefaultAsync(i => i.Id == id);
            if (inst == null) return NotFound();
            if (await ValidateAsync(d, id) is { } err) return BadRequest(err);
            if (d.Seats < await _svc.MembersCountAsync(id)) return BadRequest("Moins de places que de membres actuels : retire d'abord des élèves.");

            inst.Name = d.Name.Trim(); inst.ContactName = d.ContactName?.Trim(); inst.ContactEmail = d.ContactEmail?.Trim();
            inst.Seats = d.Seats; inst.EndsAt = d.EndsAt.Date.AddDays(1).AddSeconds(-1); inst.IsActive = d.IsActive;
            var wanted = d.LevelIds.Distinct().ToHashSet();
            _db.InstitutionLevels.RemoveRange(inst.Levels.Where(l => !wanted.Contains(l.LevelId)));
            foreach (var lid in wanted.Where(w => inst.Levels.All(l => l.LevelId != w)))
                _db.InstitutionLevels.Add(new InstitutionLevel { InstitutionId = id, LevelId = lid });
            await _db.SaveChangesAsync();

            var fresh = await _db.Institutions.Include(i => i.Levels).FirstAsync(i => i.Id == id);
            await _svc.SyncMembersAsync(fresh);
            return NoContent();
        }

        // Nouveau code : l'ancien ne permet plus de rejoindre (les membres actuels restent rattachés).
        [HttpPost("{id:guid}/regenerate-code")]
        public async Task<IActionResult> Regenerate(Guid id)
        {
            var inst = await _db.Institutions.FindAsync(id);
            if (inst == null) return NotFound();
            inst.JoinCode = await _svc.UniqueCodeAsync();
            await _db.SaveChangesAsync();
            return Ok(new { inst.JoinCode });
        }

        [HttpGet("{id:guid}/members")]
        public async Task<IActionResult> Members(Guid id) =>
            Ok(await _db.Students.AsNoTracking().Where(s => s.InstitutionId == id).OrderBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, s.Email, s.Phone }).ToListAsync());

        [HttpDelete("{id:guid}/members/{studentId:guid}")]
        public async Task<IActionResult> RemoveMember(Guid id, Guid studentId)
        {
            var s = await _db.Students.FirstOrDefaultAsync(x => x.Id == studentId && x.InstitutionId == id);
            if (s == null) return NotFound();
            await _svc.RevokeAsync(id, studentId);
            s.InstitutionId = null;
            await _db.SaveChangesAsync();
            return NoContent();
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var inst = await _db.Institutions.FindAsync(id);
            if (inst == null) return NotFound();
            await _svc.RevokeAsync(id);
            await _db.Students.Where(s => s.InstitutionId == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.InstitutionId, (Guid?)null));
            _db.Institutions.Remove(inst);
            await _db.SaveChangesAsync();
            return NoContent();
        }
    }
}
