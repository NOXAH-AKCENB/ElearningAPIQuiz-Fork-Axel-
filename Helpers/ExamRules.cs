using ElearningAPI.Models.Exams;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Helpers
{
    public static class ExamRules
    {
        public static string TypeLabel(ExamType t) => t switch
        {
            ExamType.BEPC => "BEPC",
            ExamType.Probatoire => "Probatoire",
            ExamType.Baccalaureat => "Baccalauréat",
            ExamType.GceOLevel => "GCE Ordinary Level",
            ExamType.GceALevel => "GCE Advanced Level",
            _ => "Examen blanc",
        };

        public static bool IsGce(ExamType t) => t is ExamType.GceOLevel or ExamType.GceALevel;
        public static bool IsAdvanced(ExamType t) => t == ExamType.GceALevel;
        /// <summary>Barème d'une classe anglophone : Lower / Upper Sixth = Advanced Level, sinon Ordinary Level.</summary>
        public static bool IsAdvancedLevel(string levelName) => levelName.Contains("Sixth", StringComparison.OrdinalIgnoreCase);
        public static int DefaultMinPasses(ExamType t) => t == ExamType.GceALevel ? 2 : 4;

        /// <summary>
        /// Note GCE d'après le pourcentage. Ordinary Level : A, B, C (réussite), D, E, U.
        /// Advanced Level : A à E (réussite), O (Ordinary pass), F. Seuils indicatifs : à ajuster selon le barème du GCE Board.
        /// </summary>
        public static string GceGrade(float percent, bool advanced)
        {
            if (advanced)
                return percent >= 80 ? "A" : percent >= 70 ? "B" : percent >= 60 ? "C" : percent >= 50 ? "D" : percent >= 40 ? "E" : percent >= 30 ? "O" : "F";
            return percent >= 75 ? "A" : percent >= 60 ? "B" : percent >= 50 ? "C" : percent >= 40 ? "D" : percent >= 30 ? "E" : "U";
        }

        public static bool IsGcePass(string grade, bool advanced) =>
            advanced ? grade is "A" or "B" or "C" or "D" or "E" : grade is "A" or "B" or "C";

        /// <summary>Note GCE d'un quiz passé dans une classe anglophone (null pour une classe francophone).</summary>
        public static string? GradeFor(ElearningAPI.Models.School.Level level, float percent) =>
            level.System == ElearningAPI.Models.School.Level.SystemEn ? GceGrade(percent, IsAdvancedLevel(level.Name)) : null;

        /// <summary>Nombre de matières réussies d'une composition GCE (une matière non composée n'est pas réussie).</summary>
        public static int CountPasses(ExamType type, IEnumerable<float> score20s) =>
            score20s.Count(s => IsGcePass(GceGrade(s * 5, IsAdvanced(type)), IsAdvanced(type)));

        /// <summary>Mention selon la moyenne sur 20 (en dessous de la barre d'admission : ajourné).</summary>
        public static string Mention(float average20, float passMark)
        {
            if (average20 < passMark) return "Ajourné";
            if (average20 >= 16) return "Très bien";
            if (average20 >= 14) return "Bien";
            if (average20 >= 12) return "Assez bien";
            return "Passable";
        }

        /// <summary>Retire des examens blancs les épreuves (et leurs notes) basées sur ces quiz, avant leur suppression.</summary>
        public static async Task RemovePartsOfQuizzesAsync(AppDbContext db, IQueryable<Guid> quizIds)
        {
            var partIds = await db.MockExamParts.Where(p => quizIds.Contains(p.QuizId)).Select(p => p.Id).ToListAsync();
            if (partIds.Count == 0) return;
            await db.MockExamPartResults.Where(r => partIds.Contains(r.PartId)).ExecuteDeleteAsync();
            await db.MockExamParts.Where(p => partIds.Contains(p.Id)).ExecuteDeleteAsync();
        }

        /// <summary>Supprime les examens blancs d'une classe (compositions et notes comprises).</summary>
        public static async Task RemoveExamsOfLevelAsync(AppDbContext db, Guid levelId)
        {
            var examIds = await db.MockExams.Where(e => e.LevelId == levelId).Select(e => e.Id).ToListAsync();
            if (examIds.Count == 0) return;
            await db.MockExamAttempts.Where(a => examIds.Contains(a.MockExamId)).ExecuteDeleteAsync();
            await db.MockExams.Where(e => examIds.Contains(e.Id)).ExecuteDeleteAsync();
        }

        /// <summary>Note sur 20 à partir du score d'un quiz (pourcentage).</summary>
        public static float Score20(float percent) => (float)Math.Round(Math.Clamp(percent, 0, 100) / 5.0, 2);

        /// <summary>
        /// Moyenne pondérée sur 20 : somme(note × coefficient) / somme(coefficients).
        /// Une matière non composée compte 0.
        /// </summary>
        public static float Average20(IEnumerable<(float Coefficient, float? Score20)> subjects)
        {
            var list = subjects.ToList();
            var total = list.Sum(s => s.Coefficient);
            if (total <= 0) return 0;
            return (float)Math.Round(list.Sum(s => s.Coefficient * (s.Score20 ?? 0)) / total, 2);
        }
    }
}
