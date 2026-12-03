using ElearningAPI.Helpers;
using ElearningAPI.Models.Exams;
using ElearningAPI.Models.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>Gestion des examens blancs (BEPC, Probatoire, BAC…) : épreuves par matière et coefficients.</summary>
    [ApiController]
    [Route("api/admin/exams")]
    [Authorize(Roles = "Admin")]
    public class ExamsAdminController : ControllerBase
    {
        private const int MaxParts = 15;
        private readonly AppDbContext _db;
        public ExamsAdminController(AppDbContext db) => _db = db;

        public class PartDto
        {
            public Guid QuizId { get; set; }
            public float Coefficient { get; set; } = 1;
        }

        public class ExamDto
        {
            public string Title { get; set; } = "";
            public string? Description { get; set; }
            /// <summary>0 BEPC, 1 Probatoire, 2 Baccalauréat, 3 Autre.</summary>
            public int ExamType { get; set; }
            public Guid LevelId { get; set; }
            public Guid? SerieId { get; set; }
            public float PassMark { get; set; } = 10;
            /// <summary>Examens GCE : matières à réussir (par défaut 4 en O Level, 2 en A Level).</summary>
            public int? MinPasses { get; set; }
            public bool IsActive { get; set; } = true;
            public List<PartDto> Parts { get; set; } = new();
        }

        public class ImportPartDto
        {
            /// <summary>Titre d'un quiz existant de la classe.</summary>
            public string Quiz { get; set; } = "";
            public float Coefficient { get; set; } = 1;
        }

        public class ImportExamDto
        {
            public string Title { get; set; } = "";
            public string? Description { get; set; }
            public int ExamType { get; set; }
            public string Level { get; set; } = "";
            public string? Serie { get; set; }
            public float PassMark { get; set; } = 10;
            public int? MinPasses { get; set; }
            public List<ImportPartDto> Parts { get; set; } = new();
        }

        private async Task<string?> ValidateAsync(ExamDto dto, Guid? existingId)
        {
            var title = dto.Title?.Trim() ?? "";
            if (title.Length == 0) return "Le titre est obligatoire.";
            if (title.Length > 150) return "Le titre est trop long (150 caractères maximum).";
            if ((dto.Description?.Trim().Length ?? 0) > 500) return "La description est trop longue (500 caractères maximum).";
            if (!Enum.IsDefined(typeof(ExamType), dto.ExamType)) return "Type d'examen inconnu.";
            if (dto.PassMark is < 0 or > 20) return "La barre d'admission doit être comprise entre 0 et 20.";
            var levelSystem = await _db.Levels.Where(l => l.Id == dto.LevelId).Select(l => l.System).FirstOrDefaultAsync();
            if (levelSystem == null) return "Classe introuvable.";
            var type = (ExamType)dto.ExamType;
            if (ExamRules.IsGce(type) && levelSystem != Level.SystemEn) return "Un examen GCE doit porter sur une classe du système anglophone.";
            if (!ExamRules.IsGce(type) && type != ExamType.Autre && levelSystem == Level.SystemEn) return "Pour une classe anglophone, choisis GCE Ordinary Level, GCE Advanced Level ou Autre.";
            if (ExamRules.IsGce(type) && dto.MinPasses is < 1 or > MaxParts) return $"Le nombre de matières à réussir doit être compris entre 1 et {MaxParts}.";
            if (ExamRules.IsGce(type) && (dto.MinPasses ?? ExamRules.DefaultMinPasses(type)) > dto.Parts.Count) return "Le nombre de matières à réussir dépasse le nombre d'épreuves.";
            var serieError = await SerieRules.CheckContentAsync(_db, dto.SerieId, dto.LevelId);
            if (serieError != null) return serieError;
            var lower = title.ToLower();
            if (await _db.MockExams.AnyAsync(e => e.Id != existingId && e.LevelId == dto.LevelId && e.SerieId == dto.SerieId && e.Title.ToLower() == lower))
                return "Un examen de ce nom existe déjà pour cette classe et cette série.";
            return await ValidatePartsAsync(dto.Parts.Select(p => (p.QuizId, p.Coefficient)).ToList(), dto.LevelId, dto.SerieId);
        }

        private async Task<string?> ValidatePartsAsync(List<(Guid QuizId, float Coefficient)> parts, Guid levelId, Guid? serieId)
        {
            if (parts.Count == 0) return "Ajoutez au moins une épreuve.";
            if (parts.Count > MaxParts) return $"Un examen compte au plus {MaxParts} épreuves.";
            if (parts.Any(p => !(p.Coefficient > 0 && p.Coefficient <= 20))) return "Chaque coefficient doit être compris entre 0 (exclu) et 20.";
            if (parts.Select(p => p.QuizId).Distinct().Count() != parts.Count) return "Un quiz ne peut figurer qu'une fois dans l'examen.";
            var ids = parts.Select(p => p.QuizId).ToList();
            var quizzes = await _db.Quizzes.AsNoTracking().Where(q => ids.Contains(q.Id)).Select(q => new { q.Id, q.Title, q.LevelId, q.SerieId, q.SubjectId, SubjectName = q.Subject.Name }).ToListAsync();
            if (quizzes.Count != ids.Count) return "Quiz introuvable.";
            var wrongLevel = quizzes.FirstOrDefault(q => q.LevelId != levelId);
            if (wrongLevel != null) return $"Le quiz « {wrongLevel.Title} » n'est pas de la classe de l'examen.";
            if (serieId != null)
            {
                var wrongSerie = quizzes.FirstOrDefault(q => q.SerieId != null && q.SerieId != serieId);
                if (wrongSerie != null) return $"Le quiz « {wrongSerie.Title} » est réservé à une autre série.";
            }
            var dup = quizzes.GroupBy(q => q.SubjectId).FirstOrDefault(g => g.Count() > 1);
            if (dup != null) return $"Une seule épreuve par matière : « {dup.First().SubjectName} » apparaît deux fois.";
            return null;
        }

        private static object Row(MockExam e) => new
        {
            e.Id, e.Title, e.Description,
            examType = (int)e.ExamType, examTypeLabel = ExamRules.TypeLabel(e.ExamType),
            e.LevelId, e.SerieId, e.PassMark, e.MinPasses, scheme = ExamRules.IsGce(e.ExamType) ? "gce" : "average", e.IsActive, e.CreatedAt,
        };

        [HttpGet]
        public async Task<IActionResult> List([FromQuery] Guid? levelId)
        {
            var query = _db.MockExams.AsNoTracking().AsQueryable();
            if (levelId.HasValue) query = query.Where(e => e.LevelId == levelId.Value);
            var items = await query
                .OrderBy(e => e.Level.Order).ThenBy(e => e.ExamType).ThenBy(e => e.Title)
                .Select(e => new
                {
                    e.Id, e.Title, e.Description, examType = (int)e.ExamType, e.LevelId, levelName = e.Level.Name,
                    e.SerieId, serieName = e.Serie != null ? e.Serie.Name : null, e.PassMark, e.IsActive, e.CreatedAt,
                    partsCount = e.Parts.Count, totalCoefficient = e.Parts.Sum(p => p.Coefficient),
                    attemptsCount = _db.MockExamAttempts.Count(a => a.MockExamId == e.Id),
                })
                .ToListAsync();
            return Ok(items.Select(x => new
            {
                x.Id, x.Title, x.Description, x.examType, examTypeLabel = ExamRules.TypeLabel((ExamType)x.examType),
                x.LevelId, x.levelName, x.SerieId, x.serieName, x.PassMark, x.IsActive, x.CreatedAt,
                x.partsCount, x.totalCoefficient, x.attemptsCount,
            }));
        }

        [HttpGet("{id:guid}")]
        public async Task<IActionResult> Get(Guid id)
        {
            var exam = await _db.MockExams.AsNoTracking().Include(e => e.Parts).FirstOrDefaultAsync(e => e.Id == id);
            if (exam == null) return NotFound("Examen introuvable.");
            return Ok(new
            {
                exam.Id, exam.Title, exam.Description, examType = (int)exam.ExamType,
                exam.LevelId, exam.SerieId, exam.PassMark, exam.IsActive,
                parts = exam.Parts.OrderBy(p => p.Order).Select(p => new { p.QuizId, p.Coefficient }),
                attemptsCount = await _db.MockExamAttempts.CountAsync(a => a.MockExamId == id),
            });
        }

        [HttpPost]
        public async Task<IActionResult> Create(ExamDto dto)
        {
            var error = await ValidateAsync(dto, null);
            if (error != null) return BadRequest(error);

            var exam = new MockExam
            {
                Title = dto.Title.Trim(),
                Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
                ExamType = (ExamType)dto.ExamType,
                LevelId = dto.LevelId,
                SerieId = dto.SerieId,
                PassMark = dto.PassMark,
                MinPasses = dto.MinPasses ?? ExamRules.DefaultMinPasses((ExamType)dto.ExamType),
                IsActive = dto.IsActive,
            };
            _db.MockExams.Add(exam);
            AddParts(exam, dto.Parts);
            await _db.SaveChangesAsync();
            return Ok(Row(exam));
        }

        private void AddParts(MockExam exam, List<PartDto> parts)
        {
            var gce = ExamRules.IsGce(exam.ExamType); // GCE : pas de coefficients, toutes les matières comptent pour 1
            for (var i = 0; i < parts.Count; i++)
            {
                // Ajout explicite (clé déjà générée : sinon EF prendrait la ligne pour une ligne existante).
                var part = new MockExamPart { MockExamId = exam.Id, QuizId = parts[i].QuizId, Coefficient = gce ? 1 : parts[i].Coefficient, Order = i + 1 };
                _db.MockExamParts.Add(part);
            }
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, ExamDto dto)
        {
            var exam = await _db.MockExams.Include(e => e.Parts).FirstOrDefaultAsync(e => e.Id == id);
            if (exam == null) return NotFound("Examen introuvable.");
            var error = await ValidateAsync(dto, id);
            if (error != null) return BadRequest(error);

            var hasAttempts = await _db.MockExamAttempts.AnyAsync(a => a.MockExamId == id);
            var sameQuizzes = exam.Parts.Select(p => p.QuizId).OrderBy(x => x).SequenceEqual(dto.Parts.Select(p => p.QuizId).OrderBy(x => x));
            if (hasAttempts && (!sameQuizzes || exam.LevelId != dto.LevelId))
                return BadRequest("Des compositions existent : changez seulement les coefficients, ou désactivez cet examen et créez-en un nouveau.");

            exam.Title = dto.Title.Trim();
            exam.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
            exam.ExamType = (ExamType)dto.ExamType;
            exam.LevelId = dto.LevelId;
            exam.SerieId = dto.SerieId;
            exam.PassMark = dto.PassMark;
            exam.MinPasses = dto.MinPasses ?? ExamRules.DefaultMinPasses(exam.ExamType);
            exam.IsActive = dto.IsActive;

            if (sameQuizzes)
            {
                for (var i = 0; i < dto.Parts.Count; i++)
                {
                    var part = exam.Parts.First(p => p.QuizId == dto.Parts[i].QuizId);
                    part.Coefficient = ExamRules.IsGce(exam.ExamType) ? 1 : dto.Parts[i].Coefficient;
                    part.Order = i + 1;
                }
            }
            else
            {
                // Retrait puis ajout en deux temps : l'index unique (examen, quiz) ne tolère pas un ordre incertain.
                _db.MockExamParts.RemoveRange(exam.Parts);
                await _db.SaveChangesAsync();
                AddParts(exam, dto.Parts);
            }
            await _db.SaveChangesAsync();
            return Ok(Row(exam));
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var exam = await _db.MockExams.FirstOrDefaultAsync(e => e.Id == id);
            if (exam == null) return NotFound("Examen introuvable.");
            // Compositions et notes partent avec l'examen (les scores des quiz restent).
            await _db.MockExamAttempts.Where(a => a.MockExamId == id).ExecuteDeleteAsync();
            _db.MockExams.Remove(exam);
            await _db.SaveChangesAsync();
            return NoContent();
        }

        /// <summary>
        /// Import idempotent (classe, série et quiz désignés par leur nom/titre) :
        /// un examen déjà présent (même classe, série et titre) n'est jamais modifié.
        /// </summary>
        [HttpPost("import")]
        public async Task<IActionResult> Import(List<ImportExamDto> exams)
        {
            static string Key(string s) => s.Trim().ToLowerInvariant();
            var levels = (await _db.Levels.ToListAsync()).GroupBy(l => Key(l.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var series = (await _db.Series.ToListAsync()).ToDictionary(s => (s.LevelId, Key(s.Name)), s => s.Id);
            var known = (await _db.MockExams.ToListAsync()).Select(e => (e.LevelId, e.SerieId, Key(e.Title))).ToHashSet();
            var quizzes = (await _db.Quizzes.ToListAsync()).GroupBy(q => (q.LevelId, Key(q.Title))).ToDictionary(g => g.Key, g => g.First().Id);

            int created = 0;
            var skipped = new List<string>();
            foreach (var dto in exams ?? new())
            {
                var label = $"{dto.Title} ({dto.Level})";
                if (!levels.TryGetValue(Key(dto.Level), out var levelId)) { skipped.Add($"{label} : filière introuvable"); continue; }
                Guid? serieId = null;
                if (!string.IsNullOrWhiteSpace(dto.Serie))
                {
                    if (!series.TryGetValue((levelId, Key(dto.Serie)), out var sid)) { skipped.Add($"{label} : série introuvable"); continue; }
                    serieId = sid;
                }
                if (known.Contains((levelId, serieId, Key(dto.Title)))) continue;

                var parts = new List<PartDto>();
                var missing = dto.Parts.FirstOrDefault(p => !quizzes.TryGetValue((levelId, Key(p.Quiz)), out _));
                if (missing != null) { skipped.Add($"{label} : quiz introuvable « {missing.Quiz} »"); continue; }
                parts.AddRange(dto.Parts.Select(p => new PartDto { QuizId = quizzes[(levelId, Key(p.Quiz))], Coefficient = p.Coefficient }));

                var examDto = new ExamDto { Title = dto.Title, Description = dto.Description, ExamType = dto.ExamType, LevelId = levelId, SerieId = serieId, PassMark = dto.PassMark, MinPasses = dto.MinPasses, Parts = parts };
                var error = await ValidateAsync(examDto, null);
                if (error != null) { skipped.Add($"{label} : {error}"); continue; }

                var exam = new MockExam
                {
                    Title = dto.Title.Trim(), Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
                    ExamType = (ExamType)dto.ExamType, LevelId = levelId, SerieId = serieId, PassMark = dto.PassMark,
                    MinPasses = dto.MinPasses ?? ExamRules.DefaultMinPasses((ExamType)dto.ExamType),
                };
                _db.MockExams.Add(exam);
                AddParts(exam, parts);
                await _db.SaveChangesAsync();
                known.Add((levelId, serieId, Key(dto.Title)));
                created++;
            }
            return Ok(new { created, skipped = skipped.Count, skippedExams = skipped });
        }
    }
}
