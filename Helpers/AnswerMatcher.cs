using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ElearningAPI.Models.Quiz;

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

        /// <summary>Correction d'une réponse selon le type de la question.</summary>
        public static bool Matches(Question q, string? given) => q.Type switch
        {
            QuestionType.MultipleChoice => MatchesMultiple(q.CorrectAnswer, given),
            QuestionType.Numeric => MatchesNumeric(q.CorrectAnswer, q.Tolerance, q.Unit, given),
            _ => Matches(q.CorrectAnswer, given),
        };

        private static string Key(string value)
        {
            var t = Normalize(value);
            return t.Contains('$') || t.Contains('\\') ? t : t.ToLowerInvariant();
        }

        /// <summary>Lit un tableau JSON de propositions (réponse élève ou bonne réponse). Null si invalide.</summary>
        public static List<string>? ParseList(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonSerializer.Deserialize<List<string>>(json); }
            catch (JsonException) { return null; }
        }

        /// <summary>Plusieurs bonnes réponses : il faut cocher exactement les bonnes propositions.</summary>
        public static bool MatchesMultiple(string? correctJson, string? givenJson)
        {
            var correct = ParseList(correctJson);
            var given = ParseList(givenJson);
            if (correct == null || given == null || correct.Count == 0 || given.Count == 0) return false;
            var a = correct.Select(Key).ToHashSet(StringComparer.Ordinal);
            var b = given.Select(Key).ToHashSet(StringComparer.Ordinal);
            return a.SetEquals(b);
        }

        private static readonly Regex NumberWithUnit = new(
            @"^\s*([-+]?\s*\d+(?:[.,]\d+)?(?:\s*[eE][-+]?\d+)?)\s*(.*?)\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>Lit « 19,6 », « -3.5 m/s », « 1e3 »… Renvoie le nombre et le reste (l'unité saisie).</summary>
        public static bool TryParseNumber(string? input, out double value, out string unit)
        {
            value = 0; unit = "";
            if (string.IsNullOrWhiteSpace(input)) return false;
            var m = NumberWithUnit.Match(input.Replace('\u2212', '-').Replace('\u00A0', ' '));
            if (!m.Success) return false;
            var number = Regex.Replace(m.Groups[1].Value, @"\s+", "").Replace(',', '.');
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || double.IsNaN(value) || double.IsInfinity(value)) return false;
            unit = m.Groups[2].Value;
            return true;
        }

        public static string NormalizeUnit(string? unit) => (unit ?? "")
            .Trim().ToLowerInvariant()
            .Replace("\u00B2", "2").Replace("\u00B3", "3").Replace("\u00B7", ".").Replace(" ", "");

        /// <summary>
        /// Réponse numérique : écart absolu ≤ tolérance. Si l'élève écrit une unité, elle doit être la bonne ;
        /// s'il n'en écrit pas (l'unité est affichée à côté du champ), la valeur seule suffit.
        /// </summary>
        public static bool MatchesNumeric(string? correct, double? tolerance, string? expectedUnit, string? given)
        {
            if (!TryParseNumber(correct, out var expected, out _)) return false;
            if (!TryParseNumber(given, out var value, out var givenUnit)) return false;
            if (givenUnit.Length > 0 && NormalizeUnit(givenUnit) != NormalizeUnit(expectedUnit)) return false;
            var tol = Math.Max(0, tolerance ?? 0);
            return Math.Abs(value - expected) <= tol + 1e-9;
        }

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
