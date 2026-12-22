using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PlayniteToolkit
{
    internal class SteamTitle
    {
        public int AppId;
        public string Name;
    }

    internal class TitleResult
    {
        public int AppId;       // 0 = nothing close enough
        public string Name;     // Steam's title
        public bool Sure;       // same but for case, punctuation, "the", II vs 2 or an edition name
        public bool Exact;      // as Sure, without the edition name difference
    }

    /// <summary>
    /// Finds a game on Steam by title. Same words, give or take an edition name = sure. Extra words or a
    /// small spelling difference = close, for the user to confirm. A different word or number is no match.
    /// </summary>
    internal static class TitleMatch
    {
        private static readonly string[] Roman = { "ii", "iii", "iv", "vi", "vii", "viii", "ix", "xi", "xii", "xiii", "xiv", "xv" };
        private static readonly string[] Arabic = { "2", "3", "4", "6", "7", "8", "9", "11", "12", "13", "14", "15" };

        private const string Editions = @"\b((collector'?s?|definitive|deluxe|complete|ultimate|enhanced|special|gold|goty|" +
            @"premium|anniversary|standard|game of the year)\s+edition|game of the year|goty)\b";

        private const string NotTheGame = @"\b(demo|dlc|soundtrack|playtest|prologue|art ?book|wallpapers?|season pass)\b";

        private static List<string> Words(string name)
        {
            var text = Regex.Replace(name ?? "", "[™®©℠]", "").Normalize(NormalizationForm.FormKD).ToLowerInvariant().Replace("&", " and ");
            text = Regex.Replace(text, @"\p{Mn}", "").Replace("'", "").Replace("’", "");
            var words = new List<string>();
            foreach (Match match in Regex.Matches(text, @"[\p{L}\p{N}]+"))
            {
                var word = match.Value;
                if (word == "the" || word == "a" || word == "an")
                {
                    continue;
                }

                var i = Array.IndexOf(Roman, word);
                words.Add(i < 0 ? word : Arabic[i]);
            }

            return words;
        }

        private static string WithoutEdition(string name)
        {
            return Regex.Replace((name ?? "").Replace("’", "'"), Editions, " ", RegexOptions.IgnoreCase);
        }

        /// <summary>Letters to add, remove or swap to turn one text into the other.</summary>
        private static int Distance(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (var i = 1; i <= a.Length; i++)
            {
                var diagonal = row[0];
                row[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var above = row[j];
                    row[j] = Math.Min(Math.Min(above + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonal = above;
                }
            }

            return row[b.Length];
        }

        private static bool SameWord(string a, string b)
        {
            return a == b || (Math.Min(a.Length, b.Length) >= 5 && Distance(a, b) <= 1);
        }

        /// <summary>0 = not the same game, 2 = exact, in between = close.</summary>
        public static double Score(string mine, string steam)
        {
            var a = Words(mine);
            var b = Words(steam);
            if (a.Count == 0 || b.Count == 0)
            {
                return 0;
            }

            if (string.Join("", a.ToArray()) == string.Join("", b.ToArray()))
            {
                return 2;
            }

            // a demo, DLC or soundtrack is never the game, unless my title says so too
            if (Regex.IsMatch(steam, NotTheGame, RegexOptions.IgnoreCase) && !Regex.IsMatch(mine, NotTheGame, RegexOptions.IgnoreCase))
            {
                return 0;
            }

            var x = Words(WithoutEdition(mine));
            var y = Words(WithoutEdition(steam));
            if (x.Count == 0 || y.Count == 0 ||
                !x.Where(w => w.All(char.IsDigit)).OrderBy(w => w).SequenceEqual(y.Where(w => w.All(char.IsDigit)).OrderBy(w => w)))
            {
                return 0; // a different number is a different game
            }

            var joinedX = string.Join("", x.ToArray());
            var joinedY = string.Join("", y.ToArray());
            if (joinedX == joinedY)
            {
                return 1.5;
            }

            var shorter = x.Count <= y.Count ? x : y;
            var longer = x.Count <= y.Count ? y : x;
            var left = longer.ToList();
            var allFound = true;
            foreach (var word in shorter)
            {
                var i = left.FindIndex(w => SameWord(word, w));
                if (i < 0)
                {
                    allFound = false;
                    break;
                }

                left.RemoveAt(i);
            }

            var share = 2.0 * shorter.Count / (x.Count + y.Count);
            if (allFound && share >= 0.7)
            {
                return share;
            }

            // spelled or spaced a little differently
            return Math.Min(joinedX.Length, joinedY.Length) >= 8 && Distance(joinedX, joinedY) <= 2 ? 0.75 : 0;
        }

        /// <summary>Searches from the full title to shorter ones, because Steam only returns titles with every word typed.</summary>
        public static IEnumerable<string> Queries(string name)
        {
            var clean = Regex.Replace(Regex.Replace(name ?? "", "[™®©℠]", ""), @"\s*\([^)]*\)\s*$", "");
            var plain = WithoutEdition(clean);
            var head = Regex.Split(plain, @":| - | – | — ")[0];
            var all = new[]
            {
                clean,
                Regex.Replace(plain, @"\b(the|a|an)\b", " ", RegexOptions.IgnoreCase),
                head,
                string.Join(" ", Regex.Split(head.Trim(), @"\s+").Take(2).ToArray()),
                // without the sequel number: "Portal II" is "Portal 2" on Steam (the score still checks numbers)
                Regex.Replace(head.Trim(), @"\s+(\d{1,2}|ii|iii|iv|v|vi|vii|viii|ix|x)$", "", RegexOptions.IgnoreCase)
            };
            return all.Select(q => Regex.Replace(q, @"[:\-–—_\s]+", " ").Trim())
                .Where(q => q.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>A title reduced to its words, so copies of a game compare as the same.</summary>
        public static string Key(string name)
        {
            return string.Join(" ", Words(name).ToArray());
        }

        public static TitleResult Find(string name, Func<string, List<SteamTitle>> search, Func<int, bool> rejected)
        {
            name = Util.LookupName(name);
            foreach (var query in Queries(name))
            {
                var best = search(query).Where(t => !rejected(t.AppId)).Select(t => new { Title = t, Score = Score(name, t.Name) })
                    .Where(t => t.Score > 0).OrderByDescending(t => t.Score).FirstOrDefault();
                if (best != null)
                {
                    return new TitleResult { AppId = best.Title.AppId, Name = best.Title.Name, Sure = best.Score >= 1.5, Exact = best.Score >= 2 };
                }
            }

            return new TitleResult();
        }
    }
}
