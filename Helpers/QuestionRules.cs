using System.Text.Json;
using ElearningAPI.Models.Quiz;

namespace ElearningAPI.Helpers
{
    /// <summary>
    /// Règles de validation des questions selon leur type (création, modification, import).
    /// Normalise aussi les champs (options d'un Vrai/Faux, tableau JSON des bonnes réponses…).
    /// </summary>
    public static class QuestionRules
    {
        public const string ImagePrefix = "/Uploads/QuestionImages/";
        public static readonly string[] TrueFalseOptions = { "Vrai", "Faux" };

        /// <summary>Champs d'une question soumise par l'admin ; Validate les normalise en place.</summary>
        public class Fields
        {
            public string? Statement { get; set; }
            public QuestionType Type { get; set; }
            public List<string> Options { get; set; } = new();
            public string CorrectAnswer { get; set; } = "";
            public string? ImageUrl { get; set; }
            public string? Unit { get; set; }
            public double? Tolerance { get; set; }
        }

        /// <summary>Renvoie un message d'erreur, ou null si la question est valide (champs normalisés).</summary>
        public static string? Validate(Fields f)
        {
            if (string.IsNullOrWhiteSpace(f.Statement)) return "L'énoncé est obligatoire.";

            var imageUrl = string.IsNullOrWhiteSpace(f.ImageUrl) ? null : f.ImageUrl.Trim();
            if (imageUrl != null && (!imageUrl.StartsWith(ImagePrefix, StringComparison.Ordinal) || imageUrl.Contains("..")))
                return "Image invalide : envoie-la via l'upload.";

            var type = f.Type;
            var options = (f.Options ?? new()).Select(o => (o ?? "").Trim()).ToList();
            var correctAnswer = (f.CorrectAnswer ?? "").Trim();
            var unit = f.Unit;
            var tolerance = f.Tolerance;

            switch (type)
            {
                case QuestionType.QCM:
                    if (options.Count < 2 || options.Count > 6) return "Un QCM a entre 2 et 6 propositions.";
                    if (options.Any(string.IsNullOrEmpty)) return "Toutes les propositions doivent être remplies.";
                    if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count) return "Les propositions doivent être différentes.";
                    if (!options.Contains(correctAnswer)) return "La bonne réponse doit être l'une des propositions.";
                    break;

                case QuestionType.TrueFalse:
                    if (!TrueFalseOptions.Contains(correctAnswer, StringComparer.OrdinalIgnoreCase)) return "La bonne réponse doit être Vrai ou Faux.";
                    correctAnswer = TrueFalseOptions.First(o => o.Equals(correctAnswer, StringComparison.OrdinalIgnoreCase));
                    options = TrueFalseOptions.ToList();
                    break;

                case QuestionType.MultipleChoice:
                    if (options.Count < 3 || options.Count > 8) return "Une question à réponses multiples a entre 3 et 8 propositions.";
                    if (options.Any(string.IsNullOrEmpty)) return "Toutes les propositions doivent être remplies.";
                    if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count) return "Les propositions doivent être différentes.";
                    var good = AnswerMatcher.ParseList(correctAnswer);
                    if (good == null || good.Count == 0) return "Coche au moins une bonne réponse.";
                    if (good.Any(g => !options.Contains(g)) || good.Distinct().Count() != good.Count) return "Les bonnes réponses doivent être des propositions.";
                    if (good.Count == options.Count) return "Toutes les propositions ne peuvent pas être correctes.";
                    correctAnswer = JsonSerializer.Serialize(options.Where(good.Contains).ToList());
                    break;

                case QuestionType.Numeric:
                    if (!AnswerMatcher.TryParseNumber(correctAnswer, out var expected, out var rest) || rest.Length > 0)
                        return "La bonne réponse doit être un nombre (sans unité : elle se règle à part).";
                    correctAnswer = expected.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (tolerance is < 0 || tolerance is double t && (double.IsNaN(t) || double.IsInfinity(t))) return "La tolérance doit être un nombre positif ou nul.";
                    tolerance ??= 0;
                    unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
                    if (unit != null && unit.Length > 20) return "L'unité est trop longue (20 caractères maximum).";
                    options = new List<string>();
                    break;

