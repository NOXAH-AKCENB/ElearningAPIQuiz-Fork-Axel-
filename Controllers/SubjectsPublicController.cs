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
        public async Task<IActionResult> GetSubjects([FromQuery] string? system = null)
        {
            var query = await _access.VisibleSubjectsAsync(await _access.GetViewerAsync(HttpContext), system);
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
