using ElearningAPI.Helpers;
using ElearningAPI.Models.School;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    /// <summary>Progression d'un élève sur un chapitre : questions dont la dernière réponse est juste.</summary>
    public class ChapterProgressDto
    {
        public int TotalQuestions { get; set; }
        public int AttemptedQuestions { get; set; }
        public int MasteredQuestions { get; set; }
        /// <summary>Questions maîtrisées / total (0 à 100).</summary>
        public int Percent => TotalQuestions == 0 ? 0 : (int)Math.Round(MasteredQuestions * 100.0 / TotalQuestions);
    }

    public class ChapterItemDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
        public int Order { get; set; }
        public Guid SubjectId { get; set; }
        public string SubjectName { get; set; } = default!;
        public Guid LevelId { get; set; }
        public string LevelName { get; set; } = default!;
        public Guid? SerieId { get; set; }
        public string? SerieName { get; set; }
        public int LessonsCount { get; set; }
        public int QuizzesCount { get; set; }
        public int QuestionsCount { get; set; }
        /// <summary>Absent pour les invités et les administrateurs.</summary>
        public ChapterProgressDto? Progress { get; set; }
    }

    public class LessonSummaryDto
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = default!;
        public int Order { get; set; }
    }

    /// <summary>Chapitres du programme et fiches de cours, côté élève.</summary>
    [ApiController]
    public class ChaptersController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly AccessService _access;
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;

        public ChaptersController(AppDbContext db, AccessService access, IConfiguration config, IWebHostEnvironment env)
        {
            _db = db;
            _access = access;
            _config = config;
            _env = env;
        }

        private object LockedError() => new { code = AccessService.CodeFiliereLocked, message = "Ce contenu appartient à une autre filière." };

        // GET /api/chapters?levelId=&subjectId=
        // Seuls les chapitres qui ont une fiche publiée ou un quiz actif sont listés.
        [HttpGet("api/chapters")]
        public async Task<IActionResult> List([FromQuery] Guid? levelId, [FromQuery] Guid? subjectId)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var visible = _access.VisibleLevels(viewer);

            var query = _db.Chapters.AsNoTracking().AsQueryable();
            if (visible != null) query = query.Where(c => visible.Contains(c.LevelId));
            query = _access.VisibleToSerie(query, viewer);
            if (levelId.HasValue) query = query.Where(c => c.LevelId == levelId.Value);
            if (subjectId.HasValue) query = query.Where(c => c.SubjectId == subjectId.Value);

            var items = await query
                .Select(c => new ChapterItemDto
                {
                    Id = c.Id,
                    Name = c.Name,
                    Description = c.Description,
                    Order = c.Order,
                    SubjectId = c.SubjectId,
                    SubjectName = c.Subject.Name,
                    LevelId = c.LevelId,
                    LevelName = c.Level.Name,
                    SerieId = c.SerieId,
                    SerieName = c.Serie != null ? c.Serie.Name : null,
                    LessonsCount = c.Lessons.Count(l => l.IsPublished),
                    QuizzesCount = _db.Quizzes.Count(q => q.ChapterId == c.Id && q.IsActive),
                    QuestionsCount = _db.Questions.Count(q => q.Quiz.ChapterId == c.Id && q.Quiz.IsActive),
                })
                .Where(c => c.LessonsCount > 0 || c.QuizzesCount > 0)
                .OrderBy(c => c.LevelName).ThenBy(c => c.SubjectName).ThenBy(c => c.Order).ThenBy(c => c.Name)
                .ToListAsync();

            if (viewer.Student != null)
            {
                var progress = await ProgressAsync(viewer.Student.Id, items.Select(i => i.Id));
                foreach (var item in items)
                    item.Progress = progress.GetValueOrDefault(item.Id) ?? new ChapterProgressDto { TotalQuestions = item.QuestionsCount };
            }
            return Ok(items);
        }

        // GET /api/chapters/{id} : chapitre, fiches publiées et quiz actifs.
        [HttpGet("api/chapters/{id:guid}")]
        public async Task<IActionResult> Get(Guid id)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var chapter = await _db.Chapters.AsNoTracking()
                .Where(c => c.Id == id)
                .Select(c => new
                {
                    c.Id, c.Name, c.Description, c.Order, c.SubjectId, c.LevelId, c.SerieId,
                    SerieName = c.Serie != null ? c.Serie.Name : null,
                    SubjectName = c.Subject.Name, LevelName = c.Level.Name,
                })
                .FirstOrDefaultAsync();
            if (chapter == null) return NotFound("Chapitre introuvable.");

            var visible = _access.VisibleLevels(viewer);
            if ((visible != null && !visible.Contains(chapter.LevelId)) || !_access.CanSeeSerie(viewer, chapter.LevelId, chapter.SerieId))
                return StatusCode(StatusCodes.Status403Forbidden, LockedError());

            var lessons = await _db.Lessons.AsNoTracking()
                .Where(l => l.ChapterId == id && l.IsPublished)
                .OrderBy(l => l.Order).ThenBy(l => l.Title)
                .Select(l => new LessonSummaryDto { Id = l.Id, Title = l.Title, Order = l.Order })
                .ToListAsync();

            var quizzes = await _db.Quizzes.AsNoTracking()
                .Where(q => q.ChapterId == id && q.IsActive)
                .OrderBy(q => q.Title.ToLower())
                .Select(q => new QuizCatalogItem
                {
                    Id = q.Id, Title = q.Title, DurationMinutes = q.DurationMinutes, QuestionsCount = q.Questions.Count,
                    ChapterId = q.ChapterId, ChapterName = q.Chapter!.Name,
                    SubjectId = q.SubjectId, SubjectName = q.Subject.Name,
                    LevelId = q.LevelId, LevelName = q.Level.Name, CreatedAt = q.CreatedAt,
                })
                .ToListAsync();

            ChapterProgressDto? progress = null;
            if (viewer.Student != null)
            {
                var all = await ProgressAsync(viewer.Student.Id, new[] { id });
                progress = all.GetValueOrDefault(id) ?? new ChapterProgressDto { TotalQuestions = quizzes.Sum(q => q.QuestionsCount) };
            }

            return Ok(new
            {
                chapter.Id, chapter.Name, chapter.Description, chapter.Order,
                chapter.SubjectId, chapter.SubjectName, chapter.LevelId, chapter.LevelName, chapter.SerieId, chapter.SerieName,
                lessons, quizzes, progress,
                course = await CourseRules.LoadAsync(_db, id, viewer.Student?.Id),
            });
        }

        // GET /api/lessons/{id} : fiche complète, avec les autres fiches du chapitre pour naviguer.
        [HttpGet("api/lessons/{id:guid}")]
        public async Task<IActionResult> GetLesson(Guid id)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var lesson = await _db.Lessons.AsNoTracking()
                .Where(l => l.Id == id && (l.IsPublished || viewer.IsAdmin))
                .Select(l => new
                {
                    l.Id, l.Title, l.Content, l.Order, l.IsPublished, l.UpdatedAt,
                    ChapterId = l.ChapterId, ChapterName = l.Chapter.Name,
                    SubjectId = l.Chapter.SubjectId, SubjectName = l.Chapter.Subject.Name,
                    LevelId = l.Chapter.LevelId, LevelName = l.Chapter.Level.Name,
                    SerieId = l.Chapter.SerieId,
                })
                .FirstOrDefaultAsync();
            if (lesson == null) return NotFound("Fiche introuvable.");

            var visible = _access.VisibleLevels(viewer);
            if ((visible != null && !visible.Contains(lesson.LevelId)) || !_access.CanSeeSerie(viewer, lesson.LevelId, lesson.SerieId))
                return StatusCode(StatusCodes.Status403Forbidden, LockedError());

            if (viewer.Student != null && await CourseRules.IsLockedAsync(_db, viewer.Student.Id, id, null))
                return StatusCode(StatusCodes.Status403Forbidden, new { code = "ACTIVITY_LOCKED", message = "Termine d'abord les étapes précédentes du cours.", chapterId = lesson.ChapterId });

            var siblings = await _db.Lessons.AsNoTracking()
                .Where(l => l.ChapterId == lesson.ChapterId && l.IsPublished)
                .OrderBy(l => l.Order).ThenBy(l => l.Title)
                .Select(l => new LessonSummaryDto { Id = l.Id, Title = l.Title, Order = l.Order })
                .ToListAsync();

            if (viewer.Student != null)
            {
                _db.ContentViews.Add(new ElearningAPI.Models.Institutions.ContentView { Type = ElearningAPI.Models.Institutions.ContentView.TypeLesson, ItemId = id, UserId = viewer.Student.Id });
                await _db.SaveChangesAsync();
            }

            var media = (await _db.LessonMedia.AsNoTracking()
                .Where(m => m.LessonId == id)
                .OrderBy(m => m.Order).ThenBy(m => m.CreatedAt)
                .ToListAsync())
                .Select(m => new
                {
                    m.Id, m.Kind, m.Title, m.SizeBytes,
                    url = m.Kind == LessonMedia.Link ? m.EmbedUrl : MediaLinks.Create(m.Id, _config),
                }).ToList();

            var course = await CourseRules.LoadAsync(_db, lesson.ChapterId, viewer.Student?.Id);
            var completed = viewer.Student != null && await _db.LessonCompletions.AnyAsync(c => c.StudentId == viewer.Student.Id && c.LessonId == id);
            return Ok(new { lesson, siblings, media, course, completed });
        }

        // POST /api/lessons/{id}/complete : l'élève marque la fiche comme terminée ; renvoie l'état du cours.
        [HttpPost("api/lessons/{id:guid}/complete")]
        [Microsoft.AspNetCore.Authorization.Authorize(Roles = "Student")]
        public async Task<IActionResult> CompleteLesson(Guid id)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            if (viewer.Student == null) return Forbid();
            var lesson = await _db.Lessons.AsNoTracking().Where(l => l.Id == id && l.IsPublished)
                .Select(l => new { l.ChapterId, l.Chapter.LevelId, l.Chapter.SerieId }).FirstOrDefaultAsync();
            if (lesson == null) return NotFound("Fiche introuvable.");
            var visible = _access.VisibleLevels(viewer);
            if ((visible != null && !visible.Contains(lesson.LevelId)) || !_access.CanSeeSerie(viewer, lesson.LevelId, lesson.SerieId))
                return StatusCode(StatusCodes.Status403Forbidden, LockedError());
            if (await CourseRules.IsLockedAsync(_db, viewer.Student.Id, id, null))
                return StatusCode(StatusCodes.Status403Forbidden, new { code = "ACTIVITY_LOCKED", message = "Termine d'abord les étapes précédentes du cours." });
            if (!await _db.LessonCompletions.AnyAsync(c => c.StudentId == viewer.Student.Id && c.LessonId == id))
            {
                _db.LessonCompletions.Add(new LessonCompletion { StudentId = viewer.Student.Id, LessonId = id });
                try { await _db.SaveChangesAsync(); } catch (DbUpdateException) { _db.ChangeTracker.Clear(); }
            }
            return Ok(new { course = await CourseRules.LoadAsync(_db, lesson.ChapterId, viewer.Student.Id) });
        }

        // GET /api/lessons/media/{id}/file?exp=&sig= : média d'une fiche via lien signé (lecture seule, jamais en téléchargement).
        [HttpGet("api/lessons/media/{id:guid}/file")]
        public async Task<IActionResult> GetMediaFile(Guid id, [FromQuery] long exp, [FromQuery] string? sig)
        {
            if (!MediaLinks.Verify(id, exp, sig, _config)) return StatusCode(StatusCodes.Status403Forbidden, "Lien expiré ou invalide.");
            var m = await _db.LessonMedia.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (m?.FilePath == null) return NotFound("Fichier introuvable");
            var root = Path.GetFullPath(Path.Combine(_env.ContentRootPath, "Uploads"));
            var path = Path.GetFullPath(Path.Combine(_env.ContentRootPath, m.FilePath.TrimStart('/')));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar) || !System.IO.File.Exists(path)) return NotFound("Fichier introuvable");
            Response.Headers.CacheControl = "private, no-store";
            Response.Headers.ContentDisposition = "inline";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return PhysicalFile(path, m.ContentType ?? "application/octet-stream", enableRangeProcessing: true);
        }

        /// <summary>
        /// Pour chaque chapitre : questions des quiz actifs, questions déjà tentées et questions
        /// maîtrisées (dernière réponse juste), d'après les réponses enregistrées de l'élève.
        /// </summary>
        private async Task<Dictionary<Guid, ChapterProgressDto>> ProgressAsync(Guid studentId, IEnumerable<Guid> chapterIds)
        {
            var ids = chapterIds.Distinct().ToList();
            if (ids.Count == 0) return new();

            var totals = await _db.Questions.AsNoTracking()
                .Where(q => q.Quiz.IsActive && q.Quiz.ChapterId != null && ids.Contains(q.Quiz.ChapterId!.Value))
                .GroupBy(q => q.Quiz.ChapterId!.Value)
                .Select(g => new { ChapterId = g.Key, Count = g.Count() })
                .ToListAsync();

            var attempts = await (
                from a in _db.QuestionAttempts.AsNoTracking()
                where a.StudentId == studentId
                join q in _db.Questions on a.QuestionId equals q.Id
                where q.Quiz.IsActive && q.Quiz.ChapterId != null && ids.Contains(q.Quiz.ChapterId!.Value)
                select new { a.QuestionId, ChapterId = q.Quiz.ChapterId!.Value, a.IsCorrect, a.AnsweredAt }
            ).ToListAsync();

            var latest = attempts
                .GroupBy(a => a.QuestionId)
                .Select(g => g.OrderBy(a => a.AnsweredAt).Last())
                .GroupBy(a => a.ChapterId)
                .ToDictionary(g => g.Key, g => (Attempted: g.Count(), Mastered: g.Count(a => a.IsCorrect)));

            return totals.ToDictionary(t => t.ChapterId, t =>
            {
                var (attempted, mastered) = latest.GetValueOrDefault(t.ChapterId);
                return new ChapterProgressDto { TotalQuestions = t.Count, AttemptedQuestions = attempted, MasteredQuestions = mastered };
            });
        }
    }
}
