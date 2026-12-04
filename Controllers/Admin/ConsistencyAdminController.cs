using ElearningAPI.Models.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>
    /// Contrôle de cohérence des données : matières sans sous-système, corrigés sans sujet, contenus qui
    /// contredisent leur classe ou leur série, élèves sans classe ou avec une série d'une autre classe.
    /// </summary>
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("api/admin/consistency")]
    public class ConsistencyAdminController : ControllerBase
    {
        private readonly AppDbContext _db;
        public ConsistencyAdminController(AppDbContext db) => _db = db;

        // Sous-système(s) où une matière a du contenu (chapitres, quiz, épreuves).
        private async Task<Dictionary<Guid, HashSet<string>>> SubjectSystemsAsync()
        {
            var levels = await _db.Levels.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.System);
            var pairs = (await _db.Chapters.AsNoTracking().Select(c => new { c.SubjectId, c.LevelId }).ToListAsync())
                .Concat(await _db.Quizzes.AsNoTracking().Select(c => new { c.SubjectId, c.LevelId }).ToListAsync())
                .Concat(await _db.Epreuves.AsNoTracking().Select(c => new { c.SubjectId, c.LevelId }).ToListAsync());
            var map = new Dictionary<Guid, HashSet<string>>();
            foreach (var p in pairs)
            {
                if (!levels.TryGetValue(p.LevelId, out var sys)) continue;
                if (!map.TryGetValue(p.SubjectId, out var set)) map[p.SubjectId] = set = new HashSet<string>();
                set.Add(sys);
            }
            return map;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            var systems = await SubjectSystemsAsync();
            var subjects = await _db.Subjects.AsNoTracking().ToListAsync();

            // 1. Matières « communes » dont tout le contenu est d'un seul sous-système.
            var toClassify = subjects
                .Where(s => s.System == "" && systems.TryGetValue(s.Id, out var set) && set.Count == 1)
                .Select(s => new { s.Id, s.Name, suggested = systems[s.Id].First() })
                .OrderBy(s => s.Name).ToList();

            // 2. Corrigés sans sujet + candidats ; sujets sans corrigé.
            var epreuves = await _db.Epreuves.AsNoTracking()
                .Select(e => new { e.Id, e.Title, e.IsCorrected, e.SujetId, e.SubjectId, e.LevelId, e.SerieId, e.Year }).ToListAsync();
            var linkedSujets = epreuves.Where(e => e.IsCorrected && e.SujetId != null).Select(e => e.SujetId!.Value).ToHashSet();
            var freeSujets = epreuves.Where(e => !e.IsCorrected && !linkedSujets.Contains(e.Id)).ToList();
            var orphanCorriges = epreuves.Where(e => e.IsCorrected && e.SujetId == null)
                .Select(c => new
                {
                    c.Id, c.Title,
                    candidates = freeSujets
                        .Where(s => s.SubjectId == c.SubjectId && s.LevelId == c.LevelId && s.Year == c.Year)
                        .OrderByDescending(s => s.SerieId == c.SerieId)
                        .Select(s => new { s.Id, s.Title }).Take(5).ToList()
                }).ToList();
            var sujetsWithoutCorrige = freeSujets.Count;

            // 3. Contenus dont la matière appartient à l'autre sous-système que leur classe.
            var levels = await _db.Levels.AsNoTracking().ToDictionaryAsync(l => l.Id, l => new { l.Name, l.System });
            var subj = subjects.ToDictionary(s => s.Id);
            var mismatch = new List<object>();
            void Check(string kind, Guid id, string title, Guid subjectId, Guid levelId)
            {
                if (subj.TryGetValue(subjectId, out var s) && s.System != "" && levels.TryGetValue(levelId, out var l) && l.System != s.System)
                    mismatch.Add(new { kind, id, title, subject = s.Name, level = l.Name });
            }
            foreach (var q in await _db.Quizzes.AsNoTracking().Select(x => new { x.Id, x.Title, x.SubjectId, x.LevelId }).ToListAsync()) Check("quiz", q.Id, q.Title, q.SubjectId, q.LevelId);
            foreach (var e in epreuves) Check("epreuve", e.Id, e.Title, e.SubjectId, e.LevelId);
            foreach (var c in await _db.Chapters.AsNoTracking().Select(x => new { x.Id, x.Name, x.SubjectId, x.LevelId }).ToListAsync()) Check("chapitre", c.Id, c.Name, c.SubjectId, c.LevelId);

            // 4. Contenus d'une série dont la matière n'est pas déclarée par cette série.
            var declared = (await _db.SerieSubjects.AsNoTracking().ToListAsync()).GroupBy(x => x.SerieId).ToDictionary(g => g.Key, g => g.Select(x => x.SubjectId).ToHashSet());
            var serieNames = await _db.Series.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name);
            var outside = new List<object>();
            void CheckSerie(string kind, Guid id, string title, Guid subjectId, Guid? serieId)
            {
                if (serieId != null && declared.TryGetValue(serieId.Value, out var set) && !set.Contains(subjectId))
                    outside.Add(new { kind, id, title, subject = subj.TryGetValue(subjectId, out var s) ? s.Name : "?", serie = serieNames.GetValueOrDefault(serieId.Value) });
            }
            foreach (var q in await _db.Quizzes.AsNoTracking().Select(x => new { x.Id, x.Title, x.SubjectId, x.SerieId }).ToListAsync()) CheckSerie("quiz", q.Id, q.Title, q.SubjectId, q.SerieId);
            foreach (var e in epreuves) CheckSerie("epreuve", e.Id, e.Title, e.SubjectId, e.SerieId);
            foreach (var c in await _db.Chapters.AsNoTracking().Select(x => new { x.Id, x.Name, x.SubjectId, x.SerieId }).ToListAsync()) CheckSerie("chapitre", c.Id, c.Name, c.SubjectId, c.SerieId);

            // 5. Élèves.
            var seriesLevel = await _db.Series.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.LevelId);
            var students = await _db.Students.AsNoTracking().Where(s => s.Role == "Student")
                .Select(s => new { s.Id, s.LevelId, s.SerieId }).ToListAsync();
            var withoutClass = students.Count(s => s.LevelId == null);
            var wrongSerie = students.Count(s => s.SerieId != null && (s.LevelId == null || !seriesLevel.TryGetValue(s.SerieId.Value, out var lv) || lv != s.LevelId));
            var levelsWithSeries = seriesLevel.Values.ToHashSet();
            var missingSerie = students.Count(s => s.LevelId != null && s.SerieId == null && levelsWithSeries.Contains(s.LevelId.Value));

            return Ok(new
            {
                subjectsToClassify = toClassify,
                orphanCorriges,
                sujetsWithoutCorrige,
                systemMismatch = mismatch,
                outsideSerie = outside,
                students = new { withoutClass, wrongSerie, missingSerie },
                total = toClassify.Count + orphanCorriges.Count + mismatch.Count + outside.Count + withoutClass + wrongSerie + missingSerie
            });
        }

        public class ClassifyDto { public List<Guid>? Ids { get; set; } }

        // Applique le sous-système suggéré (celui où se trouve tout le contenu) aux matières choisies, ou à toutes.
        [HttpPost("classify-subjects")]
        public async Task<IActionResult> Classify([FromBody] ClassifyDto dto)
        {
            var systems = await SubjectSystemsAsync();
            var q = _db.Subjects.Where(s => s.System == "");
            if (dto.Ids is { Count: > 0 }) q = q.Where(s => dto.Ids.Contains(s.Id));
            var n = 0;
            foreach (var s in await q.ToListAsync())
                if (systems.TryGetValue(s.Id, out var set) && set.Count == 1) { s.System = set.First(); n++; }
            await _db.SaveChangesAsync();
            return Ok(new { updated = n });
        }

        public class LinkDto { public Guid CorrigeId { get; set; } public Guid SujetId { get; set; } }

        [HttpPost("link-corrige")]
        public async Task<IActionResult> Link([FromBody] LinkDto dto)
        {
            var corrige = await _db.Epreuves.FirstOrDefaultAsync(e => e.Id == dto.CorrigeId && e.IsCorrected);
            var sujet = await _db.Epreuves.AsNoTracking().FirstOrDefaultAsync(e => e.Id == dto.SujetId && !e.IsCorrected);
            if (corrige == null || sujet == null) return BadRequest("Corrigé ou sujet introuvable.");
            if (sujet.SubjectId != corrige.SubjectId || sujet.LevelId != corrige.LevelId) return BadRequest("Le sujet doit être de la même matière et de la même classe.");
            if (await _db.Epreuves.AnyAsync(e => e.SujetId == sujet.Id && e.Id != corrige.Id)) return BadRequest("Ce sujet a déjà un corrigé.");
            corrige.SujetId = sujet.Id;
            await _db.SaveChangesAsync();
            return Ok();
        }

        // Élèves : retire la série qui n'appartient pas à leur classe (l'élève la choisira à nouveau).
        [HttpPost("fix-student-series")]
        public async Task<IActionResult> FixStudentSeries()
        {
            var seriesLevel = await _db.Series.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.LevelId);
            var n = 0;
            foreach (var s in await _db.Students.Where(s => s.SerieId != null).ToListAsync())
                if (s.LevelId == null || !seriesLevel.TryGetValue(s.SerieId!.Value, out var lv) || lv != s.LevelId) { s.SerieId = null; n++; }
            await _db.SaveChangesAsync();
            return Ok(new { updated = n });
        }
    }
}
