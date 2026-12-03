using ElearningAPI.Models.School;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/subjects")]
    public class SubjectsPublicController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly ElearningAPI.Services.AccessService _access;

        public SubjectsPublicController(AppDbContext db, ElearningAPI.Services.AccessService access)
        {
            _db = db;
            _access = access;
        }

        // GET /api/subjects
        [HttpGet]
        public async Task<IActionResult> GetSubjects()
        {
            var query = _db.Subjects.AsQueryable();
            // Un élève dont la série déclare ses matières ne voit que celles-là (matières différentes selon la série).
            var viewer = await _access.GetViewerAsync(HttpContext);
            var serieId = viewer.Student?.SerieId;
            if (serieId != null && await _db.SerieSubjects.AnyAsync(x => x.SerieId == serieId))
                query = query.Where(s => _db.SerieSubjects.Any(x => x.SerieId == serieId && x.SubjectId == s.Id));
            return Ok(await query.ToListAsync());
        }

        // GET /api/subjects/{id}
        [HttpGet("{id}")]
        public async Task<IActionResult> GetSubject(Guid id)
        {
            var subject = await _db.Subjects.FindAsync(id);
            if (subject == null)
                return NotFound("Subject not found");

            return Ok(subject);
        }
    }
}
