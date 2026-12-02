using System.Text.RegularExpressions;

namespace ElearningAPI.Helpers
{
    /// <summary>
    /// Comparaison réponse élève / bonne réponse.
    /// Les propositions peuvent contenir des formules LaTeX ($\Delta$ vs $\delta$, $X$ vs $x$) :
    /// dans ce cas la casse compte. Pour du texte simple, la comparaison reste insensible à la casse
    /// (comportement historique). Les espaces multiples sont ignorés.
    /// </summary>
    public static class AnswerMatcher
    {
        private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

        public static string Normalize(string? value) => Spaces.Replace((value ?? string.Empty).Trim(), " ");

        public static bool Matches(string? correct, string? given)
        {
            var a = Normalize(correct);
            var b = Normalize(given);
            if (a.Length == 0 || b.Length == 0) return false;
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;

            var hasMath = a.Contains('$') || a.Contains('\\') || b.Contains('$') || b.Contains('\\');
            return !hasMath && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
