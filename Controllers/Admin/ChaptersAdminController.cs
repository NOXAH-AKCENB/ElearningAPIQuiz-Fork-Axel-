using ElearningAPI.Helpers;
using ElearningAPI.Models.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers.Admin
{
    /// <summary>Gestion des chapitres du programme et de leurs fiches de cours.</summary>
    [ApiController]
    [Route("api/admin/chapters")]
    [Authorize(Roles = "Admin")]
    public class ChaptersAdminController : ControllerBase
    {
        private const int MaxLessonLength = 30_000;
        private readonly AppDbContext _db;
        private readonly IWebHostEnvironment _env;

        public ChaptersAdminController(AppDbContext db, IWebHostEnvironment env)
        {
            _db = db;
            _env = env;
        }

        public class ChapterDto
        {
            public string Name { get; set; } = "";
            public string? Description { get; set; }
            /// <summary>Position ; par défaut à la suite des chapitres existants.</summary>
            public int? Order { get; set; }
            public Guid SubjectId { get; set; }
            public Guid LevelId { get; set; }
            /// <summary>Facultatif : série de la classe (sans série, chapitre commun à la classe).</summary>
            public Guid? SerieId { get; set; }
        }

        public class LessonDto
        {
            public string Title { get; set; } = "";
            public string Content { get; set; } = "";
            public int? Order { get; set; }
            public bool IsPublished { get; set; } = true;
        }

        public class ReorderDto
        {
            public List<Guid> Ids { get; set; } = new();
        }

        // ----- Import (seed) -----

        public class ImportLessonDto
        {
            public string Title { get; set; } = "";
            public string Content { get; set; } = "";
            public int? Order { get; set; }
        }

        public class ImportChapterDto
        {
            public string Level { get; set; } = "";
            public string Subject { get; set; } = "";
            public string Name { get; set; } = "";
            public string? Description { get; set; }
            public int? Order { get; set; }
            /// <summary>Facultatif : nom d'une série existante de la classe.</summary>
            public string? Serie { get; set; }
            public List<ImportLessonDto> Lessons { get; set; } = new();
        }

        /// <summary>
        /// Import de chapitres et de fiches (niveau et matière désignés par leur nom). Idempotent :
        /// un chapitre ou une fiche déjà présents (même nom, même titre) ne sont jamais modifiés,
        /// ce qui préserve les corrections faites depuis l'administration.
        /// </summary>
        [HttpPost("import")]
        [RequestSizeLimit(5_000_000)]
        public async Task<IActionResult> Import(List<ImportChapterDto> chapters)
        {
            static string Key(string s) => s.Trim().ToLowerInvariant();
            var levels = (await _db.Levels.ToListAsync()).GroupBy(l => Key(l.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var subjects = (await _db.Subjects.ToListAsync()).GroupBy(x => Key(x.Name)).ToDictionary(g => g.Key, g => g.First().Id);
            var seriesByName = (await _db.Series.ToListAsync()).ToDictionary(s => (s.LevelId, Key(s.Name)), s => s.Id);
            var known = (await _db.Chapters.Include(c => c.Lessons).ToListAsync())
                .GroupBy(c => (c.LevelId, c.SubjectId, c.SerieId, Key(c.Name))).ToDictionary(g => g.Key, g => g.First());

            int createdChapters = 0, createdLessons = 0;
            var skipped = new List<string>();
            foreach (var dto in chapters ?? new())
            {
                var label = $"{dto.Name} ({dto.Level}, {dto.Subject})";
                if (string.IsNullOrWhiteSpace(dto.Name) || dto.Name.Trim().Length > 150) { skipped.Add($"{label} : nom invalide"); continue; }
                if (!levels.TryGetValue(Key(dto.Level), out var levelId)) { skipped.Add($"{label} : filière introuvable"); continue; }
                if (!subjects.TryGetValue(Key(dto.Subject), out var subjectId)) { skipped.Add($"{label} : matière introuvable"); continue; }
                Guid? serieId = null;
                if (!string.IsNullOrWhiteSpace(dto.Serie))
                {
                    if (!seriesByName.TryGetValue((levelId, Key(dto.Serie)), out var foundSerie)) { skipped.Add($"{label} : série introuvable"); continue; }
                    serieId = foundSerie;
                }
                var bad = dto.Lessons.Select((l, i) => (Error: ValidateLesson(new LessonDto { Title = l.Title, Content = l.Content, Order = l.Order }), Number: i + 1)).FirstOrDefault(x => x.Error != null);
                if (bad.Error != null) { skipped.Add($"{label} : fiche {bad.Number} invalide ({bad.Error})"); continue; }

                if (!known.TryGetValue((levelId, subjectId, serieId, Key(dto.Name)), out var chapter))
                {
                    var nextOrder = known.Values.Where(c => c.LevelId == levelId && c.SubjectId == subjectId).Select(c => c.Order).DefaultIfEmpty(0).Max() + 1;
                    chapter = new Chapter
                    {
                        Name = dto.Name.Trim(),
                        Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim()[..Math.Min(500, dto.Description.Trim().Length)],
                        Order = dto.Order ?? nextOrder,
                        LevelId = levelId,
                        SubjectId = subjectId,
                        SerieId = serieId,
                    };
                    _db.Chapters.Add(chapter);
                    known[(levelId, subjectId, serieId, Key(dto.Name))] = chapter;
                    createdChapters++;
                }

                foreach (var l in dto.Lessons)
                {
                    if (chapter.Lessons.Any(x => Key(x.Title) == Key(l.Title))) continue;
                    var nextLesson = chapter.Lessons.Select(x => x.Order).DefaultIfEmpty(0).Max() + 1;
                    // Ajout explicite au contexte : une fiche (clé déjà générée) ajoutée seulement via la
                    // collection d'un chapitre suivi serait prise pour une fiche existante (UPDATE à 0 ligne).
                    var lesson = new Lesson { ChapterId = chapter.Id, Title = l.Title.Trim(), Content = l.Content.Trim(), Order = l.Order ?? nextLesson, IsPublished = true };
                    _db.Lessons.Add(lesson);
                    chapter.Lessons.Add(lesson);
                    createdLessons++;
                }
            }
            await _db.SaveChangesAsync();
            return Ok(new { createdChapters, createdLessons, skipped = skipped.Count, skippedChapters = skipped });
        }

        // ----- Chapitres -----

        [HttpGet]
        public async Task<IActionResult> List([FromQuery] Guid? levelId, [FromQuery] Guid? subjectId)
        {
            var query = _db.Chapters.AsNoTracking().AsQueryable();
            if (levelId.HasValue) query = query.Where(c => c.LevelId == levelId.Value);
            if (subjectId.HasValue) query = query.Where(c => c.SubjectId == subjectId.Value);

            var items = await query
                .OrderBy(c => c.Level.Order).ThenBy(c => c.Subject.Name).ThenBy(c => c.Order).ThenBy(c => c.Name)
                .Select(c => new
                {
                    c.Id, c.Name, c.Description, c.Order, c.SubjectId, c.LevelId, c.SerieId,
                    SerieName = c.Serie != null ? c.Serie.Name : null,
                    SubjectName = c.Subject.Name, LevelName = c.Level.Name,
                    LessonsCount = c.Lessons.Count,
                    QuizzesCount = _db.Quizzes.Count(q => q.ChapterId == c.Id),
                })
                .ToListAsync();
            return Ok(items);
        }

        private async Task<string?> ValidateChapterAsync(ChapterDto dto, Guid? existingId)
        {
            var name = dto.Name?.Trim() ?? "";
            if (name.Length == 0) return "Le nom du chapitre est obligatoire.";
            if (name.Length > 150) return "Le nom du chapitre est trop long (150 caractères maximum).";
            if (dto.Description != null && dto.Description.Length > 500) return "La description est trop longue (500 caractères maximum).";
            if (dto.Order is < 0 or > 1000) return "Position invalide.";
            if (!await _db.Subjects.AnyAsync(s => s.Id == dto.SubjectId)) return "Matière introuvable.";
            if (!await _db.Levels.AnyAsync(l => l.Id == dto.LevelId)) return "Niveau introuvable.";
            var serieError = await SerieRules.CheckContentAsync(_db, dto.SerieId, dto.LevelId, dto.SubjectId);
            if (serieError != null) return serieError;
            var lower = name.ToLower();
            var duplicate = await _db.Chapters.AnyAsync(c =>
                c.LevelId == dto.LevelId && c.SubjectId == dto.SubjectId && c.SerieId == dto.SerieId && c.Name.ToLower() == lower && c.Id != existingId);
            return duplicate ? "Ce chapitre existe déjà pour cette matière, ce niveau et cette série." : null;
        }

        [HttpPost]
        public async Task<IActionResult> Create(ChapterDto dto)
        {
            var error = await ValidateChapterAsync(dto, null);
            if (error != null) return BadRequest(error);

            var next = (await _db.Chapters.Where(c => c.LevelId == dto.LevelId && c.SubjectId == dto.SubjectId)
                .Select(c => (int?)c.Order).MaxAsync() ?? 0) + 1;
            var chapter = new Chapter
            {
                Name = dto.Name.Trim(),
                Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
                Order = dto.Order ?? next,
                SubjectId = dto.SubjectId,
                LevelId = dto.LevelId,
                SerieId = dto.SerieId,
            };
            _db.Chapters.Add(chapter);
            await _db.SaveChangesAsync();
            return Ok(new { chapter.Id, chapter.Name, chapter.Order });
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, ChapterDto dto)
        {
            var chapter = await _db.Chapters.FirstOrDefaultAsync(c => c.Id == id);
            if (chapter == null) return NotFound("Chapitre introuvable.");
            var error = await ValidateChapterAsync(dto, id);
            if (error != null) return BadRequest(error);

            // Changer de matière ou de niveau est refusé tant que des quiz y sont rattachés.
            if ((chapter.SubjectId != dto.SubjectId || chapter.LevelId != dto.LevelId)
                && await _db.Quizzes.AnyAsync(q => q.ChapterId == id))
                return BadRequest("Des quiz sont rattachés à ce chapitre : détachez-les avant de changer sa matière ou son niveau.");

            chapter.Name = dto.Name.Trim();
            chapter.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
            chapter.Order = dto.Order ?? chapter.Order;
            chapter.SubjectId = dto.SubjectId;
            chapter.LevelId = dto.LevelId;
            chapter.SerieId = dto.SerieId;
            await _db.SaveChangesAsync();
            return Ok(new { message = "Chapitre modifié" });
        }

        /// <summary>Réordonne les chapitres d'une même matière et d'un même niveau (ordre = ordre de la liste).</summary>
        [HttpPost("reorder")]
        public async Task<IActionResult> Reorder(ReorderDto dto)
        {
            var ids = dto.Ids.Distinct().ToList();
            if (ids.Count == 0) return BadRequest("Liste vide.");
            var chapters = await _db.Chapters.Where(c => ids.Contains(c.Id)).ToListAsync();
            if (chapters.Count != ids.Count) return BadRequest("Chapitre introuvable.");
            if (chapters.Select(c => (c.LevelId, c.SubjectId)).Distinct().Count() != 1)
                return BadRequest("Les chapitres doivent être de la même matière et du même niveau.");
            for (var i = 0; i < ids.Count; i++) chapters.First(c => c.Id == ids[i]).Order = i + 1;
            await _db.SaveChangesAsync();
            return Ok(new { message = "Ordre enregistré" });
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var chapter = await _db.Chapters.FirstOrDefaultAsync(c => c.Id == id);
            if (chapter == null) return NotFound("Chapitre introuvable.");
            // Les fiches sont supprimées avec le chapitre ; les quiz restent, sans chapitre.
            DeleteFiles(await _db.LessonMedia.Where(m => m.Lesson.ChapterId == id).Select(m => m.FilePath).ToListAsync());
            _db.Chapters.Remove(chapter);
            await _db.SaveChangesAsync();
            return Ok(new { message = "Chapitre supprimé" });
        }

        // ----- Parcours du cours (étapes ordonnées, tests à seuil, déblocage progressif) -----

        /// <summary>Étapes actuelles + fiches et quiz du chapitre que l'on peut ajouter.</summary>
        [HttpGet("{chapterId:guid}/course")]
        public async Task<IActionResult> GetCourse(Guid chapterId)
        {
            var chapter = await _db.Chapters.AsNoTracking().Where(c => c.Id == chapterId).Select(c => new { c.Id, c.IsSequential }).FirstOrDefaultAsync();
            if (chapter == null) return NotFound("Chapitre introuvable.");
            var activities = await _db.ChapterActivities.AsNoTracking().Where(a => a.ChapterId == chapterId).OrderBy(a => a.Order)
                .Select(a => new
                {
                    a.Id, a.Kind, refId = a.LessonId ?? a.QuizId, a.Required, a.PassMark,
                    title = a.LessonId != null ? a.Lesson!.Title : a.Quiz!.Title,
                    published = a.LessonId != null ? a.Lesson!.IsPublished : a.Quiz!.IsActive,
                }).ToListAsync();
            var lessons = await _db.Lessons.AsNoTracking().Where(l => l.ChapterId == chapterId).OrderBy(l => l.Order).ThenBy(l => l.Title)
                .Select(l => new { l.Id, l.Title, published = l.IsPublished }).ToListAsync();
            var quizzes = await _db.Quizzes.AsNoTracking().Where(q => q.ChapterId == chapterId && q.OwnerTeacherId == null).OrderBy(q => q.Title.ToLower())
                .Select(q => new { q.Id, q.Title, published = q.IsActive, questionsCount = q.Questions.Count }).ToListAsync();
            return Ok(new { isSequential = chapter.IsSequential, activities, lessons, quizzes });
        }

        public class CourseItemDto { public string Kind { get; set; } = ""; public Guid RefId { get; set; } public bool Required { get; set; } = true; public int PassMark { get; set; } = CourseRules.DefaultPassMark; }
        public class CourseDto { public bool IsSequential { get; set; } public List<CourseItemDto> Activities { get; set; } = new(); }

        /// <summary>Remplace tout le parcours : l'ordre de la liste est l'ordre des étapes.</summary>
        [HttpPut("{chapterId:guid}/course")]
        public async Task<IActionResult> SaveCourse(Guid chapterId, CourseDto dto)
        {
            var chapter = await _db.Chapters.FirstOrDefaultAsync(c => c.Id == chapterId);
            if (chapter == null) return NotFound("Chapitre introuvable.");
            var items = dto.Activities ?? new();
            var error = CourseRules.Validate(items.Select(i => (i.Kind, i.PassMark)).ToList());
            if (error != null) return BadRequest(error);
            if (items.GroupBy(i => (i.Kind == ChapterActivity.KindLesson, i.RefId)).Any(g => g.Count() > 1)) return BadRequest("Une étape ne peut figurer qu'une fois dans le cours.");
            var lessonIds = items.Where(i => i.Kind == ChapterActivity.KindLesson).Select(i => i.RefId).ToList();
            var quizIds = items.Where(i => i.Kind != ChapterActivity.KindLesson).Select(i => i.RefId).ToList();
            if (await _db.Lessons.CountAsync(l => l.ChapterId == chapterId && lessonIds.Contains(l.Id)) != lessonIds.Count) return BadRequest("Une fiche n'appartient pas à ce chapitre.");
            if (await _db.Quizzes.CountAsync(q => q.ChapterId == chapterId && q.OwnerTeacherId == null && quizIds.Contains(q.Id)) != quizIds.Count)
                return BadRequest("Un quiz n'est pas rattaché à ce chapitre (rattache-le depuis la fiche du quiz).");

            await _db.ChapterActivities.Where(a => a.ChapterId == chapterId).ExecuteDeleteAsync();
            var order = 0;
            foreach (var i in items)
            {
                var isLesson = i.Kind == ChapterActivity.KindLesson;
                _db.ChapterActivities.Add(new ChapterActivity
                {
                    ChapterId = chapterId, Kind = i.Kind, LessonId = isLesson ? i.RefId : null, QuizId = isLesson ? null : i.RefId,
                    Order = ++order, Required = i.Required, PassMark = i.Kind == ChapterActivity.KindTest ? i.PassMark : CourseRules.DefaultPassMark,
                });
            }
            chapter.IsSequential = dto.IsSequential;
            await _db.SaveChangesAsync();
            return Ok(new { count = items.Count });
        }

        // ----- Fiches de cours -----

        [HttpGet("{chapterId:guid}/lessons")]
        public async Task<IActionResult> Lessons(Guid chapterId)
        {
            if (!await _db.Chapters.AnyAsync(c => c.Id == chapterId)) return NotFound("Chapitre introuvable.");
            var lessons = await _db.Lessons.AsNoTracking()
                .Where(l => l.ChapterId == chapterId)
                .OrderBy(l => l.Order).ThenBy(l => l.Title)
                .Select(l => new { l.Id, l.Title, l.Content, l.Order, l.IsPublished, l.UpdatedAt, media = l.Media.OrderBy(m => m.Order).ThenBy(m => m.CreatedAt).Select(m => new { m.Id, m.Kind, m.Title, m.SizeBytes, m.EmbedUrl }).ToList() })
                .ToListAsync();
            return Ok(lessons);
        }

        private static string? ValidateLesson(LessonDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Title)) return "Le titre de la fiche est obligatoire.";
            if (dto.Title.Trim().Length > 200) return "Le titre est trop long (200 caractères maximum).";
            if (string.IsNullOrWhiteSpace(dto.Content)) return "Le contenu de la fiche est obligatoire.";
            if (dto.Content.Length > MaxLessonLength) return $"Le contenu est trop long ({MaxLessonLength} caractères maximum).";
            if (dto.Order is < 0 or > 1000) return "Position invalide.";
            return null;
        }

        [HttpPost("{chapterId:guid}/lessons")]
        public async Task<IActionResult> CreateLesson(Guid chapterId, LessonDto dto)
        {
            if (!await _db.Chapters.AnyAsync(c => c.Id == chapterId)) return NotFound("Chapitre introuvable.");
            var error = ValidateLesson(dto);
            if (error != null) return BadRequest(error);

            var next = (await _db.Lessons.Where(l => l.ChapterId == chapterId).Select(l => (int?)l.Order).MaxAsync() ?? 0) + 1;
            var lesson = new Lesson
            {
                ChapterId = chapterId,
                Title = dto.Title.Trim(),
                Content = dto.Content.Trim(),
                Order = dto.Order ?? next,
                IsPublished = dto.IsPublished,
            };
            _db.Lessons.Add(lesson);
            await _db.SaveChangesAsync();
            return Ok(new { lesson.Id });
        }

        [HttpPut("lessons/{id:guid}")]
        public async Task<IActionResult> UpdateLesson(Guid id, LessonDto dto)
        {
            var lesson = await _db.Lessons.FirstOrDefaultAsync(l => l.Id == id);
            if (lesson == null) return NotFound("Fiche introuvable.");
            var error = ValidateLesson(dto);
            if (error != null) return BadRequest(error);

            lesson.Title = dto.Title.Trim();
            lesson.Content = dto.Content.Trim();
            lesson.Order = dto.Order ?? lesson.Order;
            lesson.IsPublished = dto.IsPublished;
            lesson.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return Ok(new { message = "Fiche modifiée" });
        }

        [HttpDelete("lessons/{id:guid}")]
        public async Task<IActionResult> DeleteLesson(Guid id)
        {
            var lesson = await _db.Lessons.FirstOrDefaultAsync(l => l.Id == id);
            if (lesson == null) return NotFound("Fiche introuvable.");
            DeleteFiles(await _db.LessonMedia.Where(m => m.LessonId == id).Select(m => m.FilePath).ToListAsync());
            _db.Lessons.Remove(lesson);
            await _db.SaveChangesAsync();
            return Ok(new { message = "Fiche supprimée" });
        }

        // ----- Médias des fiches (vidéo, audio, PDF, image, lien vidéo) -----

        private static readonly Dictionary<string, (string Kind, string Mime, long Max)> Allowed = new()
        {
            [".mp4"] = (LessonMedia.Video, "video/mp4", 300L << 20), [".m4v"] = (LessonMedia.Video, "video/mp4", 300L << 20),
            [".webm"] = (LessonMedia.Video, "video/webm", 300L << 20),
            [".mp3"] = (LessonMedia.Audio, "audio/mpeg", 60L << 20), [".m4a"] = (LessonMedia.Audio, "audio/mp4", 60L << 20),
            [".aac"] = (LessonMedia.Audio, "audio/aac", 60L << 20), [".ogg"] = (LessonMedia.Audio, "audio/ogg", 60L << 20),
            [".wav"] = (LessonMedia.Audio, "audio/wav", 60L << 20),
            [".pdf"] = (LessonMedia.Pdf, "application/pdf", 60L << 20),
            [".png"] = (LessonMedia.Image, "image/png", 10L << 20), [".jpg"] = (LessonMedia.Image, "image/jpeg", 10L << 20),
            [".jpeg"] = (LessonMedia.Image, "image/jpeg", 10L << 20), [".webp"] = (LessonMedia.Image, "image/webp", 10L << 20),
        };

        private void DeleteFiles(IEnumerable<string?> paths)
        {
            var root = Path.GetFullPath(Path.Combine(_env.ContentRootPath, "Uploads"));
            foreach (var p in paths)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                try
                {
                    var full = Path.GetFullPath(Path.Combine(_env.ContentRootPath, p.TrimStart('/')));
                    if (full.StartsWith(root + Path.DirectorySeparatorChar) && System.IO.File.Exists(full)) System.IO.File.Delete(full);
                }
                catch { /* fichier déjà absent ou verrouillé : sans conséquence */ }
            }
        }

        private async Task<int> NextMediaOrder(Guid lessonId) =>
            (await _db.LessonMedia.Where(m => m.LessonId == lessonId).Select(m => (int?)m.Order).MaxAsync() ?? 0) + 1;

        // POST /api/admin/chapters/lessons/{id}/media (multipart : file, title)
        [HttpPost("lessons/{id:guid}/media")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(320L << 20)]
        [RequestFormLimits(MultipartBodyLengthLimit = 320L << 20)]
        public async Task<IActionResult> UploadMedia(Guid id, IFormFile file, [FromForm] string? title)
        {
            if (!await _db.Lessons.AnyAsync(l => l.Id == id)) return NotFound("Fiche introuvable.");
            if (file == null || file.Length == 0) return BadRequest("Aucun fichier reçu.");
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!Allowed.TryGetValue(ext, out var rule))
                return BadRequest("Format non accepté. Formats : MP4, WEBM (vidéo), MP3, M4A, AAC, OGG, WAV (audio), PDF, PNG, JPG, WEBP.");
            if (file.Length > rule.Max) return BadRequest($"Fichier trop lourd ({rule.Max >> 20} Mo maximum pour ce format).");

            // Contrôle du contenu réel pour les formats dont l'en-tête est simple.
            var head = new byte[12];
            await using (var rs = file.OpenReadStream()) { _ = await rs.ReadAsync(head, 0, head.Length); }
            bool Is(params byte[] sig) => head.Take(sig.Length).SequenceEqual(sig);
            var ok = rule.Kind switch
            {
                LessonMedia.Pdf => Is(0x25, 0x50, 0x44, 0x46),
                LessonMedia.Image => ext == ".png" ? Is(0x89, 0x50, 0x4E, 0x47) : ext == ".webp" ? Is(0x52, 0x49, 0x46, 0x46) : Is(0xFF, 0xD8),
                _ => true,
            };
            if (!ok) return BadRequest("Le contenu du fichier ne correspond pas à son format.");

            var dir = Path.Combine(_env.ContentRootPath, "Uploads", "Lessons");
            Directory.CreateDirectory(dir);
            var name = $"{Guid.NewGuid():N}{ext}";
            await using (var fs = System.IO.File.Create(Path.Combine(dir, name))) await file.CopyToAsync(fs);

            var media = new LessonMedia
            {
                LessonId = id, Kind = rule.Kind, ContentType = rule.Mime, SizeBytes = file.Length,
                FilePath = $"/Uploads/Lessons/{name}",
                Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(file.FileName) : title.Trim(),
                Order = await NextMediaOrder(id),
            };
            if (media.Title.Length > 200) media.Title = media.Title[..200];
            _db.LessonMedia.Add(media);
            await _db.SaveChangesAsync();
            return Ok(new { media.Id, media.Kind, media.Title, media.SizeBytes });
        }

        public class MediaLinkDto { public string Url { get; set; } = ""; public string? Title { get; set; } }

        /// <summary>YouTube / Vimeo uniquement : renvoie l'adresse d'intégration, ou null.</summary>
        public static string? ToEmbedUrl(string raw)
        {
            if (!Uri.TryCreate((raw ?? "").Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return null;
            var host = u.Host.ToLowerInvariant();
            var idRx = new System.Text.RegularExpressions.Regex("^[A-Za-z0-9_-]{6,20}$");
            if (host is "www.youtube.com" or "youtube.com" or "m.youtube.com")
            {
                var q = System.Web.HttpUtility.ParseQueryString(u.Query)["v"];
                if (q != null && idRx.IsMatch(q)) return $"https://www.youtube-nocookie.com/embed/{q}";
                var parts = u.AbsolutePath.Trim('/').Split('/');
                if (parts.Length == 2 && parts[0] is "embed" or "shorts" && idRx.IsMatch(parts[1])) return $"https://www.youtube-nocookie.com/embed/{parts[1]}";
            }
            if (host == "youtu.be")
            {
                var id = u.AbsolutePath.Trim('/');
                if (idRx.IsMatch(id)) return $"https://www.youtube-nocookie.com/embed/{id}";
            }
            if (host is "vimeo.com" or "www.vimeo.com" or "player.vimeo.com")
            {
                var last = u.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? "";
                if (last.Length is > 0 and < 15 && last.All(char.IsDigit)) return $"https://player.vimeo.com/video/{last}";
            }
            return null;
        }

        // POST /api/admin/chapters/lessons/{id}/media-link { url, title }
        [HttpPost("lessons/{id:guid}/media-link")]
        public async Task<IActionResult> AddMediaLink(Guid id, MediaLinkDto dto)
        {
            if (!await _db.Lessons.AnyAsync(l => l.Id == id)) return NotFound("Fiche introuvable.");
            var embed = ToEmbedUrl(dto.Url);
            if (embed == null) return BadRequest("Lien non reconnu : seuls les liens YouTube et Vimeo (https) sont acceptés.");
            var media = new LessonMedia
            {
                LessonId = id, Kind = LessonMedia.Link, EmbedUrl = embed,
                Title = string.IsNullOrWhiteSpace(dto.Title) ? "Vidéo en ligne" : dto.Title.Trim()[..Math.Min(200, dto.Title.Trim().Length)],
                Order = await NextMediaOrder(id),
            };
            _db.LessonMedia.Add(media);
            await _db.SaveChangesAsync();
            return Ok(new { media.Id, media.Kind, media.Title, media.EmbedUrl });
        }

        [HttpDelete("lessons/media/{mediaId:guid}")]
        public async Task<IActionResult> DeleteMedia(Guid mediaId)
        {
            var m = await _db.LessonMedia.FirstOrDefaultAsync(x => x.Id == mediaId);
            if (m == null) return NotFound("Média introuvable.");
            DeleteFiles(new[] { m.FilePath });
            _db.LessonMedia.Remove(m);
            await _db.SaveChangesAsync();
            return Ok(new { message = "Média supprimé" });
        }
    }
}
