using ElearningAPI.Helpers;
using ElearningAPI.DTOs.Quiz;
using ElearningAPI.Models;
using ElearningAPI.Models.Quiz;
using ElearningAPI.Models.Score;
using ElearningAPI.Models.Billing;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class QuizController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IConfiguration _config;
        private readonly AccessService _access;

        private readonly BadgeService _badges;

        public QuizController(AppDbContext db, IConfiguration config, AccessService access, BadgeService badges)
        {
            _badges = badges;
            _db = db;
            _config = config;
            _access = access;
        }

        /// <summary>PHASE 2 : règles d'accès aux quiz (invité : aucun ; gratuit : 3 ; abonné : illimité).</summary>
        private async Task<AccessService.Decision> QuizAccessAsync(Guid quizId, Guid levelId, bool register, Guid? serieId = null)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            return await _access.CheckAsync(viewer, ResourceAccess.TypeQuiz, quizId, levelId, register, serieId);
        }

        // -----------------------------
        // CATALOGUE (public) : quiz actifs, filtres optionnels
        // GET /api/Quiz/catalog?levelId=&subjectId=&search=
        // -----------------------------
        [HttpGet("catalog")]
        public async Task<IActionResult> GetCatalog(
            [FromQuery] Guid? levelId,
            [FromQuery] Guid? subjectId,
            [FromQuery] string? search)
        {
            var query = _db.Quizzes.Where(q => q.IsActive);

            var viewer = await _access.GetViewerAsync(HttpContext);
            var visible = _access.VisibleLevels(viewer);
            if (visible != null) query = query.Where(q => visible.Contains(q.LevelId));
            query = _access.VisibleToSerie(query, viewer);

            if (levelId.HasValue) query = query.Where(q => q.LevelId == levelId.Value);
            if (subjectId.HasValue) query = query.Where(q => q.SubjectId == subjectId.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(q => q.Title.ToLower().Contains(term) || q.Subject.Name.ToLower().Contains(term));
            }

            var quizzes = await query
                .OrderByDescending(q => q.CreatedAt)
                .Select(q => new QuizCatalogItem
                {
                    Id = q.Id,
                    Title = q.Title,
                    DurationMinutes = q.DurationMinutes,
                    QuestionsCount = q.Questions.Count,
                    ChapterId = q.ChapterId,
                    ChapterName = q.Chapter != null ? q.Chapter.Name : null,
                    SerieId = q.SerieId,
                    SerieName = q.Serie != null ? q.Serie.Name : null,
                    SubjectId = q.SubjectId,
                    SubjectName = q.Subject.Name,
                    LevelId = q.LevelId,
                    LevelName = q.Level.Name,
                    CreatedAt = q.CreatedAt
                })
                .ToListAsync();

            return Ok(quizzes);
        }

        // -----------------------------
        // 1. GET LEVELS (public)
        // -----------------------------
        [HttpGet("levels")]
        public async Task<IActionResult> GetLevels()
        {
            var levels = await _db.Levels
                .OrderBy(l => l.Name.ToLower())
                .Select(l => new {
                    l.Id,
                    l.Name
                })
                .ToListAsync();

            return Ok(levels);
        }

        // -----------------------------
        // 2. GET SUBJECTS (public)
        // -----------------------------
        [HttpGet("subjects")]
        public async Task<IActionResult> GetSubjects()
        {
            var subjects = await (await _access.VisibleSubjectsAsync(await _access.GetViewerAsync(HttpContext)))
                .OrderBy(s => s.Name.ToLower())
                .Select(s => new {
                    s.Id,
                    s.Name
                })
                .ToListAsync();

            return Ok(subjects);
        }

        // -----------------------------
        // 3. GET QUIZZES BY LEVEL + SUBJECT (public)
        // -----------------------------
        [HttpGet]
        public async Task<IActionResult> GetQuizzes([FromQuery] Guid levelId, [FromQuery] Guid subjectId)
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            var quizzes = await _access.VisibleToSerie(_db.Quizzes, viewer)
                .Where(q => q.LevelId == levelId && q.SubjectId == subjectId && q.IsActive)
                .OrderBy(q => q.Title.ToLower())
                .Select(q => new QuizListDto
                {
                    Id = q.Id,
                    Title = q.Title,
                    DurationMinutes = q.DurationMinutes,
                    QuestionsCount = q.Questions.Count
                })
                .ToListAsync();

            return Ok(quizzes);
        }

        // -----------------------------
        // 4. START QUIZ (public)
        // -----------------------------
        [HttpPost("start/{quizId}")]
        public async Task<IActionResult> StartQuiz(Guid quizId)
        {
            var quiz = await _db.Quizzes
                .Include(q => q.Questions)
                .FirstOrDefaultAsync(q => q.Id == quizId);

            if (quiz == null)
                return NotFound("Quiz not found");

            var decision = await QuizAccessAsync(quiz.Id, quiz.LevelId, register: true, quiz.SerieId);
            if (!decision.Allowed)
                return StatusCode(StatusCodes.Status403Forbidden, decision.ToError());
            if (CurrentStudentId() is { } sid && await CourseRules.IsLockedAsync(_db, sid, null, quiz.Id))
                return StatusCode(StatusCodes.Status403Forbidden, new { code = "ACTIVITY_LOCKED", message = "Termine d'abord les étapes précédentes du cours." });

            return Ok(new QuizStartDto
            {
                QuizId = quiz.Id,
                Title = quiz.Title,
                DurationMinutes = quiz.DurationMinutes,
                Questions = quiz.Questions.Select(q =>
                {
                    var shown = QuestionDelivery.Present(q.Type, q.Statement, q.Options, q.CorrectAnswer);
                    return new QuizQuestionDto
                    {
                        QuestionId = q.Id,
                        Statement = shown.Statement,
                        Options = shown.Options,
                        Type = q.Type,
                        ImageUrl = q.ImageUrl,
                        Unit = q.Unit
                    };
                }).ToList()
            });
        }

        // -----------------------------
        // 5. ANSWER QUESTION (public)
        // -----------------------------
        [HttpPost("answer")]
        public async Task<IActionResult> AnswerQuestion(AnswerQuestionDto dto)
        {
            var question = await _db.Questions.FirstOrDefaultAsync(q => q.Id == dto.QuestionId);

            if (question == null)
                return NotFound("Question not found");

            var owner = await _db.Quizzes.Where(q => q.Id == question.QuizId).Select(q => new { q.LevelId, q.SerieId }).FirstAsync();
            var decision = await QuizAccessAsync(question.QuizId, owner.LevelId, register: false, owner.SerieId);
            if (!decision.Allowed)
                return StatusCode(StatusCodes.Status403Forbidden, decision.ToError());
            // Un test verrouillé d'un cours ne dévoile pas ses réponses avant l'étape précédente.
            if (CurrentStudentId() is { } lockedSid && await CourseRules.IsLockedAsync(_db, lockedSid, null, question.QuizId))
                return StatusCode(StatusCodes.Status403Forbidden, new { code = "ACTIVITY_LOCKED", message = "Termine d'abord les étapes précédentes du cours." });

            var credit = AnswerMatcher.Grade(question, dto.Answer);
            bool correct = credit >= 1 - 1e-9;

            // Élève connecté : la réponse compte pour « mes erreurs ».
            var studentId = CurrentStudentId();
            if (studentId != null)
            {
                _db.QuestionAttempts.Add(new QuestionAttempt
                {
                    StudentId = studentId.Value,
                    QuestionId = question.Id,
                    QuizId = question.QuizId,
                    IsCorrect = correct,
                    Answer = Truncate(dto.Answer),
                    Seconds = ClampSeconds(dto.Seconds),
                    Source = QuestionAttempt.SourcePractice,
                });
                await _db.SaveChangesAsync();
            }

            return Ok(new AnswerFeedbackDto
            {
                Correct = correct,
                Credit = Math.Round(credit, 3),
                Explanation = question.Explanation,
                CorrectAnswer = question.CorrectAnswer
            });
        }

        // -----------------------------
        // 6. FINISH QUIZ (public + students)
        // -----------------------------
        [HttpPost("finish")]
        public async Task<IActionResult> FinishQuiz(FinishQuizDto dto)
        {
            var quiz = await _db.Quizzes
                .Include(q => q.Questions)
                .Include(q => q.Level)
                .FirstOrDefaultAsync(q => q.Id == dto.QuizId);

            if (quiz == null)
                return NotFound("Quiz not found");

            var isAuthenticated = User.Identity?.IsAuthenticated ?? false;
            Guid? userId = null;

            if (isAuthenticated)
            {
                userId = User.GetUserId();
                if (userId == null)
                    return Unauthorized("Invalid token");
            }

            var decision = await QuizAccessAsync(quiz.Id, quiz.LevelId, register: false, quiz.SerieId);
            if (!decision.Allowed)
                return StatusCode(StatusCodes.Status403Forbidden, decision.ToError());

            if (CurrentStudentId() is { } lockedSid && await CourseRules.IsLockedAsync(_db, lockedSid, null, quiz.Id))
                return StatusCode(StatusCodes.Status403Forbidden, new { code = "ACTIVITY_LOCKED", message = "Termine d'abord les étapes précédentes du cours." });

            var corrections = BuildCorrections(quiz.Questions, dto.Answers);
            int correct = corrections.Count(c => c.IsCorrect);
            int wrong = corrections.Count - correct;

            // Les formats composés (association, classement, trous) rapportent des points partiels.
            float scoreValue = quiz.Questions.Count == 0
                ? 0
                : (float)Math.Round(corrections.Sum(c => c.Credit) * 100.0 / quiz.Questions.Count, 1);

            var isStudent = isAuthenticated && User.IsInRole("Student");

            Guid? scoreId = null;
            float? examScore20 = null;
            List<object> newBadges = new();
            object? course = null;

            if (isStudent)
            {
                var score = new Score
                {
                    StudentId = userId!.Value,
                    QuizId = quiz.Id,
                    Value = scoreValue,
                    TimeUsedMinutes = dto.TimeUsedMinutes,
                    TimeUsedSeconds = dto.TimeUsedSeconds is >= 0 ? Math.Min(dto.TimeUsedSeconds.Value, 6 * 3600) : null,
                    AnswersJson = System.Text.Json.JsonSerializer.Serialize(dto.Answers)
                };

                _db.Scores.Add(score);
                // Réponses question par question (déjà enregistrées une à une en mode entraînement).
                if (!string.Equals(dto.Mode, "entrainement", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var c in corrections)
                    {
                        _db.QuestionAttempts.Add(new QuestionAttempt
                        {
                            StudentId = userId!.Value,
                            QuestionId = c.QuestionId,
                            QuizId = quiz.Id,
                            IsCorrect = c.IsCorrect,
                            Answer = Truncate(c.UserAnswer),
                            Seconds = c.Seconds,
                            Source = QuestionAttempt.SourceQuiz,
                        });
                    }
                }
                await _db.SaveChangesAsync();
                scoreId = score.Id;

                // Examen blanc : la note de la matière entre dans la moyenne pondérée.
                if (dto.ExamAttemptId.HasValue && !string.Equals(dto.Mode, "entrainement", StringComparison.OrdinalIgnoreCase))
                {
                    examScore20 = await ExamAttempts.RecordAsync(_db, userId!.Value, dto.ExamAttemptId.Value, quiz.Id, score.Id, scoreValue);
                    if (examScore20 != null) await _db.SaveChangesAsync();
                }
                course = await CourseInfoAsync(quiz.Id, userId!.Value, scoreValue);
                newBadges = (await _badges.EvaluateAsync(userId!.Value)).Select(b => (object)new { b.Code, b.Title, b.Description, b.Icon }).ToList();
            }

            return Ok(new
            {
                examScore20,
                grade = ExamRules.GradeFor(quiz.Level, scoreValue),
                timeUsedSeconds = dto.TimeUsedSeconds,
                newBadges,
                correctAnswers = correct,
                wrongAnswers = wrong,
                score = scoreValue,
                scoreId,
                questionsCount = quiz.Questions.Count,
                course,
                corrections
            });
        }

        /// <summary>Si le quiz est une étape d'un cours : réussite (seuil), achèvement du cours et étape suivante.</summary>
        private async Task<object?> CourseInfoAsync(Guid quizId, Guid studentId, float scoreValue)
        {
            var act = await _db.ChapterActivities.AsNoTracking().Where(a => a.QuizId == quizId)
                .Select(a => new { a.Id, a.ChapterId, a.Kind, a.PassMark, ChapterName = a.Chapter.Name }).FirstOrDefaultAsync();
            if (act == null) return null;
            var state = await CourseRules.LoadAsync(_db, act.ChapterId, studentId);
            if (state == null) return null;
            var next = state.Activities.FirstOrDefault(x => x.Id == state.NextActivityId);
            return new
            {
                chapterId = act.ChapterId, chapterName = act.ChapterName, kind = act.Kind, passMark = act.PassMark,
                passed = act.Kind != ElearningAPI.Models.School.ChapterActivity.KindTest || scoreValue >= act.PassMark,
                completed = state.Completed, percent = state.Percent,
                next = next == null ? null : new { kind = next.Kind, refId = next.RefId, title = next.Title },
            };
        }

        private Guid? CurrentStudentId() =>
            User.Identity?.IsAuthenticated == true && User.IsInRole("Student") ? User.GetUserId() : null;

        /// <summary>Temps plafonné à 10 min par question (onglet oublié ouvert) ; négatif ignoré.</summary>
        internal static int? ClampSeconds(int? s) => s == null || s < 0 ? null : Math.Min(s.Value, 600);

        private static string? Truncate(string? s) => s == null ? null : s.Length <= 2000 ? s : s[..2000];

        // -----------------------------
        // MES ERREURS (élève) : questions dont la dernière réponse est fausse.
        // GET /api/Quiz/mistakes
        // -----------------------------
        [HttpGet("mistakes")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Mistakes()
        {
            var studentId = CurrentStudentId();
            if (studentId == null) return Unauthorized();

            var attempts = await _db.QuestionAttempts.AsNoTracking()
                .Where(a => a.StudentId == studentId)
                .Select(a => new { a.QuestionId, a.IsCorrect, a.Answer, a.AnsweredAt, a.Seconds })
                .ToListAsync();
            var latest = attempts
                .GroupBy(a => a.QuestionId)
                .Select(g => new { Last = g.OrderBy(a => a.AnsweredAt).Last(), Misses = g.Count(a => !a.IsCorrect) })
                .Where(x => !x.Last.IsCorrect)
                .ToDictionary(x => x.Last.QuestionId);
            if (latest.Count == 0) return Ok(new List<object>());

            var ids = latest.Keys.ToList();
            var questions = await _db.Questions.AsNoTracking()
                .Where(q => ids.Contains(q.Id) && q.Quiz.IsActive)
                .Select(q => new
                {
                    q.Id, q.Statement, q.Options, q.CorrectAnswer, q.Type, q.ImageUrl, q.Unit, q.QuizId,
                    QuizTitle = q.Quiz.Title,
                    SubjectId = q.Quiz.SubjectId, SubjectName = q.Quiz.Subject.Name,
                    LevelId = q.Quiz.LevelId, LevelName = q.Quiz.Level.Name,
                    ChapterId = q.Quiz.ChapterId,
                })
                .ToListAsync();
            var chapterNames = await ChapterNamesAsync(questions.Select(q => q.ChapterId));

            var result = questions
                .Select(q => new
                {
                    questionId = q.Id,
                    statement = QuestionDelivery.Present(q.Type, q.Statement, q.Options, q.CorrectAnswer).Statement,
                    options = QuestionDelivery.Present(q.Type, q.Statement, q.Options, q.CorrectAnswer).Options,
                    type = q.Type,
                    imageUrl = q.ImageUrl,
                    unit = q.Unit,
                    quizId = q.QuizId,
                    quizTitle = q.QuizTitle,
                    subjectId = q.SubjectId,
                    subjectName = q.SubjectName,
                    levelId = q.LevelId,
                    levelName = q.LevelName,
                    chapterId = q.ChapterId,
                    chapterName = q.ChapterId != null && chapterNames.TryGetValue(q.ChapterId.Value, out var cn) ? cn : null,
                    lastAnswer = latest[q.Id].Last.Answer,
                    lastAnsweredAt = latest[q.Id].Last.AnsweredAt,
                    misses = latest[q.Id].Misses,
                    lastSeconds = latest[q.Id].Last.Seconds,
                    // « hasty » : ratée en quelques secondes (étourderie / réponse au hasard) ;
                    // « hard » : ratée après un long temps de réflexion (notion à apprendre).
                    diagnosis = latest[q.Id].Last.Seconds is int sec ? (sec <= 5 ? "hasty" : sec >= 60 ? "hard" : null) : null,
                })
                .OrderByDescending(x => x.lastAnsweredAt)
                .ToList();
            return Ok(result);
        }

        private async Task<Dictionary<Guid, string>> ChapterNamesAsync(IEnumerable<Guid?> ids)
        {
            var list = ids.Where(i => i != null).Select(i => i!.Value).Distinct().ToList();
            return list.Count == 0 ? new() : await _db.Chapters.AsNoTracking().Where(c => list.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        }

        /// <summary>Intervalles de la révision espacée (jours) selon la « boîte » : nombre de bonnes réponses d'affilée.</summary>
        internal static readonly int[] ReviewIntervals = { 1, 2, 4, 8, 16, 32 };

        // -----------------------------
        // GET /api/Quiz/review/today : révision espacée
        // Une question ratée au moins une fois revient à intervalles croissants (1, 2, 4, 8, 16, 32 jours) tant
        // qu'elle n'a pas été réussie 5 fois de suite ; une erreur la ramène au début.
        // -----------------------------
        [HttpGet("review/today")]
        [Authorize]
        public async Task<IActionResult> ReviewToday([FromQuery] int limit = 10)
        {
            var studentId = CurrentStudentId();
            if (studentId == null) return Unauthorized();
            limit = Math.Clamp(limit, 1, 30);

            var attempts = await _db.QuestionAttempts.AsNoTracking()
                .Where(a => a.StudentId == studentId)
                .Select(a => new { a.QuestionId, a.IsCorrect, a.AnsweredAt })
                .ToListAsync();
            var now = DateTime.UtcNow;
            var states = attempts.GroupBy(a => a.QuestionId).Select(g =>
            {
                var ord = g.OrderBy(a => a.AnsweredAt).ToList();
                var streak = 0;
                for (var i = ord.Count - 1; i >= 0 && ord[i].IsCorrect; i--) streak++;
                var box = Math.Min(streak, ReviewIntervals.Length - 1);
                var last = ord[^1].AnsweredAt;
                return new { QuestionId = g.Key, EverWrong = ord.Any(a => !a.IsCorrect), Box = box, Last = last, Due = last.AddDays(ReviewIntervals[box]) };
            }).Where(x => x.EverWrong).ToList();

            var mastered = states.Count(x => x.Box >= ReviewIntervals.Length - 1);
            var active = states.Where(x => x.Box < ReviewIntervals.Length - 1).ToList();
            var dueStates = active.Where(x => x.Due <= now).OrderBy(x => x.Due).ToList();
            var upcoming = active.Where(x => x.Due > now).ToList();

            var pickIds = dueStates.Take(limit).Select(x => x.QuestionId).ToList();
            var questions = await _db.Questions.AsNoTracking()
                .Where(q => pickIds.Contains(q.Id) && q.Quiz.IsActive)
                .Select(q => new
                {
                    q.Id, q.Statement, q.Options, q.CorrectAnswer, q.Type, q.ImageUrl, q.Unit, q.QuizId,
                    QuizTitle = q.Quiz.Title, SubjectId = q.Quiz.SubjectId, SubjectName = q.Quiz.Subject.Name,
                    LevelId = q.Quiz.LevelId, LevelName = q.Quiz.Level.Name, ChapterId = q.Quiz.ChapterId,
                }).ToListAsync();
            var chapterNames = await ChapterNamesAsync(questions.Select(q => q.ChapterId));
            var order = pickIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
            var items = questions.OrderBy(q => order[q.Id]).Select(q =>
            {
                var st = dueStates.First(x => x.QuestionId == q.Id);
                return new
                {
                    questionId = q.Id,
                    statement = QuestionDelivery.Present(q.Type, q.Statement, q.Options, q.CorrectAnswer).Statement,
                    options = QuestionDelivery.Present(q.Type, q.Statement, q.Options, q.CorrectAnswer).Options, type = q.Type, imageUrl = q.ImageUrl, unit = q.Unit,
                    quizId = q.QuizId, quizTitle = q.QuizTitle, subjectId = q.SubjectId, subjectName = q.SubjectName,
                    levelId = q.LevelId, levelName = q.LevelName,
                    chapterId = q.ChapterId,
                    chapterName = q.ChapterId != null && chapterNames.TryGetValue(q.ChapterId.Value, out var cn) ? cn : null,
                    box = st.Box, dueSince = st.Due,
                };
            }).ToList();

            return Ok(new
            {
                due = dueStates.Count,
                upcoming = upcoming.Count,
                mastered,
                nextDue = upcoming.Count > 0 ? upcoming.Min(x => x.Due) : (DateTime?)null,
                items,
            });
        }

        /// <summary>
        /// Corrigé détaillé : une entrée par question du quiz, dans l'ordre du quiz.
        /// </summary>
        internal static List<QuestionCorrectionDto> BuildCorrections(
            IEnumerable<Question> questions,
            IEnumerable<FinishQuizAnswerDto> answers)
        {
            var byQuestion = answers
                .GroupBy(a => a.QuestionId)
                .ToDictionary(g => g.Key, g => g.Last().Answer);
            var secondsByQuestion = answers
                .GroupBy(a => a.QuestionId)
                .ToDictionary(g => g.Key, g => ClampSeconds(g.Last().Seconds));

            return questions.Select(q =>
            {
                byQuestion.TryGetValue(q.Id, out var userAnswer);
                var credit = AnswerMatcher.Grade(q, userAnswer);
                var isCorrect = credit >= 1 - 1e-9;

                return new QuestionCorrectionDto
                {
                    QuestionId = q.Id,
                    Statement = q.Statement,
                    Options = q.Options,
                    Type = q.Type,
                    ImageUrl = q.ImageUrl,
                    Unit = q.Unit,
                    CorrectAnswer = q.CorrectAnswer,
                    UserAnswer = userAnswer,
                    IsCorrect = isCorrect,
                    Credit = Math.Round(credit, 3),
                    Explanation = q.Explanation,
                    Seconds = secondsByQuestion.GetValueOrDefault(q.Id)
                };
            }).ToList();
        }

        // -----------------------------
        // 7. GET ALL QUIZZES (Admin)
        // -----------------------------
        [HttpGet("all")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllQuizzes(
            [FromQuery] Guid? levelId,
            [FromQuery] Guid? subjectId,
            [FromQuery] bool? isActive)
        {
            var query = _db.Quizzes
                .Include(q => q.Level)
                .Include(q => q.Subject)
                .Include(q => q.Questions)
                .Where(q => q.OwnerTeacherId == null)
                .AsQueryable();

            if (levelId.HasValue)
                query = query.Where(q => q.LevelId == levelId.Value);

            if (subjectId.HasValue)
                query = query.Where(q => q.SubjectId == subjectId.Value);

            if (isActive.HasValue)
                query = query.Where(q => q.IsActive == isActive.Value);

            var quizzes = await query
                .OrderBy(q => q.Title.ToLower())
                .Select(q => new {
                    q.Id,
                    q.Title,
                    q.DurationMinutes,
                    q.IsActive,
                    q.CreatedAt,
                    q.ChapterId,
                    q.SerieId,
                    LevelId = q.LevelId,
                    SubjectId = q.SubjectId,
                    QuestionsCount = q.Questions.Count
                })
                .ToListAsync();

            return Ok(quizzes);
        }

        // -----------------------------
        // 8. GET ALL QUESTIONS (Admin)
        // -----------------------------
        [HttpGet("questions-all")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllQuestions(
            [FromQuery] Guid? quizId,
            [FromQuery] Guid? levelId,
            [FromQuery] Guid? subjectId)
        {
            var query = _db.Questions
                .Include(q => q.Quiz)
                .ThenInclude(z => z.Level)
                .Include(q => q.Quiz)
                .ThenInclude(z => z.Subject)
                .Where(q => q.Quiz.OwnerTeacherId == null)
                .AsQueryable();

            if (quizId.HasValue)
                query = query.Where(q => q.QuizId == quizId.Value);

            if (levelId.HasValue)
                query = query.Where(q => q.Quiz.LevelId == levelId.Value);

            if (subjectId.HasValue)
                query = query.Where(q => q.Quiz.SubjectId == subjectId.Value);

            var questions = await query
                .OrderBy(q => q.Quiz.Title.ToLower())
                .Select(q => new {
                    q.Id,
                    q.Statement,
                    q.Type,
                    q.Options,
                    q.CorrectAnswer,
                    q.Explanation,
                    q.Points,
                    q.ImageUrl,
                    q.Unit,
                    q.Tolerance,
                    QuizId = q.QuizId,
                    LevelId = q.Quiz.LevelId,
                    SubjectId = q.Quiz.SubjectId
                })
                .ToListAsync();

            return Ok(questions);
        }
    }
}