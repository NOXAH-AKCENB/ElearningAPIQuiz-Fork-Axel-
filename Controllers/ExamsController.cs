using ElearningAPI.Helpers;
using ElearningAPI.Models.Exams;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>Examens blancs côté élève : liste, détail, composition et résultat.</summary>
    [ApiController]
    [Route("api/exams")]
    public class ExamsController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly AccessService _access;

        private readonly BadgeService _badges;

        public ExamsController(AppDbContext db, AccessService access, BadgeService badges)
        {
            _badges = badges;
            _db = db;
            _access = access;
        }

        private Guid? StudentId() =>
            User.Identity?.IsAuthenticated == true && User.IsInRole("Student") ? User.GetUserId() : null;

        // GET /api/exams?levelId=
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] Guid? levelId)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var query = _db.MockExams.AsNoTracking().Where(e => e.IsActive && e.Parts.Any());
            var visible = _access.VisibleLevels(viewer);
            if (visible != null) query = query.Where(e => visible.Contains(e.LevelId));
            query = _access.VisibleToSerie(query, viewer);
            if (levelId.HasValue) query = query.Where(e => e.LevelId == levelId.Value);

            var exams = await query
                .OrderBy(e => e.Level.Order).ThenBy(e => e.ExamType).ThenBy(e => e.Title)
                .Select(e => new
                {
                    Exam = e,
                    Parts = e.Parts.Count,
                    Minutes = e.Parts.Sum(p => p.Quiz.DurationMinutes),
                    Coefficient = e.Parts.Sum(p => p.Coefficient),
                    LevelName = e.Level.Name,
                    SerieName = e.Serie != null ? e.Serie.Name : null,
                })
                .ToListAsync();

            var bests = new Dictionary<Guid, object>();
            if (viewer.Student != null)
            {
                var ids = exams.Select(x => x.Exam.Id).ToList();
                var attempts = await _db.MockExamAttempts.AsNoTracking()
                    .Where(a => a.StudentId == viewer.Student.Id && ids.Contains(a.MockExamId) && a.FinishedAt != null)
                    .Select(a => new { a.MockExamId, a.Average20, a.Passes, a.FinishedAt })
                    .ToListAsync();
                foreach (var g in attempts.GroupBy(a => a.MockExamId))
                {
                    var best = g.OrderByDescending(a => a.Average20).First();
                    bests[g.Key] = new { average20 = best.Average20, passes = g.Max(a => a.Passes), attempts = g.Count() };
                }
            }

            return Ok(exams.Select(x => new
            {
                x.Exam.Id, x.Exam.Title, x.Exam.Description,
                examType = (int)x.Exam.ExamType, examTypeLabel = ExamRules.TypeLabel(x.Exam.ExamType),
                x.Exam.LevelId, levelName = x.LevelName, x.Exam.SerieId, serieName = x.SerieName,
                scheme = ExamRules.IsGce(x.Exam.ExamType) ? "gce" : "average", x.Exam.MinPasses,
                x.Exam.PassMark, partsCount = x.Parts, totalMinutes = x.Minutes, totalCoefficient = x.Coefficient,
                best = bests.GetValueOrDefault(x.Exam.Id),
            }));
        }

        private async Task<(MockExam? Exam, IActionResult? Error)> LoadVisibleAsync(Guid id, AccessService.Viewer viewer)
        {
            var exam = await _db.MockExams.AsNoTracking()
                .Include(e => e.Level).Include(e => e.Serie)
                .Include(e => e.Parts).ThenInclude(p => p.Quiz).ThenInclude(q => q.Subject)
                .Include(e => e.Parts).ThenInclude(p => p.Quiz).ThenInclude(q => q.Questions)
                .FirstOrDefaultAsync(e => e.Id == id && (e.IsActive || viewer.IsAdmin));
            if (exam == null) return (null, NotFound("Examen introuvable."));
            var visible = _access.VisibleLevels(viewer);
            if ((visible != null && !visible.Contains(exam.LevelId)) || !_access.CanSeeSerie(viewer, exam.LevelId, exam.SerieId))
                return (null, StatusCode(StatusCodes.Status403Forbidden, new { code = AccessService.CodeFiliereLocked, message = "Cet examen appartient à une autre filière." }));
            return (exam, null);
        }

        private static IEnumerable<object> PartsView(MockExam exam) => exam.Parts
            .OrderBy(p => p.Order).ThenBy(p => p.Quiz.Subject.Name)
            .Select(p => new
            {
                partId = p.Id, quizId = p.QuizId, quizTitle = p.Quiz.Title,
                subjectId = p.Quiz.SubjectId, subjectName = p.Quiz.Subject.Name,
                coefficient = p.Coefficient, durationMinutes = p.Quiz.DurationMinutes,
                questionsCount = p.Quiz.Questions.Count,
            });

        // GET /api/exams/{id}
        [HttpGet("{id:guid}")]
        public async Task<IActionResult> Get(Guid id)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var (exam, error) = await LoadVisibleAsync(id, viewer);
            if (exam == null) return error!;

            object[] attempts = Array.Empty<object>();
            if (viewer.Student != null)
            {
                var rows = await _db.MockExamAttempts.AsNoTracking()
                    .Where(a => a.StudentId == viewer.Student.Id && a.MockExamId == id)
                    .OrderByDescending(a => a.StartedAt)
                    .Select(a => new { a.Id, a.StartedAt, a.FinishedAt, a.Average20, a.Passes, done = a.Results.Count })
                    .Take(10).ToListAsync();
                attempts = rows.Select(a => (object)new
                {
                    a.Id, a.StartedAt, a.FinishedAt, a.Average20, partsDone = a.done,
                    a.Passes,
                    passed = ExamRules.IsGce(exam.ExamType) ? a.Passes != null && a.Passes >= exam.MinPasses : a.Average20 != null && a.Average20 >= exam.PassMark,
                }).ToArray();
            }

            return Ok(new
            {
                exam.Id, exam.Title, exam.Description,
                examType = (int)exam.ExamType, examTypeLabel = ExamRules.TypeLabel(exam.ExamType),
                exam.LevelId, levelName = exam.Level.Name, exam.SerieId, serieName = exam.Serie?.Name,
                scheme = ExamRules.IsGce(exam.ExamType) ? "gce" : "average", exam.MinPasses,
                exam.PassMark,
                totalMinutes = exam.Parts.Sum(p => p.Quiz.DurationMinutes),
                totalCoefficient = exam.Parts.Sum(p => p.Coefficient),
                parts = PartsView(exam),
                attempts,
            });
        }

        // POST /api/exams/{id}/start : ouvre une composition (élèves connectés).
        [HttpPost("{id:guid}/start")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Start(Guid id)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var (exam, error) = await LoadVisibleAsync(id, viewer);
            if (exam == null) return error!;
            if (!exam.IsActive || exam.Parts.Count == 0) return BadRequest("Cet examen n'est pas disponible.");

            // Une seule composition en cours à la fois : on reprend la plus récente.
            var open = await _db.MockExamAttempts
                .Where(a => a.StudentId == viewer.Student!.Id && a.MockExamId == id && a.FinishedAt == null)
                .OrderByDescending(a => a.StartedAt).FirstOrDefaultAsync();
            if (open != null) return Ok(new { attemptId = open.Id, resumed = true });

            var attempt = new MockExamAttempt { StudentId = viewer.Student!.Id, MockExamId = id };
            _db.MockExamAttempts.Add(attempt);
            await _db.SaveChangesAsync();
            return Ok(new { attemptId = attempt.Id, resumed = false });
        }

        // GET /api/exams/attempts/{attemptId}
        [HttpGet("attempts/{attemptId:guid}")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Attempt(Guid attemptId)
        {
            var studentId = StudentId()!.Value;
            var attempt = await _db.MockExamAttempts.AsNoTracking().Include(a => a.Results)
                .FirstOrDefaultAsync(a => a.Id == attemptId && a.StudentId == studentId);
            if (attempt == null) return NotFound("Composition introuvable.");
            return Ok(await AttemptViewAsync(attempt));
        }

        // POST /api/exams/attempts/{attemptId}/finish : rend la copie (les matières non composées comptent 0).
        [HttpPost("attempts/{attemptId:guid}/finish")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Finish(Guid attemptId)
        {
            var studentId = StudentId()!.Value;
            var attempt = await _db.MockExamAttempts.Include(a => a.Results)
                .FirstOrDefaultAsync(a => a.Id == attemptId && a.StudentId == studentId);
            if (attempt == null) return NotFound("Composition introuvable.");
            if (attempt.FinishedAt == null)
            {
                await ExamAttempts.FinalizeAsync(_db, attempt);
                await _db.SaveChangesAsync();
            }
            await _badges.EvaluateAsync(studentId); // débloque « Candidat » / « Admis ! » (visibles dans la page Badges)
            return Ok(await AttemptViewAsync(attempt));
        }

        private async Task<object> AttemptViewAsync(MockExamAttempt attempt)
        {
            var exam = await _db.MockExams.AsNoTracking().Include(e => e.Level).Include(e => e.Serie)
                .Include(e => e.Parts).ThenInclude(p => p.Quiz).ThenInclude(q => q.Subject)
                .Include(e => e.Parts).ThenInclude(p => p.Quiz).ThenInclude(q => q.Questions)
                .FirstAsync(e => e.Id == attempt.MockExamId);
            var results = attempt.Results.ToDictionary(r => r.PartId);
            var gce = ExamRules.IsGce(exam.ExamType);
            var advanced = ExamRules.IsAdvanced(exam.ExamType);
            var parts = exam.Parts.OrderBy(p => p.Order).ThenBy(p => p.Quiz.Subject.Name).Select(p => new
            {
                partId = p.Id, quizId = p.QuizId, quizTitle = p.Quiz.Title,
                grade = gce && results.TryGetValue(p.Id, out var rg) ? ExamRules.GceGrade(rg.Score20 * 5, advanced) : null,
                subjectName = p.Quiz.Subject.Name, coefficient = p.Coefficient,
                durationMinutes = p.Quiz.DurationMinutes, questionsCount = p.Quiz.Questions.Count,
                done = results.ContainsKey(p.Id),
                score20 = results.TryGetValue(p.Id, out var r) ? (float?)r.Score20 : null,
                scoreId = results.TryGetValue(p.Id, out var r2) ? (Guid?)r2.ScoreId : null,
            }).ToList();

            var finished = attempt.FinishedAt != null;
            // Moyenne : définitive une fois l'examen rendu ; sinon provisoire (matières restantes = 0).
            var average = attempt.Average20 ?? ExamRules.Average20(exam.Parts.Select(p => (p.Coefficient, results.TryGetValue(p.Id, out var rr) ? (float?)rr.Score20 : null)));
            return new
            {
                attemptId = attempt.Id, examId = exam.Id, exam.Title, examTypeLabel = ExamRules.TypeLabel(exam.ExamType),
                levelName = exam.Level.Name, serieName = exam.Serie?.Name, exam.PassMark,
                attempt.StartedAt, attempt.FinishedAt, finished,
                average20 = average, provisional = !finished,
                scheme = gce ? "gce" : "average",
                passes = gce ? (attempt.Passes ?? ExamRules.CountPasses(exam.ExamType, results.Values.Select(v => v.Score20))) : (int?)null,
                exam.MinPasses,
                passed = finished && (gce ? (attempt.Passes ?? 0) >= exam.MinPasses : average >= exam.PassMark),
                mention = finished && !gce ? ExamRules.Mention(average, exam.PassMark) : null,
                partsDone = results.Count, partsCount = exam.Parts.Count,
                totalCoefficient = exam.Parts.Sum(p => p.Coefficient),
                parts,
            };
        }
    }

    /// <summary>Enregistrement des notes d'une composition (utilisé aussi par la fin d'un quiz).</summary>
    public static class ExamAttempts
    {
        /// <summary>Calcule la moyenne et clôt la composition.</summary>
        public static async Task FinalizeAsync(AppDbContext db, MockExamAttempt attempt)
        {
            var parts = await db.MockExamParts.AsNoTracking().Where(p => p.MockExamId == attempt.MockExamId).ToListAsync();
            var byPart = attempt.Results.ToDictionary(r => r.PartId);
            attempt.Average20 = ExamRules.Average20(parts.Select(p => (p.Coefficient, byPart.TryGetValue(p.Id, out var r) ? (float?)r.Score20 : null)));
            var type = await db.MockExams.AsNoTracking().Where(e => e.Id == attempt.MockExamId).Select(e => e.ExamType).FirstAsync();
            if (ExamRules.IsGce(type)) attempt.Passes = ExamRules.CountPasses(type, attempt.Results.Select(r => r.Score20));
            attempt.FinishedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Rattache le score d'un quiz à une composition en cours : la matière est notée sur 20 ;
        /// quand toutes les matières sont rendues, la composition est clôturée. Renvoie la note, ou null
        /// si le quiz ne correspond pas (composition d'un autre élève, déjà rendue, matière déjà notée…).
        /// </summary>
        public static async Task<float?> RecordAsync(AppDbContext db, Guid studentId, Guid attemptId, Guid quizId, Guid scoreId, float percent)
        {
            var attempt = await db.MockExamAttempts.Include(a => a.Results)
                .FirstOrDefaultAsync(a => a.Id == attemptId && a.StudentId == studentId && a.FinishedAt == null);
            if (attempt == null) return null;
            var part = await db.MockExamParts.FirstOrDefaultAsync(p => p.MockExamId == attempt.MockExamId && p.QuizId == quizId);
            if (part == null || attempt.Results.Any(r => r.PartId == part.Id)) return null;

            var score20 = ExamRules.Score20(percent);
            var result = new MockExamPartResult { AttemptId = attempt.Id, PartId = part.Id, ScoreId = scoreId, Score20 = score20 };
            // Ajout explicite (clé déjà générée : sinon EF le prendrait pour une ligne existante).
            db.MockExamPartResults.Add(result);
            if (!attempt.Results.Contains(result)) attempt.Results.Add(result);

            var total = await db.MockExamParts.CountAsync(p => p.MockExamId == attempt.MockExamId);
            if (attempt.Results.Count >= total) await FinalizeAsync(db, attempt);
            return score20;
        }
    }
}
