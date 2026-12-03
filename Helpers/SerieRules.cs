using ElearningAPI.Models.School;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Helpers
{
    public static class SerieRules
    {
        /// <summary>Série d'un contenu (quiz, épreuve, chapitre) : facultative, mais de la bonne classe.</summary>
        public static async Task<string?> CheckContentAsync(AppDbContext db, Guid? serieId, Guid levelId)
        {
            if (serieId == null) return null;
            var serie = await db.Series.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serieId);
            if (serie == null) return "Série introuvable.";
            return serie.LevelId == levelId ? null : "Cette série n'appartient pas à la classe choisie.";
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
