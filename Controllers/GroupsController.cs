using ElearningAPI.Helpers;
using ElearningAPI.Models.Groups;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>
    /// Groupes d'étude entre élèves : création, code d'invitation, activités communes (quiz),
    /// résultats partagés uniquement avec le consentement de chacun, discussion modérée.
    /// </summary>
    [ApiController]
    [Route("api/groups")]
    [Authorize(Roles = "Student")]
    public class GroupsController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly PushService _push;
        private readonly ILogger<GroupsController> _log;
        public GroupsController(AppDbContext db, PushService push, ILogger<GroupsController> log) { _db = db; _push = push; _log = log; }

        private Guid Me => User.GetUserId() ?? Guid.Empty;

        private static string? Clean(string? s, int max) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : (s.Length > max ? s[..max] : s); }

        /// <summary>Le groupe si je suis membre, sinon null.</summary>
        private Task<StudyGroup?> MyGroupAsync(Guid id) =>
            _db.StudyGroups.FirstOrDefaultAsync(g => g.Id == id && g.Members.Any(m => m.StudentId == Me));

        private async Task<string> UniqueCodeAsync()
        {
            for (var i = 0; i < 10; i++)
            {
                var code = ClassRules.NewJoinCode();
                if (!await _db.StudyGroups.AnyAsync(g => g.JoinCode == code) && !await _db.TeacherClasses.AnyAsync(c => c.JoinCode == code)) return code;
            }
            return ClassRules.NewJoinCode();
        }

        // ---------------- Liste, création, adhésion ----------------

        [HttpGet("mine")]
        public async Task<IActionResult> Mine()
        {
            var rows = await _db.GroupMembers.AsNoTracking().Where(m => m.StudentId == Me)
                .OrderBy(m => m.Group.Name)
                .Select(m => new
                {
                    id = m.GroupId, name = m.Group.Name, isOwner = m.Group.OwnerId == Me, members = m.Group.Members.Count,
                    activities = m.Group.Activities.Count, joinedAt = m.JoinedAt, shareResults = m.ShareResults,
                }).ToListAsync();
            return Ok(rows);
        }

        public class CreateDto { public string Name { get; set; } = ""; }

        [HttpPost]
        public async Task<IActionResult> Create(CreateDto dto)
        {
            var name = Clean(dto?.Name, 80);
            if (name == null || name.Length < 2) return BadRequest("Donne un nom de 2 caractères au moins à ton groupe.");
            if (await _db.StudyGroups.CountAsync(g => g.OwnerId == Me) >= GroupRules.MaxOwnedPerStudent)
                return BadRequest($"Tu peux créer {GroupRules.MaxOwnedPerStudent} groupes au plus.");
            if (await _db.GroupMembers.CountAsync(m => m.StudentId == Me) >= GroupRules.MaxGroupsPerStudent)
                return BadRequest($"Tu peux appartenir à {GroupRules.MaxGroupsPerStudent} groupes au plus : quitte-en un d'abord.");
            var g = new StudyGroup { OwnerId = Me, Name = name, JoinCode = await UniqueCodeAsync() };
            g.Members.Add(new GroupMember { StudentId = Me });
            _db.StudyGroups.Add(g);
            await _db.SaveChangesAsync();
            return Ok(new { id = g.Id, name = g.Name, joinCode = g.JoinCode });
        }

        public class JoinDto { public string Code { get; set; } = ""; public bool Accepted { get; set; } }

        [HttpPost("join")]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Join(JoinDto dto)
        {
            if (dto == null || !dto.Accepted)
                return BadRequest("Tu dois accepter que ton prénom et l'initiale de ton nom soient visibles des membres du groupe.");
            var code = ClassRules.NormalizeCode(dto.Code);
            var g = await _db.StudyGroups.FirstOrDefaultAsync(x => x.JoinCode == code);
            if (g == null || !g.JoinOpen) return NotFound("Code invalide ou groupe fermé.");
            if (await _db.GroupBans.AnyAsync(b => b.GroupId == g.Id && b.StudentId == Me)) return NotFound("Code invalide ou groupe fermé.");
            if (await _db.GroupMembers.AnyAsync(m => m.GroupId == g.Id && m.StudentId == Me))
                return Ok(new { id = g.Id, name = g.Name, alreadyMember = true });
            if (await _db.GroupMembers.CountAsync(m => m.StudentId == Me) >= GroupRules.MaxGroupsPerStudent)
                return BadRequest($"Tu peux appartenir à {GroupRules.MaxGroupsPerStudent} groupes au plus : quitte-en un d'abord.");
            if (await _db.GroupMembers.CountAsync(m => m.GroupId == g.Id) >= GroupRules.MaxMembers)
                return BadRequest("Ce groupe est complet.");
            _db.GroupMembers.Add(new GroupMember { GroupId = g.Id, StudentId = Me });
            await _db.SaveChangesAsync();
            return Ok(new { id = g.Id, name = g.Name });
        }

        // ---------------- Détail ----------------

        [HttpGet("{id:guid}")]
        public async Task<IActionResult> Detail(Guid id)
        {
            var g = await _db.StudyGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Members.Any(m => m.StudentId == Me));
            if (g == null) return NotFound();
            var owner = g.OwnerId == Me;

            var members = await _db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id)
                .Select(m => new { m.StudentId, m.Student.Name, m.Student.FirstName, m.JoinedAt, m.ShareResults, m.Muted }).ToListAsync();
            var me = members.First(m => m.StudentId == Me);

            var acts = await _db.GroupActivities.AsNoTracking().Where(a => a.GroupId == id)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => new { Activity = a, QuizTitle = a.Quiz.Title, Subject = a.Quiz.Subject.Name, a.Quiz.DurationMinutes, Questions = a.Quiz.Questions.Count, QuizActive = a.Quiz.IsActive })
                .ToListAsync();
            var quizIds = acts.Select(a => a.Activity.QuizId).Distinct().ToList();
            var shareIds = members.Where(m => m.ShareResults).Select(m => m.StudentId).ToList();
            var visibleIds = shareIds.Append(Me).Distinct().ToList();
            var scores = quizIds.Count == 0 ? new() : await _db.Scores.AsNoTracking()
                .Where(s => visibleIds.Contains(s.StudentId) && quizIds.Contains(s.QuizId))
                .Select(s => new { s.StudentId, s.QuizId, s.Value, s.TakenAt }).ToListAsync();
            var now = DateTime.UtcNow;

            var activities = acts.Select(r =>
            {
                var mine = GroupRules.Result(r.Activity, scores.Where(s => s.StudentId == Me && s.QuizId == r.Activity.QuizId).Select(s => (s.Value, s.TakenAt)));
                var sharers = members.Count(m => m.ShareResults);
                var sharedDone = shareIds.Count(sid => GroupRules.Result(r.Activity, scores.Where(s => s.StudentId == sid && s.QuizId == r.Activity.QuizId).Select(s => (s.Value, s.TakenAt))).Attempts > 0);
                var status = mine.Attempts > 0 ? "done" : (r.Activity.DueAt != null && r.Activity.DueAt < now ? "overdue" : "todo");
                return new
                {
                    id = r.Activity.Id, quizId = r.Activity.QuizId, quizTitle = r.QuizTitle, subjectName = r.Subject,
                    durationMinutes = r.DurationMinutes, questionsCount = r.Questions, available = r.QuizActive,
                    message = r.Activity.Message, dueAt = r.Activity.DueAt, createdAt = r.Activity.CreatedAt,
                    status, best = mine.Best, attempts = mine.Attempts, sharedCount = sharers, sharedDone,
                };
            }).ToList();

            var banned = owner
                ? await _db.GroupBans.AsNoTracking().Where(b => b.GroupId == id).Select(b => new { studentId = b.StudentId, name = b.Student.Name, first = b.Student.FirstName }).ToListAsync()
                : null;

            return Ok(new
            {
                id = g.Id, name = g.Name, isOwner = owner, createdAt = g.CreatedAt, postsEnabled = g.PostsEnabled,
                joinCode = owner ? g.JoinCode : null, joinOpen = owner ? (bool?)g.JoinOpen : null,
                me = new { shareResults = me.ShareResults, muted = me.Muted },
                members = members.OrderByDescending(m => m.StudentId == g.OwnerId).ThenBy(m => m.JoinedAt).Select(m => new
                {
                    studentId = m.StudentId, name = GroupRules.PublicName(m.Name, m.FirstName), isOwner = m.StudentId == g.OwnerId, isMe = m.StudentId == Me,
                    shareResults = m.ShareResults, muted = owner ? (bool?)m.Muted : null, joinedAt = m.JoinedAt,
                }),
                banned = banned?.Select(b => new { b.studentId, name = GroupRules.PublicName(b.name, b.first) }),
                activities,
            });
        }

        // ---------------- Réglages du groupe (créateur) ----------------

        public class UpdateDto { public string? Name { get; set; } public bool? JoinOpen { get; set; } public bool? PostsEnabled { get; set; } }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, UpdateDto dto)
        {
            var g = await _db.StudyGroups.FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == Me);
            if (g == null) return NotFound();
            if (dto.Name != null)
            {
                var name = Clean(dto.Name, 80);
                if (name == null || name.Length < 2) return BadRequest("Donne un nom de 2 caractères au moins.");
                g.Name = name;
            }
            if (dto.JoinOpen.HasValue) g.JoinOpen = dto.JoinOpen.Value;
            if (dto.PostsEnabled.HasValue) g.PostsEnabled = dto.PostsEnabled.Value;
            await _db.SaveChangesAsync();
            return Ok(new { message = "Groupe mis à jour." });
        }

        [HttpPost("{id:guid}/regenerate-code")]
        public async Task<IActionResult> RegenerateCode(Guid id)
        {
            var g = await _db.StudyGroups.FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == Me);
            if (g == null) return NotFound();
            g.JoinCode = await UniqueCodeAsync(); g.JoinOpen = true;
            await _db.SaveChangesAsync();
            return Ok(new { joinCode = g.JoinCode });
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> DeleteGroup(Guid id)
        {
            var n = await _db.StudyGroups.Where(g => g.Id == id && g.OwnerId == Me).ExecuteDeleteAsync();
            return n == 0 ? NotFound() : Ok(new { message = "Groupe supprimé." });
        }

        // ---------------- Moi dans le groupe ----------------

        public class ShareDto { public bool ShareResults { get; set; } }

        /// <summary>Partager (ou ne plus partager) mes résultats aux activités avec les membres du groupe. Désactivé par défaut.</summary>
        [HttpPut("{id:guid}/me")]
        public async Task<IActionResult> SetShare(Guid id, ShareDto dto)
        {
            var m = await _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == id && x.StudentId == Me);
            if (m == null) return NotFound();
            m.ShareResults = dto.ShareResults; m.ShareChangedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return Ok(new { shareResults = m.ShareResults });
        }

        [HttpDelete("{id:guid}/leave")]
        public async Task<IActionResult> Leave(Guid id)
        {
            var g = await MyGroupAsync(id);
            if (g == null) return NotFound();
            await _db.GroupMembers.Where(m => m.GroupId == id && m.StudentId == Me).ExecuteDeleteAsync();
            if (g.OwnerId == Me)
            {
                // Le plus ancien membre reprend le groupe ; sans membre, le groupe disparaît.
                var next = await _db.GroupMembers.Where(m => m.GroupId == id).OrderBy(m => m.JoinedAt).Select(m => (Guid?)m.StudentId).FirstOrDefaultAsync();
                if (next == null) await _db.StudyGroups.Where(x => x.Id == id).ExecuteDeleteAsync();
                else { g.OwnerId = next.Value; await _db.SaveChangesAsync(); }
            }
            return Ok(new { message = "Tu as quitté le groupe." });
        }

        // ---------------- Modération des membres (créateur) ----------------

        public class MuteDto { public bool Muted { get; set; } }

        [HttpPut("{id:guid}/members/{studentId:guid}/mute")]
        public async Task<IActionResult> Mute(Guid id, Guid studentId, MuteDto dto)
        {
            if (!await _db.StudyGroups.AnyAsync(g => g.Id == id && g.OwnerId == Me)) return NotFound();
            if (studentId == Me) return BadRequest("Tu ne peux pas te rendre muet toi-même.");
            var m = await _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == id && x.StudentId == studentId);
            if (m == null) return NotFound();
            m.Muted = dto.Muted;
            await _db.SaveChangesAsync();
            return Ok(new { muted = m.Muted });
        }

        /// <summary>Retire un membre ; avec ban=true il ne peut plus rejoindre avec le code.</summary>
        [HttpDelete("{id:guid}/members/{studentId:guid}")]
        public async Task<IActionResult> Remove(Guid id, Guid studentId, [FromQuery] bool ban = false)
        {
            if (!await _db.StudyGroups.AnyAsync(g => g.Id == id && g.OwnerId == Me)) return NotFound();
            if (studentId == Me) return BadRequest("Pour partir, utilise « Quitter le groupe ».");
            var n = await _db.GroupMembers.Where(m => m.GroupId == id && m.StudentId == studentId).ExecuteDeleteAsync();
            if (n == 0) return NotFound();
            if (ban && !await _db.GroupBans.AnyAsync(b => b.GroupId == id && b.StudentId == studentId))
            {
                _db.GroupBans.Add(new GroupBan { GroupId = id, StudentId = studentId });
                await _db.SaveChangesAsync();
            }
            return Ok(new { message = ban ? "Membre exclu." : "Membre retiré." });
        }

        [HttpDelete("{id:guid}/bans/{studentId:guid}")]
        public async Task<IActionResult> Unban(Guid id, Guid studentId)
        {
            if (!await _db.StudyGroups.AnyAsync(g => g.Id == id && g.OwnerId == Me)) return NotFound();
            var n = await _db.GroupBans.Where(b => b.GroupId == id && b.StudentId == studentId).ExecuteDeleteAsync();
            return n == 0 ? NotFound() : Ok(new { message = "Élève réintégré (il peut rejoindre à nouveau avec le code)." });
        }

        // ---------------- Activités communes ----------------

        /// <summary>Quiz proposables : quiz publics actifs (l'accès gratuit ou abonné de chacun reste inchangé).</summary>
        [HttpGet("quizzes")]
        public async Task<IActionResult> Quizzes([FromQuery] string? search)
        {
            var q = _db.Quizzes.AsNoTracking().Where(x => x.IsActive && x.OwnerTeacherId == null && x.Questions.Any());
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                q = q.Where(x => x.Title.ToLower().Contains(term) || x.Subject.Name.ToLower().Contains(term));
            }
            var list = await q.OrderBy(x => x.Title.ToLower()).Take(30).Select(x => new
            {
                id = x.Id, title = x.Title, durationMinutes = x.DurationMinutes, questionsCount = x.Questions.Count,
                subjectName = x.Subject.Name, levelName = x.Level.Name,
            }).ToListAsync();
            return Ok(list);
        }

        public class ActivityDto { public Guid QuizId { get; set; } public string? Message { get; set; } public DateTime? DueAt { get; set; } }

        [HttpPost("{id:guid}/activities")]
        public async Task<IActionResult> CreateActivity(Guid id, ActivityDto dto)
        {
            var g = await _db.StudyGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == Me);
            if (g == null) return NotFound();
            var quiz = await _db.Quizzes.AsNoTracking().Where(q => q.Id == dto.QuizId && q.IsActive && q.OwnerTeacherId == null && q.Questions.Any())
                .Select(q => new { q.Id, q.Title }).FirstOrDefaultAsync();
            if (quiz == null) return BadRequest("Quiz introuvable.");
            var due = dto.DueAt?.ToUniversalTime();
            if (due != null && due < DateTime.UtcNow) return BadRequest("La date limite doit être dans le futur.");
            var message = Clean(dto.Message, 300);
            if (dto.Message != null && dto.Message.Trim().Length > 300) return BadRequest("Le message fait 300 caractères au plus.");
            if (await _db.GroupActivities.CountAsync(a => a.GroupId == id) >= GroupRules.MaxActivities)
                return BadRequest("Ce groupe a déjà trop d'activités : supprime les anciennes.");

            var a = new GroupActivity { GroupId = id, QuizId = quiz.Id, CreatedById = Me, Message = message, DueAt = due };
            _db.GroupActivities.Add(a);
            await _db.SaveChangesAsync();

            var others = await _db.GroupMembers.Where(m => m.GroupId == id && m.StudentId != Me).Select(m => new { m.StudentId, m.Student.Language }).ToListAsync();
            foreach (var s in others)
            {
                try
                {
                    var en = s.Language == "en";
                    await _push.SendAsync(s.StudentId, en ? "New group activity" : "Nouvelle activité de groupe", $"{g.Name} : {quiz.Title}", $"/app/groupes/{id}");
                }
                catch (Exception ex) { _log.LogWarning(ex, "Notification d'activité de groupe non envoyée"); }
            }
            return Ok(new { id = a.Id });
        }

        [HttpDelete("{id:guid}/activities/{activityId:guid}")]
        public async Task<IActionResult> DeleteActivity(Guid id, Guid activityId)
        {
            if (!await _db.StudyGroups.AnyAsync(g => g.Id == id && g.OwnerId == Me)) return NotFound();
            var n = await _db.GroupActivities.Where(a => a.Id == activityId && a.GroupId == id).ExecuteDeleteAsync();
            return n == 0 ? NotFound() : Ok(new { message = "Activité supprimée." });
        }

        /// <summary>Classement d'une activité : uniquement les membres qui partagent leurs résultats, plus moi.</summary>
        [HttpGet("{id:guid}/activities/{activityId:guid}/results")]
        public async Task<IActionResult> Results(Guid id, Guid activityId)
        {
            if (await MyGroupAsync(id) == null) return NotFound();
            var a = await _db.GroupActivities.AsNoTracking().FirstOrDefaultAsync(x => x.Id == activityId && x.GroupId == id);
            if (a == null) return NotFound();
            var members = await _db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id && (m.ShareResults || m.StudentId == Me))
                .Select(m => new { m.StudentId, m.Student.Name, m.Student.FirstName, m.ShareResults }).ToListAsync();
            var ids = members.Select(m => m.StudentId).ToList();
            var scores = await _db.Scores.AsNoTracking().Where(s => ids.Contains(s.StudentId) && s.QuizId == a.QuizId)
                .Select(s => new { s.StudentId, s.Value, s.TakenAt }).ToListAsync();
            var rows = members.Select(m =>
            {
                var r = GroupRules.Result(a, scores.Where(s => s.StudentId == m.StudentId).Select(s => (s.Value, s.TakenAt)));
                return new { studentId = m.StudentId, name = GroupRules.PublicName(m.Name, m.FirstName), isMe = m.StudentId == Me, shared = m.ShareResults, best = r.Best, attempts = r.Attempts };
            })
            .OrderByDescending(r => r.best.HasValue).ThenByDescending(r => r.best).ThenBy(r => r.name).ToList();
            var total = await _db.GroupMembers.CountAsync(m => m.GroupId == id);
            return Ok(new { rows, sharing = members.Count(m => m.ShareResults), total, iShare = members.Any(m => m.StudentId == Me && m.ShareResults) });
        }

        // ---------------- Discussion ----------------

        [HttpGet("{id:guid}/posts")]
        public async Task<IActionResult> Posts(Guid id, [FromQuery] DateTime? before)
        {
            var g = await MyGroupAsync(id);
            if (g == null) return NotFound();
            var q = _db.GroupPosts.AsNoTracking().Where(p => p.GroupId == id);
            if (before.HasValue) q = q.Where(p => p.CreatedAt < before.Value.ToUniversalTime());
            var rows = await q.OrderByDescending(p => p.CreatedAt).Take(50)
                .Select(p => new { p.Id, p.AuthorId, p.Author.Name, p.Author.FirstName, p.Text, p.CreatedAt, p.Hidden, reported = p.Reports.Any(r => r.ReporterId == Me) }).ToListAsync();
            var owner = g.OwnerId == Me;
            return Ok(rows.Select(p => new
            {
                id = p.Id, author = GroupRules.PublicName(p.Name, p.FirstName), isMe = p.AuthorId == Me, isOwner = p.AuthorId == g.OwnerId,
                text = p.Hidden ? null : p.Text, hidden = p.Hidden, createdAt = p.CreatedAt, reported = p.reported,
                canDelete = p.AuthorId == Me || owner,
            }));
        }

        public class PostDto { public string Text { get; set; } = ""; }

        [HttpPost("{id:guid}/posts")]
        public async Task<IActionResult> Post(Guid id, PostDto dto)
        {
            var g = await MyGroupAsync(id);
            if (g == null) return NotFound();
            if (!g.PostsEnabled) return BadRequest("La discussion est désactivée dans ce groupe.");
            var me = await _db.GroupMembers.AsNoTracking().FirstAsync(m => m.GroupId == id && m.StudentId == Me);
            if (me.Muted) return StatusCode(403, "Le créateur du groupe t'a retiré la parole.");
            var text = Clean(dto?.Text, GroupRules.MaxPostLength + 1);
            if (text == null) return BadRequest("Écris un message.");
            if (text.Length > GroupRules.MaxPostLength) return BadRequest($"Un message fait {GroupRules.MaxPostLength} caractères au plus.");
            var since = DateTime.UtcNow - GroupRules.PostWindow;
            if (await _db.GroupPosts.CountAsync(p => p.AuthorId == Me && p.CreatedAt >= since) >= GroupRules.PostsPerWindow)
                return StatusCode(429, "Tu écris trop vite : patiente quelques minutes.");
            var p = new GroupPost { GroupId = id, AuthorId = Me, Text = text };
            _db.GroupPosts.Add(p);
            await _db.SaveChangesAsync();
            return Ok(new { id = p.Id });
        }

        [HttpDelete("{id:guid}/posts/{postId:guid}")]
        public async Task<IActionResult> DeletePost(Guid id, Guid postId)
        {
            var g = await MyGroupAsync(id);
            if (g == null) return NotFound();
            var n = await _db.GroupPosts.Where(p => p.Id == postId && p.GroupId == id && (p.AuthorId == Me || g.OwnerId == Me)).ExecuteDeleteAsync();
            return n == 0 ? NotFound() : Ok(new { message = "Message supprimé." });
        }

        public class ReportDto { public string? Reason { get; set; } }

        [HttpPost("{id:guid}/posts/{postId:guid}/report")]
        public async Task<IActionResult> Report(Guid id, Guid postId, ReportDto dto)
        {
            if (await MyGroupAsync(id) == null) return NotFound();
            var p = await _db.GroupPosts.FirstOrDefaultAsync(x => x.Id == postId && x.GroupId == id);
            if (p == null) return NotFound();
            if (p.AuthorId == Me) return BadRequest("Tu ne peux pas signaler ton propre message : supprime-le.");
            if (await _db.GroupReports.AnyAsync(r => r.PostId == postId && r.ReporterId == Me)) return Ok(new { message = "Déjà signalé." });
            _db.GroupReports.Add(new GroupReport { PostId = postId, ReporterId = Me, Reason = Clean(dto?.Reason, 200) });
            await _db.SaveChangesAsync();
            var open = await _db.GroupReports.CountAsync(r => r.PostId == postId && r.ResolvedAt == null);
            if (open >= GroupRules.AutoHideReports && !p.Hidden) { p.Hidden = true; await _db.SaveChangesAsync(); }
            return Ok(new { message = "Merci : le message a été signalé à l'administrateur." });
        }
    }
}
