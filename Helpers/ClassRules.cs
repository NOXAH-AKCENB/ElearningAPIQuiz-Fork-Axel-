using System.Security.Cryptography;
using ElearningAPI.Models.Classes;

namespace ElearningAPI.Helpers
{
    public static class ClassRules
    {
        public const int MaxClassesPerTeacher = 20;
        public const int MaxMembersPerClass = 300;
        public const int MaxClassesPerStudent = 10;

        private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // sans 0/O/1/I

        public static string NewJoinCode()
        {
            Span<char> c = stackalloc char[8];
            for (var i = 0; i < c.Length; i++) c[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            return new string(c);
        }

        public static string NormalizeCode(string? code) =>
            new string((code ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

        public static string DisplayName(string name, string? first) =>
            string.IsNullOrWhiteSpace(first) ? name : $"{first.Trim()} {name}".Trim();

        public const string Todo = "todo", Overdue = "overdue", Done = "done", DoneLate = "done_late";

        public record Completion(string Status, float? Best, int Attempts, DateTime? SubmittedAt);

        /// <summary>
        /// État d'un élève pour un devoir : il compte les résultats obtenus après l'attribution du devoir.
        /// « Rendu » = date du premier essai ; en retard s'il dépasse la date limite.
        /// </summary>
        public static Completion Evaluate(Assignment a, IEnumerable<(float Value, DateTime TakenAt)> scores, DateTime now)
        {
            var mine = scores.Where(s => s.TakenAt >= a.CreatedAt).OrderBy(s => s.TakenAt).ToList();
            if (mine.Count == 0)
                return new Completion(a.DueAt != null && a.DueAt < now ? Overdue : Todo, null, 0, null);
            var first = mine[0].TakenAt;
            var late = a.DueAt != null && first > a.DueAt;
            return new Completion(late ? DoneLate : Done, mine.Max(s => s.Value), mine.Count, first);
        }

        /// <summary>Énoncé lisible : un trou devient « ____ » (pas de réponse dans une liste).</summary>
        public static string PlainStatement(string statement) =>
            FillBlanksHelper.Marker.Replace(statement ?? "", "____");
    }
}
