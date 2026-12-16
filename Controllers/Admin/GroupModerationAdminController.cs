using ElearningAPI.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>Modération des groupes d'étude : messages signalés par les membres.</summary>
    [ApiController]
    [Route("api/admin/group-reports")]
    [Authorize(Roles = "Admin")]
    public class GroupModerationAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        public GroupModerationAdminController(AppDbContext db) { _db = db; }

        /// <summary>Messages ayant au moins un signalement non traité, les plus signalés d'abord.</summary>
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var rows = await _db.GroupPosts.AsNoTracking().Where(p => p.Reports.Any(r => r.ResolvedAt == null))
                .Select(p => new
                {
                    postId = p.Id, groupId = p.GroupId, groupName = p.Group.Name, text = p.Text, hidden = p.Hidden, createdAt = p.CreatedAt,
                    authorId = p.AuthorId, authorName = p.Author.Name, authorFirst = p.Author.FirstName,
                    reports = p.Reports.Where(r => r.ResolvedAt == null).Count(),
                    reasons = p.Reports.Where(r => r.ResolvedAt == null && r.Reason != null).Select(r => r.Reason).Take(5).ToList(),
                    lastReportAt = p.Reports.Where(r => r.ResolvedAt == null).Max(r => r.CreatedAt),
                }).ToListAsync();
            return Ok(rows.OrderByDescending(r => r.reports).ThenByDescending(r => r.lastReportAt)
                .Select(r => new { r.postId, r.groupId, r.groupName, r.text, r.hidden, r.createdAt, r.authorId, authorName = ClassRules.DisplayName(r.authorName, r.authorFirst), r.reports, r.reasons }));
        }

        /// <summary>Supprime le message signalé.</summary>
        [HttpDelete("{postId:guid}")]
        public async Task<IActionResult> DeletePost(Guid postId)
        {
            var n = await _db.GroupPosts.Where(p => p.Id == postId).ExecuteDeleteAsync();
            return n == 0 ? NotFound() : Ok(new { message = "Message supprimé." });
        }

        /// <summary>Le signalement est jugé infondé : le message est réaffiché et les signalements sont clos.</summary>
        [HttpPost("{postId:guid}/dismiss")]
        public async Task<IActionResult> Dismiss(Guid postId)
        {
            var p = await _db.GroupPosts.FirstOrDefaultAsync(x => x.Id == postId);
            if (p == null) return NotFound();
            p.Hidden = false;
            await _db.GroupReports.Where(r => r.PostId == postId && r.ResolvedAt == null).ExecuteUpdateAsync(s => s.SetProperty(r => r.ResolvedAt, DateTime.UtcNow));
            await _db.SaveChangesAsync();
            return Ok(new { message = "Signalements classés." });
        }

        /// <summary>Dissout un groupe (cas grave).</summary>
        [HttpDelete("groups/{groupId:guid}")]
        public async Task<IActionResult> DeleteGroup(Guid groupId)
        {
            var n = await _db.StudyGroups.Where(g => g.Id == groupId).ExecuteDeleteAsync();
            return n == 0 ? NotFound() : Ok(new { message = "Groupe supprimé." });
        }
    }
}
