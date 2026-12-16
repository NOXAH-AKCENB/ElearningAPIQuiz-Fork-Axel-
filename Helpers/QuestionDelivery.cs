using System.Text.RegularExpressions;
using ElearningAPI.Models.Quiz;

namespace ElearningAPI.Helpers
{
    /// <summary>Lecture des trous d'un texte à trous : {{réponse}} ou {{réponse|variante|…}}.</summary>
    public static class FillBlanksHelper
    {
        public static readonly Regex Marker = new(@"\{\{(.*?)\}\}", RegexOptions.Compiled | RegexOptions.Singleline);

        /// <summary>Réponses acceptées de chaque trou, dans l'ordre de l'énoncé.</summary>
        public static List<List<string>> Extract(string statement) =>
            Marker.Matches(statement)
                .Select(m => m.Groups[1].Value.Split('|').Select(a => a.Trim()).Where(a => a.Length > 0).ToList())
                .ToList();

        /// <summary>Énoncé donné à l'élève : chaque trou devient {{}} (les réponses ne sortent jamais de l'API avant correction).</summary>
        public static string Mask(string statement) => Marker.Replace(statement, "{{}}");
    }

    /// <summary>
    /// Forme sous laquelle une question est envoyée à l'élève avant qu'il réponde :
    /// pas de fuite de la solution (ordre, paires, trous) et éléments mélangés.
    /// </summary>
    public static class QuestionDelivery
    {
        public static (string Statement, List<string> Options) Present(QuestionType type, string statement, List<string> options, string correctAnswer)
        {
            switch (type)
            {
                case QuestionType.Matching:
                case QuestionType.DragDrop:
                {
                    // Options stockées : éléments de gauche puis de droite, dans l'ordre juste. On garde la gauche, on mélange la droite.
                    var n = options.Count / 2;
                    var lefts = options.Take(n).ToList();
                    var rights = Shuffle(options.Skip(n).ToList(), avoidSame: true);
                    return (statement, lefts.Concat(rights).ToList());
                }
                case QuestionType.Ordering:
                    return (statement, Shuffle(options, avoidSame: true));
                case QuestionType.FreeText:
                    return (statement, new List<string>());
                case QuestionType.FillBlanks:
                {
                    var bank = new List<string>();
                    if (options.Count > 0)
                    {
                        bank.AddRange(options);
                        bank.AddRange(FillBlanksHelper.Extract(statement).Select(b => b[0]));
                        bank = Shuffle(bank.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), avoidSame: false);
                    }
                    return (FillBlanksHelper.Mask(statement), bank);
                }
                default:
                    return (statement, options);
            }
        }

        private static List<string> Shuffle(List<string> items, bool avoidSame)
        {
            var result = items.ToList();
            if (result.Count < 2) return result;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(result));
                if (!avoidSame || !result.SequenceEqual(items)) break;
            }
            return result;
        }
    }
}
