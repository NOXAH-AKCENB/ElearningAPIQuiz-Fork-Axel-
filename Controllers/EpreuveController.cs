using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ElearningAPI.DTOs.Epreuve;
using ElearningAPI.Models.Epreuve;
using ElearningAPI.Models.School;
using ElearningAPI.Helpers;
using ElearningAPI.Models;
using ElearningAPI.Models.Billing;
using ElearningAPI.Services;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class EpreuveController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly IConfiguration _config;
        private readonly AccessService _access;

        public EpreuveController(AppDbContext context, IWebHostEnvironment env, IConfiguration config, AccessService access)
        {
            _context = context;
            _env = env;
            _config = config;
            _access = access;
        }

        // ----------------------------------------------------
        // CATALOGUE (PUBLIC) : épreuves filtrables
        // GET /api/Epreuve?levelId=&subjectId=&corrected=&year=&search=
        // PHASE 2 : un élève ne voit que sa filière (et les filières souscrites).
        // ----------------------------------------------------
        [HttpGet]
        public async Task<IActionResult> GetCatalog(
            [FromQuery] Guid? levelId,
            [FromQuery] Guid? subjectId,
            [FromQuery] bool? corrected,
            [FromQuery] int? year,
            [FromQuery] string? search)
        {
            var query = _context.Epreuves.AsQueryable();

            var viewer = await _access.GetViewerAsync(HttpContext);
            var visible = _access.VisibleLevels(viewer);
            if (visible != null) query = query.Where(e => visible.Contains(e.LevelId));
            query = _access.VisibleToSerie(query, viewer);

            if (levelId.HasValue) query = query.Where(e => e.LevelId == levelId.Value);
            if (subjectId.HasValue) query = query.Where(e => e.SubjectId == subjectId.Value);
            if (corrected.HasValue) query = query.Where(e => e.IsCorrected == corrected.Value);
            if (year.HasValue) query = query.Where(e => e.Year == year.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(e => e.Title.ToLower().Contains(term) || e.Subject.Name.ToLower().Contains(term));
            }

            var list = await query
                .OrderByDescending(e => e.Year)
                .ThenBy(e => e.Title)
                .Select(e => new EpreuveCatalogItem
                {
                    SerieId = e.SerieId,
                    SerieName = e.Serie != null ? e.Serie.Name : null,
                    Id = e.Id,
                    Title = e.Title,
                    Year = e.Year,
                    IsCorrected = e.IsCorrected,
                    SubjectId = e.SubjectId,
                    SubjectName = e.Subject.Name,
                    LevelId = e.LevelId,
                    LevelName = e.Level.Name,
                    PdfUrl = null,
                    SujetId = e.SujetId,
                    SujetTitle = e.Sujet != null ? e.Sujet.Title : null,
                    CorrigeId = _context.Epreuves
                        .Where(c => c.SujetId == e.Id)
                        .Select(c => (Guid?)c.Id)
                        .FirstOrDefault()
                })
                .ToListAsync();

            return Ok(list);
        }

        // ----------------------------------------------------
        // OUVRIR UNE ÉPREUVE OU UN CORRIGÉ
        // POST /api/Epreuve/{id}/open
        // Applique les règles d'accès de la phase 2 (AccessService) et renvoie un lien
        // signé temporaire vers le PDF, ainsi que le lien vers le corrigé / le sujet.
        // ----------------------------------------------------
        [HttpPost("{id}/open")]
        public async Task<IActionResult> OpenEpreuve(Guid id)
        {
            var epreuve = await _context.Epreuves
                .Include(e => e.Subject)
                .Include(e => e.Level)
                .Include(e => e.Sujet)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (epreuve == null || string.IsNullOrWhiteSpace(epreuve.PdfFile))
                return NotFound("Epreuve not found");

            var viewer = await _access.GetViewerAsync(HttpContext);
            var itemType = epreuve.IsCorrected ? ResourceAccess.TypeCorrige : ResourceAccess.TypeEpreuve;
            var decision = await _access.CheckAsync(viewer, itemType, epreuve.Id, epreuve.LevelId, register: true, epreuve.SerieId);

            if (!decision.Allowed)
                return StatusCode(StatusCodes.Status403Forbidden, decision.ToError());

            if (viewer.UserId != null && !viewer.IsAdmin)
            {
                _context.EpreuveViews.Add(new EpreuveView { UserId = viewer.UserId.Value, EpreuveId = id });
                await _context.SaveChangesAsync();
            }

            var corrige = await _context.Epreuves
                .Where(c => c.SujetId == epreuve.Id)
                .Select(c => new { c.Id, c.Title })
                .FirstOrDefaultAsync();

            return Ok(new
            {
                id = epreuve.Id,
                title = epreuve.Title,
                year = epreuve.Year,
                isCorrected = epreuve.IsCorrected,
                subjectId = epreuve.SubjectId,
                subjectName = epreuve.Subject.Name,
                levelId = epreuve.LevelId,
                levelName = epreuve.Level.Name,
                pdfUrl = PdfLinks.Create(epreuve.Id, _config),
                corrigeId = corrige?.Id,
                sujetId = epreuve.SujetId,
                sujetTitle = epreuve.Sujet?.Title,
                unlimited = decision.Unlimited,
                remaining = decision.Unlimited ? null : decision.Remaining,
                limit = decision.Unlimited ? null : decision.Limit,
                // compatibilité phase 1
                guestRemaining = viewer.IsGuest ? decision.Remaining : null
            });
        }

        // ----------------------------------------------------
        // ACCÈS À UN CORRIGÉ (aperçu, sans consommer de quota)
        // GET /api/Epreuve/{id}/access
        // ----------------------------------------------------
        [HttpGet("{id}/access")]
        public async Task<IActionResult> GetAccess(Guid id)
        {
            var epreuve = await _context.Epreuves.FirstOrDefaultAsync(e => e.Id == id);
            if (epreuve == null) return NotFound("Epreuve not found");

            var viewer = await _access.GetViewerAsync(HttpContext);
            var itemType = epreuve.IsCorrected ? ResourceAccess.TypeCorrige : ResourceAccess.TypeEpreuve;
            var d = await _access.CheckAsync(viewer, itemType, epreuve.Id, epreuve.LevelId, register: false, epreuve.SerieId);

            return Ok(new
            {
                allowed = d.Allowed,
                code = d.Code,
                message = d.Message,
                unlimited = d.Unlimited,
                remaining = d.Remaining,
                limit = d.Limit,
                levelId = epreuve.LevelId
            });
        }

        // ----------------------------------------------------
        // FICHIER PDF via lien signé
        // GET /api/Epreuve/{id}/file?exp=&sig=
        // ----------------------------------------------------
        [HttpGet("{id}/file")]
        public async Task<IActionResult> GetFile(Guid id, [FromQuery] long exp, [FromQuery] string? sig)
        {
            if (!PdfLinks.Verify(id, exp, sig, _config))
                return StatusCode(StatusCodes.Status403Forbidden, "Lien expiré ou invalide.");

            var pdf = await _context.Epreuves.Where(e => e.Id == id).Select(e => e.PdfFile).FirstOrDefaultAsync();
            var path = string.IsNullOrWhiteSpace(pdf) ? null : ResolveUploadPath(pdf);
            if (path == null || !System.IO.File.Exists(path))
                return NotFound("Fichier introuvable");

            // Affichage seulement : le lien est signé, temporaire, et le fichier n'est jamais proposé en téléchargement.
            Response.Headers.CacheControl = "private, no-store";
            Response.Headers.ContentDisposition = "inline";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return PhysicalFile(path, "application/pdf", enableRangeProcessing: true);
        }

        // ----------------------------------------------------
        // 1. UPLOAD EPREUVE (ADMIN)
        // ----------------------------------------------------
        [HttpPost("upload")]
        [Authorize(Roles = "Admin")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> UploadEpreuve(
            IFormFile file,
            [FromForm] string title,
            [FromForm] int? year,
            [FromForm] Guid subjectId,
            [FromForm] Guid levelId,
            [FromForm] bool isCorrected,
            [FromForm] Guid? sujetId,
            [FromForm] Guid? serieId)
        {
            if (file == null || file.Length == 0)
                return BadRequest("Aucun fichier fourni.");

            if (!IsPdf(file))
                return BadRequest("Seuls les fichiers PDF sont acceptés.");

            var subject = await _context.Subjects.FindAsync(subjectId);
            if (subject == null)
                return BadRequest("Invalid subjectId");

            var level = await _context.Levels.FindAsync(levelId);
            if (level == null)
                return BadRequest("Invalid levelId");

            var linkError = await ValidateSujetLinkAsync(null, isCorrected, sujetId, subjectId, levelId);
            if (linkError != null) return linkError;
            var serieError = await SerieRules.CheckContentAsync(_context, serieId, levelId, subjectId);
            if (serieError != null) return BadRequest(serieError);

            var uploadsPath = Path.Combine(_env.ContentRootPath, "Uploads", "Epreuves");
            if (!Directory.Exists(uploadsPath))
                Directory.CreateDirectory(uploadsPath);

            // FORMATAGE DU NOM DE FICHIER (suffixe aléatoire : nom non devinable, pas d'écrasement)
            var safeTitle = SafeSegment(title);
            var safeSubject = SafeSegment(subject.Name);
            var safeLevel = SafeSegment(level.Name);
            var safeYear = year.HasValue ? year.Value.ToString() : "Sans_Annee";
            var correctedLabel = isCorrected ? "Corrigé" : "Non_Corrigé";
            var extension = ".pdf";

            var fileName = $"{safeTitle}_{safeYear}_{safeLevel}_{safeSubject}_{correctedLabel}_{Guid.NewGuid():N}{extension}";
            var filePath = Path.Combine(uploadsPath, fileName);

            using (var stream = new FileStream(filePath, FileMode.Create))
                await file.CopyToAsync(stream);

            var publicUrl = $"/Uploads/Epreuves/{fileName}";

            var epreuve = new Epreuve
            {
                Title = title,
                Year = year,
                SubjectId = subjectId,
                LevelId = levelId,
                SerieId = serieId,
                IsCorrected = isCorrected,
                SujetId = isCorrected ? sujetId : null,
                PdfFile = publicUrl
            };

            _context.Epreuves.Add(epreuve);
            await _context.SaveChangesAsync();

            return Ok(new EpreuveResponseDto
            {
                Id = epreuve.Id,
                Title = epreuve.Title,
                Year = epreuve.Year,
                PdfUrl = publicUrl,
                IsCorrected = epreuve.IsCorrected,
                SubjectId = subject.Id,
                LevelId = level.Id
            });
        }

        // ----------------------------------------------------
        // 2. GET UNCORRECTED EPREUVES (PUBLIC)
        // ----------------------------------------------------
        [HttpGet("uncorrected")]
        [Authorize(Roles = "Admin")] // PHASE 2 : ancienne route de l'app mobile, contournait les quotas
        public async Task<IActionResult> GetUncorrected(
            [FromQuery] Guid? subjectId,
            [FromQuery] Guid? levelId,
            [FromQuery] int? year)
        {
            var query = _context.Epreuves
                .Include(e => e.Subject)
                .Include(e => e.Level)
                .Where(e => !e.IsCorrected)
                .AsQueryable();

            if (subjectId.HasValue)
                query = query.Where(e => e.SubjectId == subjectId.Value);

            if (levelId.HasValue)
                query = query.Where(e => e.LevelId == levelId.Value);

            if (year.HasValue)
                query = query.Where(e => e.Year == year.Value);

            var list = await query
                .OrderBy(e => e.Title.ToLower())   // 🔥 TRI ALPHABÉTIQUE PAR TITRE
                .Select(e => new EpreuveResponseDto
                {
                    Id = e.Id,
                    Title = e.Title,
                    PdfUrl = e.PdfFile!,
                    IsCorrected = e.IsCorrected,
                    Year = e.Year,
                    SubjectId = e.SubjectId,
                    LevelId = e.LevelId
                })
                .ToListAsync();

            return Ok(list);
        }

        // ----------------------------------------------------
        // 3. GET CORRECTED EPREUVES (PUBLIC, LIMIT 3 FOR GUESTS)
        // ----------------------------------------------------
        [HttpGet("corrected/public")]
        [Authorize(Roles = "Admin")] // PHASE 2 : ancienne route de l'app mobile, contournait les quotas
        public async Task<IActionResult> GetCorrectedPublic()
        {
            var isAuthenticated = User.Identity?.IsAuthenticated ?? false;

            if (!isAuthenticated)
            {
                var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                int count = await _context.GuestEpreuveAttempts
                    .CountAsync(a => a.IpAddress == ip);

                if (count >= 3)
                    return Unauthorized("Veuillez vous connecter pour continuer.");
            }

            var list = await _context.Epreuves
                .Include(e => e.Subject)
                .Include(e => e.Level)
                .Where(e => e.IsCorrected)
                .OrderBy(e => e.Title.ToLower())
                .Take(5)
                .Select(e => new EpreuveResponseDto
                {
                    Id = e.Id,
                    Title = e.Title,
                    PdfUrl = e.PdfFile!,
                    IsCorrected = e.IsCorrected,
                    Year = e.Year,
                    SubjectId = e.SubjectId,
                    LevelId = e.LevelId
                })
                .ToListAsync();

            // Enregistrer la consultation pour les invités
            if (!isAuthenticated && list.Any())
            {
                var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                foreach (var ep in list)
                {
                    _context.GuestEpreuveAttempts.Add(new GuestEpreuveAttempt
                    {
                        IpAddress = ip,
                        EpreuveId = ep.Id,
                        ViewedAt = DateTime.UtcNow
                    });
                }

                await _context.SaveChangesAsync();
            }

            return Ok(list);
        }

        // ----------------------------------------------------
        // 4. GET CORRECTED EPREUVES (PRIVATE)
        // ----------------------------------------------------
        [HttpGet("corrected")]
        [Authorize(Roles = "Admin")] // PHASE 2 : ancienne route de l'app mobile, contournait les quotas
        public async Task<IActionResult> GetCorrectedPrivate()
        {
            var list = await _context.Epreuves
                .Include(e => e.Subject)
                .Include(e => e.Level)
                .Where(e => e.IsCorrected)
                .OrderBy(e => e.Title.ToLower())   // 🔥 TRI ALPHABÉTIQUE PAR TITRE
                .Select(e => new EpreuveResponseDto
                {
                    Id = e.Id,
                    Title = e.Title,
                    PdfUrl = e.PdfFile!,
                    IsCorrected = e.IsCorrected,
                    Year = e.Year,
                    SubjectId = e.SubjectId,
                    LevelId = e.LevelId
                })
                .ToListAsync();

            return Ok(list);
        }

        // ----------------------------------------------------
        // 5. DELETE EPREUVE (ADMIN)
        // ----------------------------------------------------
        [HttpDelete("{id}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteEpreuve(Guid id)
        {
            var epreuve = await _context.Epreuves.FirstOrDefaultAsync(e => e.Id == id);
            if (epreuve == null)
                return NotFound("Epreuve not found");

            if (!string.IsNullOrWhiteSpace(epreuve.PdfFile))
            {
                var filePath = ResolveUploadPath(epreuve.PdfFile);
                if (filePath != null && System.IO.File.Exists(filePath))
                    System.IO.File.Delete(filePath);
            }

            _context.Epreuves.Remove(epreuve);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Epreuve deleted successfully" });
        }

        // ----------------------------------------------------
        // 6. UPDATE EPREUVE (ADMIN)
        // ----------------------------------------------------
        [HttpPut("{id}")]
        [Authorize(Roles = "Admin")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> UpdateEpreuve(Guid id, [FromForm] UpdateEpreuveDto dto)
        {
            var epreuve = await _context.Epreuves.FirstOrDefaultAsync(e => e.Id == id);
            if (epreuve == null)
                return NotFound("Epreuve not found");

            var subject = await _context.Subjects.FindAsync(dto.SubjectId);
            if (subject == null)
                return BadRequest("Invalid subjectId");

            var level = await _context.Levels.FindAsync(dto.LevelId);
            if (level == null)
                return BadRequest("Invalid levelId");

            var linkError = await ValidateSujetLinkAsync(epreuve.Id, dto.IsCorrected, dto.SujetId, dto.SubjectId, dto.LevelId);
            if (linkError != null) return linkError;
            var serieError = await SerieRules.CheckContentAsync(_context, dto.SerieId, dto.LevelId, dto.SubjectId);
            if (serieError != null) return BadRequest(serieError);

            // Un sujet qui devient corrigé perd son propre corrigé (un corrigé ne se corrige pas).
            if (dto.IsCorrected && !epreuve.IsCorrected)
                await _context.Epreuves.Where(c => c.SujetId == epreuve.Id)
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.SujetId, (Guid?)null));

            epreuve.SujetId = dto.IsCorrected ? dto.SujetId : null;
            epreuve.Title = dto.Title;
            epreuve.Year = dto.Year;
            epreuve.SubjectId = dto.SubjectId;
            epreuve.LevelId = dto.LevelId;
            epreuve.SerieId = dto.SerieId;
            epreuve.IsCorrected = dto.IsCorrected;

            if (dto.File != null && !IsPdf(dto.File))
                return BadRequest("Seuls les fichiers PDF sont acceptés.");

            if (dto.File != null)
            {
                if (!string.IsNullOrWhiteSpace(epreuve.PdfFile))
                {
                    var oldPath = ResolveUploadPath(epreuve.PdfFile);
                    if (oldPath != null && System.IO.File.Exists(oldPath))
                        System.IO.File.Delete(oldPath);
                }

                var uploadsPath = Path.Combine(_env.ContentRootPath, "Uploads", "Epreuves");
                if (!Directory.Exists(uploadsPath))
                    Directory.CreateDirectory(uploadsPath);

                // FORMATAGE DU NOM DE FICHIER
                var safeTitle = SafeSegment(dto.Title);
                var safeSubject = SafeSegment(subject.Name);
                var safeLevel = SafeSegment(level.Name);
                var safeYear = dto.Year.HasValue ? dto.Year.Value.ToString() : "Sans_Annee";
                var correctedLabel = dto.IsCorrected ? "Corrected" : "Not_Corrected";
                var extension = ".pdf";

                var fileName = $"{safeTitle}_{safeYear}_{safeLevel}_{safeSubject}_{correctedLabel}_{Guid.NewGuid():N}{extension}";
                var filePath = Path.Combine(uploadsPath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                    await dto.File.CopyToAsync(stream);

                epreuve.PdfFile = $"/Uploads/Epreuves/{fileName}";
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Epreuve updated successfully",
                epreuve = new EpreuveResponseDto
                {
                    Id = epreuve.Id,
                    Title = epreuve.Title,
                    Year = epreuve.Year,
                    PdfUrl = epreuve.PdfFile!,
                    IsCorrected = epreuve.IsCorrected,
                    SubjectId = epreuve.SubjectId,
                    LevelId = epreuve.LevelId
                }
            });
        }

        // ----------------------------------------------------
        // HELPERS
        // ----------------------------------------------------

        /// <summary>
        /// Un corrigé peut être lié à un sujet non corrigé de la même matière et du même niveau,
        /// qui n'a pas déjà un autre corrigé.
        /// </summary>
        private async Task<IActionResult?> ValidateSujetLinkAsync(Guid? corrigeId, bool isCorrected, Guid? sujetId, Guid subjectId, Guid levelId)
        {
            if (!sujetId.HasValue) return null;
            if (!isCorrected)
                return BadRequest("Seul un corrigé peut être lié à un sujet.");

            var sujet = await _context.Epreuves.FirstOrDefaultAsync(e => e.Id == sujetId.Value);
            if (sujet == null || sujet.Id == corrigeId)
                return BadRequest("Sujet introuvable.");
            if (sujet.IsCorrected)
                return BadRequest("Le sujet choisi est lui-même un corrigé.");
            if (sujet.SubjectId != subjectId || sujet.LevelId != levelId)
                return BadRequest("Le sujet doit avoir la même matière et le même niveau que le corrigé.");

            var other = await _context.Epreuves
                .Where(e => e.SujetId == sujetId && e.Id != corrigeId)
                .Select(e => e.Title)
                .FirstOrDefaultAsync();
            if (other != null)
                return Conflict($"Ce sujet a déjà un corrigé : « {other} ».");

            return null;
        }

        private static bool IsPdf(IFormFile file)
        {
            if (!string.Equals(Path.GetExtension(file.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
                return false;

            // Vérifier la signature "%PDF" au début du fichier
            using var stream = file.OpenReadStream();
            Span<byte> header = stackalloc byte[4];
            return stream.Read(header) == 4
                && header[0] == (byte)'%' && header[1] == (byte)'P'
                && header[2] == (byte)'D' && header[3] == (byte)'F';
        }

        /// <summary>
        /// Rend un texte utilisable dans un nom de fichier : pas de séparateur
        /// de dossier, pas de "..", pas de caractère interdit.
        /// </summary>
        private static string SafeSegment(string? value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = (value ?? string.Empty).Trim()
                .Select(c => invalid.Contains(c) || c == '/' || c == '\\' || char.IsWhiteSpace(c) ? '_' : c)
                .ToArray();

            var result = new string(chars).Replace("..", "_").Trim('.', '_');
            if (result.Length > 80)
                result = result[..80];

            return string.IsNullOrEmpty(result) ? "Sans_Titre" : result;
        }

        /// <summary>
        /// Convertit une URL "/Uploads/..." en chemin disque, uniquement s'il reste dans Uploads.
        /// </summary>
        private string? ResolveUploadPath(string publicUrl)
        {
            var uploadsRoot = Path.GetFullPath(Path.Combine(_env.ContentRootPath, "Uploads"));
            var fullPath = Path.GetFullPath(Path.Combine(_env.ContentRootPath, publicUrl.TrimStart('/')));

            return fullPath.StartsWith(uploadsRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                ? fullPath
                : null;
        }
    }
}
