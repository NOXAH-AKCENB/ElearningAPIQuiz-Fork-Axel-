using ElearningAPI.Models.School;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Helpers
{
    public static class SerieRules
    {
        /// <summary>Série d'un contenu (quiz, épreuve, chapitre) : facultative, mais de la bonne classe.</summary>
        public static async Task<string?> CheckContentAsync(AppDbContext db, Guid? serieId, Guid levelId, Guid? subjectId = null)
        {
            if (subjectId != null)
            {
                // Une matière propre à un sous-système (fr / en) ne peut pas être rattachée à une classe de l'autre.
                var subject = await db.Subjects.AsNoTracking().Where(s => s.Id == subjectId).Select(s => new { s.Name, s.System }).FirstOrDefaultAsync();
                var levelSystem = await db.Levels.AsNoTracking().Where(l => l.Id == levelId).Select(l => l.System).FirstOrDefaultAsync();
                if (subject != null && subject.System != "" && levelSystem != null && subject.System != levelSystem)
                    return $"La matière « {subject.Name} » appartient au sous-système {(subject.System == Level.SystemEn ? "anglophone" : "francophone")}, pas à celui de cette classe.";
            }
            if (serieId == null) return null;
            var serie = await db.Series.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serieId);
            if (serie == null) return "Série introuvable.";
            if (serie.LevelId != levelId) return "Cette série n'appartient pas à la classe choisie.";
            if (subjectId != null)
            {
                // Une série qui déclare ses matières n'accepte que celles-là.
                var declared = await db.SerieSubjects.AsNoTracking().Where(x => x.SerieId == serieId).Select(x => x.SubjectId).ToListAsync();
                if (declared.Count > 0 && !declared.Contains(subjectId.Value))
                {
                    var name = await db.Subjects.AsNoTracking().Where(s => s.Id == subjectId).Select(s => s.Name).FirstOrDefaultAsync();
                    return $"La matière « {name} » ne fait pas partie de la série « {serie.Name} ».";
                }
            }
            return null;
        }

        /// <summary>
        /// Série d'un élève : obligatoire si la classe en possède, interdite sinon.
        /// Renvoie la série (ou null) ou un message d'erreur.
        /// </summary>
        public static async Task<(Serie? Serie, string? Error)> ResolveForStudentAsync(AppDbContext db, Guid levelId, Guid? serieId)
        {
            var hasSeries = await db.Series.AnyAsync(s => s.LevelId == levelId);
            if (!hasSeries)
                return serieId == null ? (null, null) : (null, "Cette classe n'a pas de série.");
            if (serieId == null) return (null, "Choisis ta série.");
            var serie = await db.Series.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serieId && s.LevelId == levelId);
            return serie == null ? (null, "Série inconnue pour cette classe.") : (serie, null);
        }

        public static string ClassLabel(Level level, Serie? serie) => serie == null ? level.Name : $"{level.Name} {serie.Name}";
    }
}
