using ElearningAPI.Helpers;
using ElearningAPI.Models.Billing;
using ElearningAPI.Models.School;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Règles d'accès de la phase 2 (modèle freemium par filière) :
    /// - Invité : 3 épreuves non corrigées, aucun corrigé, aucun quiz.
    /// - Compte gratuit : uniquement sa filière ; pack découverte de 10 épreuves,
    ///   3 corrigés et 3 quiz (+ crédits offerts par le parrainage).
    /// - Abonné : illimité sur la (les) filière(s) souscrite(s).
    /// Une ressource déjà débloquée reste accessible.
    /// </summary>
    public class AccessService
    {
        public const string CodeSignupRequired = "SIGNUP_REQUIRED";
        public const string CodeGuestLimit = GuestAccess.LimitErrorCode;
        public const string CodeQuotaReached = "QUOTA_REACHED";
        public const string CodeFiliereRequired = "FILIERE_REQUIRED";
        public const string CodeFiliereLocked = "FILIERE_LOCKED";
        public const string CodeSerieLocked = "SERIE_LOCKED";
        public const string CodePrivateQuiz = "PRIVATE_QUIZ";

        private readonly AppDbContext _db;
        private readonly IConfiguration _config;

        public AccessService(AppDbContext db, IConfiguration config)
        {
            _db = db;
            _config = config;
        }

        public int GuestEpreuvesLimit => _config.GetValue("Freemium:GuestEpreuves", 3);
        public int FreeEpreuvesLimit => _config.GetValue("Freemium:FreeEpreuves", 10);
        public int FreeCorrigesLimit => _config.GetValue("Freemium:FreeCorriges", 3);
        public int FreeQuizzesLimit => _config.GetValue("Freemium:FreeQuizzes", 3);

        public class Viewer
        {
            public Guid? UserId { get; init; }
            public bool IsAdmin { get; init; }
            public Student? Student { get; init; }
            public Guid? FiliereId => Student?.LevelId;
            public Guid? SerieId => Student?.SerieId;
            public HashSet<Guid> SubscribedLevels { get; init; } = new();
            public bool IsGuest => UserId == null;
            public string Ip { get; init; } = "unknown";
        }

        public class Decision
        {
            public bool Allowed { get; init; }
            public string? Code { get; init; }
            public string? Message { get; init; }
            public int? Limit { get; init; }
            public int? Remaining { get; init; }
            public Guid? LevelId { get; init; }
            public bool Unlimited { get; init; }

            public object ToError() => new { code = Code, message = Message, limit = Limit, levelId = LevelId };
        }

        public async Task<Viewer> GetViewerAsync(HttpContext http)
        {
            var principal = http.User;
            var userId = principal.GetUserId();
            if (userId == null || !(principal.Identity?.IsAuthenticated ?? false))
                return new Viewer { Ip = GuestAccess.ClientIp(http) };

            if (principal.IsInRole("Admin"))
                return new Viewer { UserId = userId, IsAdmin = true };

            var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == userId.Value);
            return new Viewer
            {
                UserId = userId,
                Student = student,
                SubscribedLevels = await ActiveSubscriptionLevelsAsync(userId.Value)
            };
        }

        public async Task<HashSet<Guid>> ActiveSubscriptionLevelsAsync(Guid userId)
        {
            var now = DateTime.UtcNow;
            // Un abonnement offert par un établissement ne donne accès qu'à la classe de l'élève,
            // même si l'établissement a souscrit pour plusieurs classes.
            var ownLevel = await _db.Students.Where(x => x.Id == userId).Select(x => x.LevelId).FirstOrDefaultAsync();
            var levels = await _db.Subscriptions
                .Where(s => s.UserId == userId && s.StartsAt <= now && s.EndsAt > now
                    && (s.Source != Subscription.SourceInstitution || s.LevelId == ownLevel))
                .Select(s => s.LevelId)
                .Distinct()
                .ToListAsync();
            return levels.ToHashSet();
        }

        /// <summary>
        /// Matières visibles : celles du sous-système (francophone / anglophone) de l'élève — ou de <paramref name="system"/>
        /// pour un invité — puis, si sa série déclare ses matières, celles-là seulement. Une matière « commune »
        /// (System = "") dont tout le contenu appartient à l'autre sous-système est masquée : cela couvre les
        /// matières créées sans sous-système.
        /// </summary>
        public async Task<IQueryable<Subject>> VisibleSubjectsAsync(Viewer viewer, string? system = null)
        {
            if (viewer.Student?.LevelId != null)
                system = await _db.Levels.Where(l => l.Id == viewer.Student.LevelId).Select(l => l.System).FirstOrDefaultAsync();
            var query = _db.Subjects.AsQueryable();
            if (system == Level.SystemFr || system == Level.SystemEn)
            {
                var other = system == Level.SystemFr ? Level.SystemEn : Level.SystemFr;
                var own = system;
                query = query.Where(s => s.System == own || (s.System == "" && !(
                    (_db.Chapters.Any(c => c.SubjectId == s.Id && _db.Levels.Any(l => l.Id == c.LevelId && l.System == other))
                     || _db.Quizzes.Any(c => c.SubjectId == s.Id && _db.Levels.Any(l => l.Id == c.LevelId && l.System == other))
                     || _db.Epreuves.Any(c => c.SubjectId == s.Id && _db.Levels.Any(l => l.Id == c.LevelId && l.System == other)))
                    && !(_db.Chapters.Any(c => c.SubjectId == s.Id && _db.Levels.Any(l => l.Id == c.LevelId && l.System == own))
                     || _db.Quizzes.Any(c => c.SubjectId == s.Id && _db.Levels.Any(l => l.Id == c.LevelId && l.System == own))
                     || _db.Epreuves.Any(c => c.SubjectId == s.Id && _db.Levels.Any(l => l.Id == c.LevelId && l.System == own)))
                )));
            }
            var serieId = viewer.SerieId;
            if (serieId != null && await _db.SerieSubjects.AnyAsync(x => x.SerieId == serieId))
                query = query.Where(s => _db.SerieSubjects.Any(x => x.SerieId == serieId && x.SubjectId == s.Id));
            return query;
        }

        /// <summary>Niveaux visibles dans le catalogue (null = tous).</summary>
        public HashSet<Guid>? VisibleLevels(Viewer viewer)
        {
            if (viewer.IsGuest || viewer.IsAdmin || viewer.Student == null) return null;
            var set = new HashSet<Guid>(viewer.SubscribedLevels);
            if (viewer.FiliereId.HasValue) set.Add(viewer.FiliereId.Value);
            // Un élève sans classe ni abonnement ne voit aucun contenu : il doit d'abord choisir sa classe.
            return set;
        }

        /// <summary>
        /// Série : un élève qui a choisi sa série ne voit, dans sa classe, que les contenus de sa série et ceux
        /// communs à la classe. Invités, admins, élèves sans série et autres classes : aucune restriction.
        /// </summary>
        public IQueryable<T> VisibleToSerie<T>(IQueryable<T> query, Viewer viewer) where T : class, ISerieScoped
        {
            if (viewer.SerieId == null || viewer.FiliereId == null) return query;
            var level = viewer.FiliereId.Value;
            var serie = viewer.SerieId.Value;
            return query.Where(x => x.SerieId == null || x.LevelId != level || x.SerieId == serie);
        }

        public bool CanSeeSerie(Viewer viewer, Guid levelId, Guid? serieId) =>
            serieId == null || viewer.SerieId == null || viewer.FiliereId != levelId || viewer.SerieId == serieId;

        /// <summary>
        /// Vérifie (et enregistre si <paramref name="register"/>) l'ouverture d'une ressource.
        /// itemType : ResourceAccess.TypeEpreuve / TypeCorrige / TypeQuiz.
        /// </summary>
        public async Task<Decision> CheckAsync(Viewer viewer, string itemType, Guid itemId, Guid levelId, bool register, Guid? serieId = null)
        {
            if (viewer.IsAdmin)
                return new Decision { Allowed = true, Unlimited = true };

            // Quiz privé d'un enseignant : l'enseignant propriétaire, ou un élève membre d'une classe où il est attribué.
            // Ni abonnement ni quota gratuit : le contenu est celui de l'enseignant.
            if (itemType == ResourceAccess.TypeQuiz)
            {
                var owner = await _db.Quizzes.Where(q => q.Id == itemId).Select(q => q.OwnerTeacherId).FirstOrDefaultAsync();
                if (owner != null)
                {
                    var me = viewer.UserId;
                    var ok = me != null && (owner == me || await _db.Assignments.AnyAsync(a => a.QuizId == itemId
                        && a.Class.Members.Any(m => m.StudentId == me)));
                    return ok
                        ? new Decision { Allowed = true, Unlimited = true }
                        : new Decision { Code = CodePrivateQuiz, Message = "Ce quiz est privé : il est réservé aux élèves de la classe de l'enseignant." };
                }
            }

            if (viewer.IsGuest)
                return await CheckGuestAsync(viewer.Ip, itemType, itemId, register);

            if (viewer.Student == null)
                return new Decision { Allowed = true, Unlimited = true };

            if (!CanSeeSerie(viewer, levelId, serieId))
                return new Decision
                {
                    Code = CodeSerieLocked,
                    LevelId = levelId,
                    Message = "Cette ressource est réservée à une autre série de ta classe."
                };

            if (viewer.SubscribedLevels.Contains(levelId))
                return new Decision { Allowed = true, Unlimited = true };

            if (viewer.FiliereId == null)
                return new Decision
                {
                    Code = CodeFiliereRequired,
                    Message = "Choisis d'abord ta classe et ta série dans ton profil."
                };

            if (viewer.FiliereId != levelId)
                return new Decision
                {
                    Code = CodeFiliereLocked,
                    LevelId = levelId,
                    Message = "Cette ressource appartient à une autre filière : abonne-toi à cette filière pour y accéder."
                };

            var userId = viewer.UserId!.Value;
            var limit = FreeLimit(viewer.Student, itemType);

            var used = await _db.ResourceAccesses
                .Where(a => a.UserId == userId && a.ItemType == itemType)
                .Select(a => a.ItemId)
                .ToListAsync();

            if (used.Contains(itemId))
                return new Decision { Allowed = true, Limit = limit, Remaining = Math.Max(0, limit - used.Count) };

            if (used.Count >= limit)
                return new Decision
                {
                    Code = CodeQuotaReached,
                    Limit = limit,
                    Remaining = 0,
                    LevelId = levelId,
                    Message = QuotaMessage(itemType)
                };

            if (register)
            {
                _db.ResourceAccesses.Add(new ResourceAccess { UserId = userId, ItemType = itemType, ItemId = itemId });
                try
                {
                    await _db.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    // Double clic : la ressource vient d'être enregistrée par une autre requête.
                    _db.ChangeTracker.Clear();
                }
                used.Add(itemId);
            }

            return new Decision { Allowed = true, Limit = limit, Remaining = Math.Max(0, limit - used.Count) };
        }

        private async Task<Decision> CheckGuestAsync(string ip, string itemType, Guid itemId, bool register)
        {
            if (itemType != ResourceAccess.TypeEpreuve)
                return new Decision
                {
                    Code = CodeSignupRequired,
                    Limit = 0,
                    Remaining = 0,
                    Message = itemType == ResourceAccess.TypeQuiz
                        ? "Crée ton compte gratuit pour faire des quiz."
                        : "Crée ton compte gratuit pour consulter les corrigés."
                };

            var limit = GuestEpreuvesLimit;

            // Seules les épreuves non corrigées comptent (les anciennes lignes de la phase 1
            // concernaient des corrigés).
            var viewed = await _db.GuestEpreuveAttempts
                .Where(a => a.IpAddress == ip)
                .Join(_db.Epreuves.Where(e => !e.IsCorrected), a => a.EpreuveId, e => e.Id, (a, e) => a.EpreuveId)
                .Distinct()
                .ToListAsync();

            if (!viewed.Contains(itemId))
            {
                if (viewed.Count >= limit)
                    return new Decision
                    {
                        Code = CodeGuestLimit,
                        Limit = limit,
                        Remaining = 0,
                        Message = "Crée ton compte gratuit pour débloquer davantage d'épreuves."
                    };

                if (register)
                {
                    _db.GuestEpreuveAttempts.Add(new GuestEpreuveAttempt { IpAddress = ip, EpreuveId = itemId });
                    await _db.SaveChangesAsync();
                }
                viewed.Add(itemId);
            }

            return new Decision { Allowed = true, Limit = limit, Remaining = Math.Max(0, limit - viewed.Count) };
        }

        public int FreeLimit(Student student, string itemType) => itemType switch
        {
            ResourceAccess.TypeCorrige => FreeCorrigesLimit + student.BonusCorrections,
            ResourceAccess.TypeQuiz => FreeQuizzesLimit + student.BonusQuizzes,
            _ => FreeEpreuvesLimit
        };

        private static string QuotaMessage(string itemType) => itemType switch
        {
            ResourceAccess.TypeCorrige => "Tu as utilisé tous tes corrigés gratuits. Abonne-toi pour continuer à réviser sans limite.",
            ResourceAccess.TypeQuiz => "Tu as utilisé tous tes quiz gratuits. Abonne-toi pour continuer à réviser sans limite.",
            _ => "Tu as utilisé toutes tes épreuves gratuites. Abonne-toi pour continuer à réviser sans limite."
        };

        /// <summary>Résumé pour l'interface (compteurs du pack découverte).</summary>
        public async Task<object> SummaryAsync(Viewer viewer)
        {
            if (viewer.IsGuest)
            {
                var ip = viewer.Ip;
                var used = await _db.GuestEpreuveAttempts
                    .Where(a => a.IpAddress == ip)
                    .Join(_db.Epreuves.Where(e => !e.IsCorrected), a => a.EpreuveId, e => e.Id, (a, e) => a.EpreuveId)
                    .Distinct()
                    .CountAsync();
                return new
                {
                    mode = "guest",
                    quotas = new
                    {
                        epreuves = new { used, limit = GuestEpreuvesLimit },
                        corriges = new { used = 0, limit = 0 },
                        quizzes = new { used = 0, limit = 0 }
                    }
                };
            }

            if (viewer.IsAdmin || viewer.Student == null)
                return new { mode = "admin" };

            var student = viewer.Student;
            var counts = await _db.ResourceAccesses
                .Where(a => a.UserId == student.Id)
                .GroupBy(a => a.ItemType)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Key, g => g.Count);

            int Used(string t) => counts.TryGetValue(t, out var c) ? c : 0;

            var now = DateTime.UtcNow;
            var subscriptions = await _db.Subscriptions
                .Where(s => s.UserId == student.Id && s.EndsAt > now
                    && (s.Source != Subscription.SourceInstitution || s.LevelId == student.LevelId))
                .GroupBy(s => new { s.LevelId, s.Level.Name })
                .Select(g => new { levelId = g.Key.LevelId, levelName = g.Key.Name, endsAt = g.Max(s => s.EndsAt) })
                .ToListAsync();

            string? filiereName = null;
            if (student.LevelId.HasValue)
                filiereName = await _db.Levels.Where(l => l.Id == student.LevelId).Select(l => l.Name).FirstOrDefaultAsync();

            string? serieName = null;
            if (student.SerieId.HasValue)
                serieName = await _db.Series.Where(x => x.Id == student.SerieId).Select(x => x.Name).FirstOrDefaultAsync();
            var serieRequired = student.LevelId.HasValue && student.SerieId == null
                && await _db.Series.AnyAsync(x => x.LevelId == student.LevelId);

            return new
            {
                mode = viewer.FiliereId.HasValue && viewer.SubscribedLevels.Contains(viewer.FiliereId.Value) ? "subscriber" : "free",
                filiereId = student.LevelId,
                filiereName,
                serieId = student.SerieId,
                serieName,
                serieRequired,
                subscribedLevelIds = viewer.SubscribedLevels,
                subscriptions,
                quotas = new
                {
                    epreuves = new { used = Used(ResourceAccess.TypeEpreuve), limit = FreeLimit(student, ResourceAccess.TypeEpreuve) },
                    corriges = new { used = Used(ResourceAccess.TypeCorrige), limit = FreeLimit(student, ResourceAccess.TypeCorrige) },
                    quizzes = new { used = Used(ResourceAccess.TypeQuiz), limit = FreeLimit(student, ResourceAccess.TypeQuiz) }
                },
                unlocked = await _db.ResourceAccesses
                    .Where(a => a.UserId == student.Id)
                    .Select(a => a.ItemId)
                    .ToListAsync()
            };
        }
    }
}
