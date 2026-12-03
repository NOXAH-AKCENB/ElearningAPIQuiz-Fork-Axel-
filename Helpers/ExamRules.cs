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
            _ => "Examen blanc",
        };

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
