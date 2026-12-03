using ElearningAPI.Models;
using ElearningAPI.Models.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>Séries d'une classe (A4, C, D…).</summary>
    [ApiController]
    [Route("api/admin/series")]
    [Authorize(Roles = "Admin")]
    public class SeriesAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        public SeriesAdminController(AppDbContext db) => _db = db;

        public class SerieDto
        {
            public string Name { get; set; } = "";
            public string? Description { get; set; }
            public int? Order { get; set; }
            public Guid LevelId { get; set; }
        }

        public class ImportSerieDto
        {
            public string Level { get; set; } = "";
            public string Name { get; set; } = "";
            public string? Description { get; set; }
            public int? Order { get; set; }
        }

        private static string? Validate(SerieDto dto)
        {
            var name = dto.Name?.Trim() ?? "";
            if (name.Length == 0) return "Le nom de la série est obligatoire.";
            if (name.Length > 50) return "Le nom de la série est limité à 50 caractères.";
            if ((dto.Description?.Trim().Length ?? 0) > 300) return "La description est limitée à 300 caractères.";
            return null;
        }

        private static object View(Serie s, int students, int contents) => new
        {
            s.Id, s.Name, s.Description, s.Order, s.LevelId, studentsCount = students, contentsCount = contents
        };

        [HttpGet]
        public async Task<IActionResult> List([FromQuery] Guid? levelId)
        {
            var query = _db.Series.AsNoTracking().AsQueryable();
            if (levelId.HasValue) query = query.Where(s => s.LevelId == levelId.Value);
            var items = await query
                .OrderBy(s => s.Level.Order).ThenBy(s => s.Order).ThenBy(s => s.Name)
                .Select(s => new
                {
                    s.Id, s.Name, s.Description, s.Order, s.LevelId, levelName = s.Level.Name,
                    studentsCount = _db.Students.Count(x => x.SerieId == s.Id),
                    contentsCount = _db.Quizzes.Count(x => x.SerieId == s.Id)
                        + _db.Epreuves.Count(x => x.SerieId == s.Id)
                        + _db.Chapters.Count(x => x.SerieId == s.Id)
                })
                .ToListAsync();
            return Ok(items);
        }

        [HttpPost]
        public async Task<IActionResult> Create(SerieDto dto)
        {
            var error = Validate(dto);
            if (error != null) return BadRequest(error);
            if (!await _db.Levels.AnyAsync(l => l.Id == dto.LevelId)) return BadRequest("Classe introuvable.");
            var name = dto.Name.Trim();
            if (await _db.Series.AnyAsync(s => s.LevelId == dto.LevelId && s.Name.ToLower() == name.ToLower()))
                return BadRequest("Cette classe a déjà une série de ce nom.");

            var next = (await _db.Series.Where(s => s.LevelId == dto.LevelId).Select(s => (int?)s.Order).MaxAsync() ?? 0) + 1;
            var serie = new Serie { Name = name, Description = Clean(dto.Description), Order = dto.Order ?? next, LevelId = dto.LevelId };
            _db.Series.Add(serie);
            await _db.SaveChangesAsync();
            return Ok(View(serie, 0, 0));
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, SerieDto dto)
        {
            var serie = await _db.Series.FirstOrDefaultAsync(s => s.Id == id);
            if (serie == null) return NotFound("Série introuvable.");
            var error = Validate(dto);
            if (error != null) return BadRequest(error);
            var name = dto.Name.Trim();
            if (await _db.Series.AnyAsync(s => s.Id != id && s.LevelId == serie.LevelId && s.Name.ToLower() == name.ToLower()))
                return BadRequest("Cette classe a déjà une série de ce nom.");

            // La classe d'une série ne change pas (ses contenus et ses élèves en dépendent).
            serie.Name = name;
            serie.Description = Clean(dto.Description);
            if (dto.Order.HasValue) serie.Order = dto.Order.Value;
            await _db.SaveChangesAsync();
            return Ok(View(serie, 0, 0));
        }

        /// <summary>Supprime la série : ses contenus deviennent communs à la classe, ses élèves devront la rechoisir.</summary>
        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var serie = await _db.Series.FirstOrDefaultAsync(s => s.Id == id);
            if (serie == null) return NotFound("Série introuvable.");
            await DetachAsync(id);
            _db.Series.Remove(serie);
            await _db.SaveChangesAsync();
            return NoContent();
        }

        internal static async Task DetachSeriesOfLevelAsync(AppDbContext db, Guid levelId)
        {
            var ids = await db.Series.Where(s => s.LevelId == levelId).Select(s => s.Id).ToListAsync();
            foreach (var id in ids) await DetachAsync(db, id);
        }

        private Task DetachAsync(Guid id) => DetachAsync(_db, id);

        private static async Task DetachAsync(AppDbContext db, Guid id)
        {
            await db.Quizzes.Where(x => x.SerieId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SerieId, (Guid?)null));
            await db.Epreuves.Where(x => x.SerieId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SerieId, (Guid?)null));
            await db.Chapters.Where(x => x.SerieId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SerieId, (Guid?)null));
            await db.MockExams.Where(x => x.SerieId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SerieId, (Guid?)null));
            await db.Students.Where(x => x.SerieId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SerieId, (Guid?)null));
        }

        /// <summary>Import idempotent (classe désignée par son nom) : une série existante n'est jamais modifiée.</summary>
        [HttpPost("import")]
        public async Task<IActionResult> Import(List<ImportSerieDto> series)
        {
            static string Key(string s) => s.Trim().ToLowerInvariant();
            var levels = (await _db.Levels.ToListAsync()).GroupBy(l => Key(l.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var known = (await _db.Series.ToListAsync()).Select(s => (s.LevelId, Key(s.Name))).ToHashSet();
            int created = 0;
            var skipped = new List<string>();
            foreach (var dto in series ?? new())
            {
                var label = $"{dto.Name} ({dto.Level})";
                if (string.IsNullOrWhiteSpace(dto.Name) || dto.Name.Trim().Length > 50) { skipped.Add($"{label} : nom invalide"); continue; }
                if (!levels.TryGetValue(Key(dto.Level), out var levelId)) { skipped.Add($"{label} : filière introuvable"); continue; }
                if (!known.Add((levelId, Key(dto.Name)))) continue;
                var next = (known.Count(k => k.LevelId == levelId));
                _db.Series.Add(new Serie { Name = dto.Name.Trim(), Description = Clean(dto.Description), Order = dto.Order ?? next, LevelId = levelId });
                created++;
            }
            await _db.SaveChangesAsync();
            return Ok(new { created, skipped = skipped.Count, skippedSeries = skipped });
        }

        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
