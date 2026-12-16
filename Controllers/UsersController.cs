using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ElearningAPI.DTOs.Users;
using ElearningAPI.Models;
using ElearningAPI.Helpers;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class UsersController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly Microsoft.Extensions.Caching.Memory.IMemoryCache _cache;

        public UsersController(AppDbContext context, Microsoft.Extensions.Caching.Memory.IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        // ----------------------------------------------------
        // 1. GET ALL USERS (ADMIN)
        // ----------------------------------------------------
        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllUsers()
        {
            // ADMIN USERS — les élèves existent aussi dans Users (même Id) :
            // on les exclut ici pour ne pas les lister deux fois.
            var admins = await _context.Users
                .Where(u => !_context.Students.Any(s => s.Id == u.Id))
                .Select(u => new UserFullDto
                {
                    Id = u.Id,
                    Name = u.Name,
                    FirstName = u.FirstName,
                    Email = u.Email,
                    Phone = u.Phone,
                    Role = u.Role,
                    UserType = u.UserType,
                    AvatarUrl = u.AvatarUrl,
                    CreatedAt = u.CreatedAt,
                    LastConnectedAt = u.LastConnectedAt,
                    LastActivityAt = u.LastActivityAt,
                    IsActive = u.IsActive,

                    // Champs Student mis à null pour les admins
                    Country = null,
                    Region = null,
                    City = null,
                    SchoolName = null,
                    ClassName = null,
                    Gender = null,
                    BirthYear = null,
                    FavoriteSubject = null,
                    IsMember = null
                })
                .ToListAsync();

            // STUDENTS
            var students = await _context.Students
                .Select(s => new UserFullDto
                {
                    Id = s.Id,
                    Name = s.Name,
                    FirstName = s.FirstName,
                    Email = s.Email,
                    Phone = s.Phone,
                    Role = s.Role,
                    UserType = "Student",
                    AvatarUrl = s.AvatarUrl,
                    CreatedAt = s.CreatedAt,
                    LastConnectedAt = s.LastConnectedAt,
                    LastActivityAt = s.LastActivityAt,
                    IsActive = s.IsActive,

                    Country = s.Country,
                    Region = s.Region,
                    City = s.City,

                    SchoolName = s.SchoolName,
                    ClassName = s.ClassName,

                    Gender = s.Gender,
                    BirthYear = s.BirthYear,
                    FavoriteSubject = s.FavoriteSubject,
                    IsMember = s.IsMember
                })
                .ToListAsync();

            // La connexion met à jour Users : on reprend ces valeurs pour les élèves.
            var studentIds = students.Select(s => s.Id).ToList();
            var accounts = await _context.Users
                .Where(u => studentIds.Contains(u.Id))
                .Select(u => new { u.Id, u.LastConnectedAt, u.LastActivityAt, u.IsActive })
                .ToDictionaryAsync(u => u.Id);
            foreach (var s in students)
            {
                if (!accounts.TryGetValue(s.Id, out var acc)) continue;
                s.LastConnectedAt = acc.LastConnectedAt ?? s.LastConnectedAt;
                s.LastActivityAt = acc.LastActivityAt ?? s.LastActivityAt;
                s.IsActive = acc.IsActive && (s.IsActive ?? true);
            }

            // Fusion des deux listes
            var allUsers = admins.Concat(students)
                                 .OrderBy(u => u.Name)
                                 .ToList();

            return Ok(allUsers);
        }

        /// <summary>Efface un compte et ses données personnelles. Renvoie (trouvé, était élève).</summary>
        private async Task<(bool, bool)> EraseAccountAsync(Guid id)
        {
            _cache.Remove($"acct-active:{id}");
            // Un même compte existe dans Users ET dans Students ou Admins :
            // il faut supprimer toutes les lignes.
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
            var student = await _context.Students.FirstOrDefaultAsync(s => s.Id == id);
            var admin = await _context.Admins.FirstOrDefaultAsync(a => a.Id == id);

            if (user == null && student == null && admin == null)
                return (false, false);

            // Données personnelles liées au compte (phase 1 PWA)
            _context.Favorites.RemoveRange(_context.Favorites.Where(f => f.UserId == id));
            _context.EpreuveViews.RemoveRange(_context.EpreuveViews.Where(v => v.UserId == id));
            await _context.MockExamAttempts.Where(a => a.StudentId == id).ExecuteDeleteAsync();
            await _context.Subscriptions.Where(s => s.UserId == id && s.InstitutionId != null).ExecuteDeleteAsync();
            await _context.ContentViews.Where(v => v.UserId == id).ExecuteUpdateAsync(u => u.SetProperty(v => v.UserId, (Guid?)null));
            await _context.StudentBadges.Where(b => b.StudentId == id).ExecuteDeleteAsync();
            await _context.PushSubscriptions.Where(p => p.UserId == id).ExecuteDeleteAsync();

            // Quiz privés d'un enseignant : supprimés avec son compte (ses devoirs partent avec ses classes).
            var ownQuizzes = await _context.Quizzes.Include(q => q.Questions).Where(q => q.OwnerTeacherId == id).ToListAsync();
            foreach (var q in ownQuizzes) { _context.Questions.RemoveRange(q.Questions); _context.Quizzes.Remove(q); }

            // Groupes d'étude : le plus ancien autre membre reprend le groupe ; sans autre membre, le groupe disparaît.
            if (student != null)
            {
                var owned = await _context.StudyGroups.Where(g => g.OwnerId == id).ToListAsync();
                foreach (var g in owned)
                {
                    var next = await _context.GroupMembers.Where(m => m.GroupId == g.Id && m.StudentId != id).OrderBy(m => m.JoinedAt).Select(m => (Guid?)m.StudentId).FirstOrDefaultAsync();
                    if (next == null) _context.StudyGroups.Remove(g); else g.OwnerId = next.Value;
                }
                await _context.SaveChangesAsync();
                await _context.GroupReports.Where(r => r.ReporterId == id).ExecuteDeleteAsync();
            }

            if (student != null) _context.Students.Remove(student);
            if (admin != null) _context.Admins.Remove(admin);
            if (user != null) _context.Users.Remove(user);

            await _context.SaveChangesAsync();

            _cache.Remove($"acct-active:{id}");
            return (true, student != null);
        }

        public class DeleteMeDto { public string Password { get; set; } = ""; }

        // ----------------------------------------------------
        // DELETE MY ACCOUNT (élève, exigé par Google Play)
        // ----------------------------------------------------
        [HttpPost("me/delete")]
        [Authorize]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
        public async Task<IActionResult> DeleteMyAccount(DeleteMeDto dto)
        {
            var id = User.GetUserId() ?? Guid.Empty;
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return Unauthorized();
            if (user.Role != "Teacher" && !await _context.Students.AnyAsync(s => s.Id == id))
                return BadRequest("Les comptes administrateur et établissement se suppriment en contactant le support.");
            if (!PasswordHasher.Verify(user.PasswordHash, dto?.Password ?? ""))
                return BadRequest("Mot de passe incorrect.");
            await EraseAccountAsync(id);
            return Ok(new { message = "Compte supprimé." });
        }

        // ----------------------------------------------------
        // 2. DELETE USER (ADMIN)
        // ----------------------------------------------------
        [HttpDelete("{id}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteUser(Guid id)
        {
            // Empêcher un admin de supprimer son propre compte
            if (User.GetUserId() == id)
                return BadRequest("You cannot delete your own admin account.");

            var (found, wasStudent) = await EraseAccountAsync(id);
            if (!found) return NotFound("User not found");

            return Ok(new
            {
                message = wasStudent ? "Student deleted successfully" : "Admin user deleted successfully"
            });
        }

        // ----------------------------------------------------
        // 3. DISABLE USER (ADMIN)
        // ----------------------------------------------------
        [HttpPut("{id}/disable")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DisableUser(Guid id)
        {
            // Empêcher un admin de se désactiver lui-même
            if (User.GetUserId() == id)
                return BadRequest("You cannot disable your own admin account.");

            var found = await SetActiveAsync(id, false);
            if (found == null)
                return NotFound("User not found");

            // Couper les sessions en cours
            var tokens = await _context.RefreshTokens
                .Where(r => r.UserId == id && r.RevokedAt == null)
                .ToListAsync();
            foreach (var t in tokens)
                t.RevokedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            _cache.Remove($"acct-active:{id}");

            return Ok(new { message = $"{found} account disabled successfully" });
        }

        // ----------------------------------------------------
        // 4. ENABLE USER (ADMIN)
        // ----------------------------------------------------
        [HttpPut("{id}/enable")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> EnableUser(Guid id)
        {
            var found = await SetActiveAsync(id, true);
            if (found == null)
                return NotFound("User not found");

            await _context.SaveChangesAsync();
            _cache.Remove($"acct-active:{id}");

            return Ok(new { message = $"{found} account enabled successfully" });
        }

        /// <summary>
        /// Met à jour IsActive dans Users et Students. Renvoie "Student", "Admin" ou null.
        /// </summary>
        private async Task<string?> SetActiveAsync(Guid id, bool isActive)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
            var student = await _context.Students.FirstOrDefaultAsync(s => s.Id == id);

            if (user == null && student == null)
                return null;

            if (user != null) user.IsActive = isActive;
            if (student != null) student.IsActive = isActive;

            return student != null || user?.UserType == "Student" ? "Student" : "Admin";
        }
    }
}