                case QuestionType.Matching:
                case QuestionType.DragDrop:
                {
                    var pairs = AnswerMatcher.ParsePairs(correctAnswer);
                    if (pairs == null || pairs.Any(p => p == null || p.Count != 2)) return "Renseigne les paires à relier.";
                    pairs = pairs.Select(p => new List<string> { (p[0] ?? "").Trim(), (p[1] ?? "").Trim() }).ToList();
                    if (pairs.Count < 2 || pairs.Count > 8) return "Une association comporte entre 2 et 8 paires.";
                    if (pairs.Any(p => p[0].Length == 0 || p[1].Length == 0)) return "Les deux côtés de chaque paire doivent être remplis.";
                    if (pairs.Any(p => p[0].Length > 200 || p[1].Length > 200)) return "Un élément est trop long (200 caractères maximum).";
                    if (pairs.Select(p => AnswerMatcher.Normalize(p[0]).ToLowerInvariant()).Distinct().Count() != pairs.Count) return "Les éléments de gauche doivent être différents.";
                    if (pairs.Select(p => AnswerMatcher.Normalize(p[1]).ToLowerInvariant()).Distinct().Count() != pairs.Count) return "Les éléments de droite doivent être différents.";
                    correctAnswer = JsonSerializer.Serialize(pairs);
                    options = pairs.Select(p => p[0]).Concat(pairs.Select(p => p[1])).ToList();   // gauche puis droite, dans l'ordre juste
                    break;
                }

                case QuestionType.Ordering:
                    if (options.Count < 3 || options.Count > 8) return "Un classement a entre 3 et 8 éléments.";
                    if (options.Any(string.IsNullOrEmpty)) return "Tous les éléments doivent être remplis.";
                    if (options.Any(o => o.Length > 200)) return "Un élément est trop long (200 caractères maximum).";
                    if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count) return "Les éléments doivent être différents.";
                    correctAnswer = JsonSerializer.Serialize(options);                              // Options = le bon ordre
                    break;

                case QuestionType.FreeText:
                {
                    var accepted = correctAnswer.StartsWith('[') ? AnswerMatcher.ParseList(correctAnswer) : new List<string> { correctAnswer };
                    if (accepted == null) return "Réponses acceptées invalides.";
                    accepted = accepted.Select(a => (a ?? "").Trim()).Where(a => a.Length > 0).ToList();
                    if (accepted.Count == 0) return "Indique au moins une réponse acceptée.";
                    if (accepted.Count > 10) return "10 réponses acceptées au plus.";
                    if (accepted.Any(a => a.Length > 200)) return "Une réponse acceptée est trop longue (200 caractères maximum).";
                    accepted = accepted.GroupBy(AnswerMatcher.TextKey).Select(g => g.First()).ToList();
                    correctAnswer = JsonSerializer.Serialize(accepted);
                    options = new List<string>();
                    break;
                }

                case QuestionType.FillBlanks:
                {
                    var blanks = FillBlanksHelper.Extract(f.Statement ?? "");
                    if (blanks.Count < 1 || blanks.Count > 8) return "Un texte à trous comporte entre 1 et 8 trous : écris-les {{réponse}} dans l'énoncé.";
                    if (blanks.Any(b => b.Count == 0)) return "Un trou est vide.";
                    if (blanks.Any(b => b.Any(a => a.Length > 100))) return "Une réponse de trou est trop longue (100 caractères maximum).";
                    var distractors = options.Where(o => o.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (distractors.Count > 6) return "6 mots intrus au plus.";
                    if (distractors.Any(o => o.Length > 100)) return "Un mot intrus est trop long (100 caractères maximum).";
                    var all = blanks.SelectMany(b => b).Select(AnswerMatcher.TextKey).ToHashSet();
                    if (distractors.Any(o => all.Contains(AnswerMatcher.TextKey(o)))) return "Un mot intrus est aussi une bonne réponse.";
                    correctAnswer = JsonSerializer.Serialize(blanks);
                    options = distractors;
                    break;
                }

                default:
                    return "Type de question inconnu.";
            }

            if (type != QuestionType.Numeric) { unit = null; tolerance = null; }
            f.Statement = f.Statement.Trim();
            f.Options = options;
            f.CorrectAnswer = correctAnswer;
            f.ImageUrl = imageUrl;
            f.Unit = unit;
            f.Tolerance = tolerance;
            return null;
        }
    }
}
