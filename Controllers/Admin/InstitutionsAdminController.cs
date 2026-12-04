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

        /// <summary>Tableau de bord d'un établissement : activité de ses élèves sur la période, quiz les plus difficiles.</summary>
        [HttpGet("{id:guid}/dashboard")]
        public async Task<IActionResult> Dashboard(Guid id, [FromQuery] int days = 30)
        {
            days = Math.Clamp(days, 1, 365);
            if (!await _db.Institutions.AnyAsync(i => i.Id == id)) return NotFound("Établissement introuvable.");
            var since = DateTime.UtcNow.AddDays(-days);
            var members = await _db.Students.AsNoTracking().Where(s => s.InstitutionId == id)
                .Select(s => new { s.Id, s.Name }).ToListAsync();
            var ids = members.Select(m => m.Id).ToList();
            var scores = await _db.Scores.AsNoTracking().Where(x => ids.Contains(x.StudentId) && x.TakenAt >= since)
                .Select(x => new { x.StudentId, x.QuizId, x.Value, x.TakenAt, Title = x.Quiz.Title, Subject = x.Quiz.Subject.Name }).ToListAsync();
            var perStudent = members.Select(m =>
            {
                var mine = scores.Where(x => x.StudentId == m.Id).ToList();
                return new
                {
                    m.Id, m.Name, quizzes = mine.Count,
                    average = mine.Count > 0 ? Math.Round(mine.Average(x => x.Value), 1) : (double?)null,
                    lastActivity = mine.Count > 0 ? mine.Max(x => x.TakenAt) : (DateTime?)null,
                };
            }).OrderByDescending(x => x.quizzes).ThenBy(x => x.Name).ToList();
            var hardest = scores.GroupBy(x => x.QuizId).Where(g => g.Count() >= 3)
                .Select(g => new { title = g.First().Title, subject = g.First().Subject, plays = g.Count(), average = Math.Round(g.Average(x => x.Value), 1) })
                .OrderBy(x => x.average).Take(5).ToList();
            var bySubject = scores.GroupBy(x => x.Subject)
                .Select(g => new { subject = g.Key, plays = g.Count(), average = Math.Round(g.Average(x => x.Value), 1) })
                .OrderBy(x => x.average).ToList();
            return Ok(new
            {
                days, members = members.Count,
                activeStudents = perStudent.Count(x => x.quizzes > 0),
                quizzes = scores.Count,
                average = scores.Count > 0 ? Math.Round(scores.Average(x => x.Value), 1) : (double?)null,
                students = perStudent, hardest, bySubject,
            });
        }

        // ---- Administrateurs d'établissement (comptes qui consultent les élèves de l'école) ----
        public class SchoolAdminDto
        {
            public string Name { get; set; } = "";
            public string? Email { get; set; }
            public string? Phone { get; set; }
            public string Password { get; set; } = "";
        }

        [HttpGet("{id:guid}/admins")]
        public async Task<IActionResult> Admins(Guid id) =>
            Ok(await (from a in _db.InstitutionAdmins.AsNoTracking()
                      join u in _db.Users.AsNoTracking() on a.UserId equals u.Id
                      where a.InstitutionId == id
                      orderby u.Name
                      select new { u.Id, u.Name, u.Email, u.Phone, u.IsActive, u.LastConnectedAt }).ToListAsync());

        [HttpPost("{id:guid}/admins")]
        public async Task<IActionResult> AddAdmin(Guid id, [FromBody] SchoolAdminDto d)
        {
            if (!await _db.Institutions.AnyAsync(i => i.Id == id)) return NotFound("Établissement introuvable.");
            if (string.IsNullOrWhiteSpace(d.Name)) return BadRequest("Le nom est obligatoire.");
            if (string.IsNullOrWhiteSpace(d.Email) && string.IsNullOrWhiteSpace(d.Phone)) return BadRequest("Email ou téléphone obligatoire.");
            if (d.Password.Length < 8) return BadRequest("Mot de passe : 8 caractères minimum.");
            var email = string.IsNullOrWhiteSpace(d.Email) ? null : d.Email.Trim();
            var phone = string.IsNullOrWhiteSpace(d.Phone) ? null : d.Phone.Trim();
            if (email != null && await _db.Users.AnyAsync(u => u.Email == email)) return BadRequest("Cet email est déjà utilisé.");
            if (phone != null && await _db.Users.AnyAsync(u => u.Phone == phone)) return BadRequest("Ce téléphone est déjà utilisé.");
            var user = new User
            {
                Id = Guid.NewGuid(), Name = d.Name.Trim(), Email = email, Phone = phone,
                PasswordHash = ElearningAPI.Helpers.PasswordHasher.Hash(d.Password),
                Role = "SchoolAdmin", UserType = "SchoolAdmin", CreatedAt = DateTime.UtcNow, MustChangePassword = true,
            };
            _db.Users.Add(user);
            _db.InstitutionAdmins.Add(new InstitutionAdmin { UserId = user.Id, InstitutionId = id });
            await _db.SaveChangesAsync();
            return Ok(new { user.Id, user.Name, user.Email, user.Phone });
        }

        [HttpDelete("{id:guid}/admins/{userId:guid}")]
        public async Task<IActionResult> RemoveAdmin(Guid id, Guid userId)
        {
            var link = await _db.InstitutionAdmins.FirstOrDefaultAsync(a => a.UserId == userId && a.InstitutionId == id);
            if (link == null) return NotFound();
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.Role == "SchoolAdmin");
            _db.InstitutionAdmins.Remove(link);
            if (user != null) _db.Users.Remove(user);
            await _db.SaveChangesAsync();
            return NoContent();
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
            var adminIds = await _db.InstitutionAdmins.Where(a => a.InstitutionId == id).Select(a => a.UserId).ToListAsync();
            await _db.Users.Where(u => adminIds.Contains(u.Id) && u.Role == "SchoolAdmin").ExecuteDeleteAsync();
            await _db.Students.Where(s => s.InstitutionId == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.InstitutionId, (Guid?)null));
            _db.Institutions.Remove(inst);
            await _db.SaveChangesAsync();
            return NoContent();
        }
    }
}
