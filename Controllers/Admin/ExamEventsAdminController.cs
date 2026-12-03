using ElearningAPI.Models.Engagement;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>Dates d'examens officiels (BEPC, Probatoire, Bac…) pour le compte à rebours des élèves.</summary>
    [ApiController]
    [Route("api/admin/exam-events")]
    [Authorize(Roles = "Admin")]
    public class ExamEventsAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        public ExamEventsAdminController(AppDbContext db) => _db = db;

        public class ExamEventDto
        {
            public string Name { get; set; } = "";
            public DateTime Date { get; set; }
            public Guid? LevelId { get; set; }
        }

        [HttpGet]
        public async Task<IActionResult> List() => Ok(await _db.ExamEvents.AsNoTracking().OrderBy(e => e.Date)
            .Select(e => new { e.Id, e.Name, date = e.Date.ToString("yyyy-MM-dd"), e.LevelId, levelName = e.Level != null ? e.Level.Name : null }).ToListAsync());

        private async Task<string?> Validate(ExamEventDto d)
        {
            if (string.IsNullOrWhiteSpace(d.Name) || d.Name.Length > 150) return "Nom requis (150 caractères max).";
            if (d.LevelId != null && !await _db.Levels.AnyAsync(l => l.Id == d.LevelId)) return "Classe introuvable.";
            return null;
        }

        [HttpPost]
        public async Task<IActionResult> Create(ExamEventDto d)
        {
            if (await Validate(d) is { } err) return BadRequest(err);
            var e = new ExamEvent { Name = d.Name.Trim(), Date = d.Date.Date, LevelId = d.LevelId };
            _db.ExamEvents.Add(e);
            await _db.SaveChangesAsync();
            return Ok(new { e.Id });
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, ExamEventDto d)
        {
            var e = await _db.ExamEvents.FindAsync(id);
            if (e == null) return NotFound();
            if (await Validate(d) is { } err) return BadRequest(err);
            e.Name = d.Name.Trim(); e.Date = d.Date.Date; e.LevelId = d.LevelId;
            await _db.SaveChangesAsync();
            return NoContent();
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            await _db.ExamEvents.Where(e => e.Id == id).ExecuteDeleteAsync();
            return NoContent();
        }
    }
}
