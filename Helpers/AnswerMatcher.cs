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

        /// <summary>Correction d'une réponse selon le type de la question (juste = crédit complet).</summary>
        public static bool Matches(Question q, string? given) => Grade(q, given) >= 1 - 1e-9;

        /// <summary>
        /// Crédit obtenu de 0 à 1. Les formats composés (association, classement, texte à trous) donnent des
        /// points partiels : part des paires, des positions ou des trous justes.
        /// </summary>
        public static double Grade(Question q, string? given) => q.Type switch
        {
            QuestionType.MultipleChoice => MatchesMultiple(q.CorrectAnswer, given) ? 1 : 0,
            QuestionType.Numeric => MatchesNumeric(q.CorrectAnswer, q.Tolerance, q.Unit, given) ? 1 : 0,
            QuestionType.Matching or QuestionType.DragDrop => GradePairs(q.CorrectAnswer, given),
            QuestionType.Ordering => GradeOrder(q.CorrectAnswer, given),
            QuestionType.FreeText => GradeFreeText(q.CorrectAnswer, given),
            QuestionType.FillBlanks => GradeBlanks(q.CorrectAnswer, given),
            _ => Matches(q.CorrectAnswer, given) ? 1 : 0,
        };

        private static readonly string AccentFrom = "àáâãäåçèéêëìíîïñòóôõöùúûüýÿœæ";
        private static readonly string AccentTo   = "aaaaaaceeeeiiiinooooouuuuyyoa";

        /// <summary>Clé de comparaison d'une saisie libre : casse, accents, ponctuation de bord et espaces ignorés (formules LaTeX : casse conservée).</summary>
        public static string TextKey(string? value)
        {
            var t = Normalize(value);
            if (t.Contains('$') || t.Contains('\\')) return t;
            var sb = new System.Text.StringBuilder(t.Length);
            foreach (var ch in t.ToLowerInvariant())
            {
                var i = AccentFrom.IndexOf(ch);
                sb.Append(i >= 0 ? AccentTo[i] : ch);
            }
            return Spaces.Replace(sb.ToString().Trim(' ', '.', ',', ';', ':', '!', '?', '"', '\'', '«', '»', '\u2019'), " ");
        }

        public static List<List<string>>? ParsePairs(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonSerializer.Deserialize<List<List<string>>>(json); }
            catch (JsonException) { return null; }
        }

        private static double GradePairs(string? correctJson, string? givenJson)
        {
            var correct = ParsePairs(correctJson);
            var given = ParsePairs(givenJson);
            if (correct == null || correct.Count == 0 || given == null) return 0;
            var expected = correct.Where(p => p.Count == 2).ToDictionary(p => Key(p[0]), p => Key(p[1]));
            var seen = new HashSet<string>();
            var good = 0;
            foreach (var p in given)
            {
                if (p == null || p.Count != 2) continue;
                var left = Key(p[0]);
                if (!seen.Add(left)) return 0;                       // un même élément relié deux fois : réponse invalide
                if (expected.TryGetValue(left, out var right) && right == Key(p[1])) good++;
            }
            return expected.Count == 0 ? 0 : (double)good / expected.Count;
        }

        private static double GradeOrder(string? correctJson, string? givenJson)
        {
            var correct = ParseList(correctJson);
            var given = ParseList(givenJson);
            if (correct == null || correct.Count == 0 || given == null || given.Count != correct.Count) return 0;
            var good = 0;
            for (var i = 0; i < correct.Count; i++) if (Key(correct[i]) == Key(given[i])) good++;
            return (double)good / correct.Count;
        }

        private static double GradeFreeText(string? correctJson, string? given)
        {
            var accepted = ParseList(correctJson);
            if (accepted == null || string.IsNullOrWhiteSpace(given)) return 0;
            var key = TextKey(given);
            return key.Length > 0 && accepted.Any(a => TextKey(a) == key) ? 1 : 0;
        }

        /// <summary>CorrectAnswer d'un texte à trous : tableau (un par trou) de tableaux de réponses acceptées.</summary>
        public static List<List<string>>? ParseBlanks(string? json) => ParsePairs(json);

        private static double GradeBlanks(string? correctJson, string? givenJson)
        {
            var blanks = ParseBlanks(correctJson);
            var given = ParseList(givenJson);
            if (blanks == null || blanks.Count == 0 || given == null) return 0;
            var good = 0;
            for (var i = 0; i < blanks.Count && i < given.Count; i++)
            {
                var key = TextKey(given[i]);
                if (key.Length > 0 && blanks[i].Any(a => TextKey(a) == key)) good++;
            }
            return (double)good / blanks.Count;
        }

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
