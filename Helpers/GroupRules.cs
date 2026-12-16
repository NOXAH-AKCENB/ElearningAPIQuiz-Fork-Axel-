using ElearningAPI.Models.Groups;

namespace ElearningAPI.Helpers
{
    public static class GroupRules
    {
        public const int MaxOwnedPerStudent = 3;
        public const int MaxGroupsPerStudent = 10;
        public const int MaxMembers = 30;
        public const int MaxActivities = 30;
        public const int MaxPostLength = 500;
        /// <summary>Anti-spam : au plus N messages par fenêtre glissante.</summary>
        public const int PostsPerWindow = 10;
        public static readonly TimeSpan PostWindow = TimeSpan.FromMinutes(10);
        /// <summary>Nombre de signalements distincts à partir duquel un message est masqué automatiquement.</summary>
        public const int AutoHideReports = 3;

        /// <summary>Nom visible des autres élèves : prénom + initiale du nom (jamais le nom complet).</summary>
        public static string PublicName(string name, string? first)
        {
            name = (name ?? "").Trim(); first = first?.Trim();
            if (string.IsNullOrEmpty(first))
            {
                var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return "Élève";
                return parts.Length == 1 ? parts[0] : $"{parts[0]} {char.ToUpperInvariant(parts[1][0])}.";
            }
            return string.IsNullOrEmpty(name) ? first : $"{first} {char.ToUpperInvariant(name[0])}.";
        }

        /// <summary>Résultats d'un élève à une activité : meilleure note et nombre d'essais depuis la création de l'activité.</summary>
        public static (float? Best, int Attempts, DateTime? First) Result(GroupActivity a, IEnumerable<(float Value, DateTime TakenAt)> scores)
        {
            var mine = scores.Where(s => s.TakenAt >= a.CreatedAt).OrderBy(s => s.TakenAt).ToList();
            return mine.Count == 0 ? (null, 0, null) : (mine.Max(s => s.Value), mine.Count, mine[0].TakenAt);
        }
    }
}
