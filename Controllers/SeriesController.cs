using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/series")]
    public class SeriesController : ControllerBase
    {
        private readonly AppDbContext _db;
        public SeriesController(AppDbContext db) => _db = db;

        // GET /api/series?levelId=
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] Guid? levelId)
        {
            var query = _db.Series.AsNoTracking().AsQueryable();
            if (levelId.HasValue) query = query.Where(s => s.LevelId == levelId.Value);
            return Ok(await query.OrderBy(s => s.Level.Order).ThenBy(s => s.Order).ThenBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, s.Description, s.Order, s.LevelId })
                .ToListAsync());
        }
    }
}
