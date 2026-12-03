using ElearningAPI.DTOs.School;
using ElearningAPI.Helpers;
using ElearningAPI.Models;
using ElearningAPI.Models.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    [ApiController]
    [Route("api/admin/levels")]
    [Authorize(Roles = "Admin")]
    public class LevelsAdminController : ControllerBase
    {
        private readonly AppDbContext _db;

        public LevelsAdminController(AppDbContext db)
        {
            _db = db;
        }

        // CREATE
        [HttpPost]
        public async Task<IActionResult> CreateLevel(CreateLevelDto dto)
        {
            var level = new Level
            {
                Id = Guid.NewGuid(),
                Name = dto.Name,
                Description = dto.Description,
                Order = dto.Order,
                System = dto.System == Level.SystemEn ? Level.SystemEn : Level.SystemFr,
            };

            _db.Levels.Add(level);
            await _db.SaveChangesAsync();

            return Ok(level);
        }

        //// GET ALL
        //[HttpGet]

        //[AllowAnonymous]
        //public async Task<IActionResult> GetLevels()
        //{
        //    var levels = await _db.Levels
        //        .OrderBy(l => l.Order)
        //        .ToListAsync();

        //    return Ok(levels);
        //}

        //// GET ONE
        //[HttpGet("{id}")]

        //[AllowAnonymous]
        //public async Task<IActionResult> GetLevel(Guid id)
        //{
        //    var level = await _db.Levels.FindAsync(id);
        //    if (level == null)
        //        return NotFound("Level not found.");

        //    return Ok(level);
        //}

        // UPDATE
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateLevel(Guid id, UpdateLevelDto dto)
        {
            var level = await _db.Levels.FindAsync(id);
            if (level == null)
                return NotFound("Level not found.");

            level.Name = dto.Name;
            level.Description = dto.Description;
            level.Order = dto.Order;
            if (!string.IsNullOrEmpty(dto.System)) level.System = dto.System == Level.SystemEn ? Level.SystemEn : Level.SystemFr;

            await _db.SaveChangesAsync();
            return Ok(level);
        }

        // DELETE
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteLevel(Guid id)
        {
            var level = await _db.Levels.FindAsync(id);
            if (level == null)
                return NotFound("Level not found.");

            // Les chapitres (et leurs fiches) de ce niveau partent avec lui.
            _db.Chapters.RemoveRange(await _db.Chapters.Where(c => c.LevelId == id).ToListAsync());
            // Séries : leurs contenus et leurs élèves sont détachés avant leur suppression avec la classe.
            await ExamRules.RemoveExamsOfLevelAsync(_db, id);
            await SeriesAdminController.DetachSeriesOfLevelAsync(_db, id);
            // Offres établissement : la classe disparaît de leur périmètre et les abonnements offerts pour cette classe sont retirés.
            await _db.InstitutionLevels.Where(l => l.LevelId == id).ExecuteDeleteAsync();
            await _db.Subscriptions.Where(s => s.LevelId == id && s.InstitutionId != null).ExecuteDeleteAsync();
            _db.Levels.Remove(level);
            await _db.SaveChangesAsync();

            return Ok("Level deleted.");
        }
    }
}
