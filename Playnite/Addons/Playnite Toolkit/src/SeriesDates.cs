using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PlayniteToolkit
{
    /// <summary>One game, reduced to what the check needs.</summary>
    internal class CheckGame
    {
        public Guid Id;
        public string Name;
        public string Source;
        public string Date; // "2013", "2013-11", "2013-11-08" or null
        public List<string> Series = new List<string>();
    }

    internal class Finding
    {
        public string Text;
        public List<Guid> Ids = new List<Guid>();
    }

    /// <summary>The release date and series rules. Nothing here changes a game.</summary>
    internal static class SeriesDates
    {
        private static List<string> Words(string name)
        {
            var text = (name ?? string.Empty).ToLowerInvariant().Replace("&", " and ").Replace("'", "").Replace("’", "");
            return Regex.Split(text, @"[^\p{L}\p{Nd}]+").Where(w => w.Length > 0).ToList();
        }

        internal static string Key(string name)
        {
            return string.Join(" ", Words(name).ToArray());
        }

        private static string SeriesText(CheckGame g)
        {
            return g.Series.Count == 0 ? "no series" : string.Join(", ", g.Series.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray());
        }

        /// <summary>Two dates disagree only in the parts both of them have.</summary>
        private static bool DatesDiffer(string a, string b)
        {
            var length = Math.Min(a.Length, b.Length);
            return a.Substring(0, length) != b.Substring(0, length);
        }

        private static Finding Make(string text, IEnumerable<CheckGame> games)
        {
            return new Finding { Text = text, Ids = games.Select(g => g.Id).ToList() };
        }

        /// <summary>Copies of one game (same name) whose dates or series don't agree.</summary>
        public static List<Finding> Copies(List<CheckGame> games)
        {
            var found = new List<Finding>();
            foreach (var group in games.GroupBy(g => Key(g.Name)).Where(g => g.Key.Length > 0 && g.Count() > 1).OrderBy(g => g.Key))
            {
                var copies = group.ToList();
                var dated = copies.Where(g => g.Date != null).ToList();
                var dates = dated.Any(a => dated.Any(b => DatesDiffer(a.Date, b.Date)));
                var series = copies.Select(g => SeriesText(g).ToLowerInvariant()).Distinct().Count() > 1;
                if (!dates && !series)
                {
                    continue;
                }

                var lines = copies.Select(g => "    " + g.Source + ": "
                    + (dates ? (g.Date ?? "no date") : "") + (dates && series ? "  |  " : "") + (series ? SeriesText(g) : ""));
                var what = dates && series ? "dates and series differ" : (dates ? "release dates differ" : "series differ");
                found.Add(Make(copies[0].Name + " (" + what + ")\n" + string.Join("\n", lines.ToArray()), copies));
            }

            return found;
        }

        /// <summary>The name without subtitle and sequel number; "marked" says it had one of them.</summary>
        private static string Stem(string name, out bool marked)
        {
            var text = Regex.Replace(name ?? string.Empty, @"\s*\([^)]*\)\s*$", "");
            var head = Regex.Split(text, @":| - | – | — ")[0];
            marked = head.Length < text.Length;
            var words = Words(head);
            if (words.Count > 1 && Regex.IsMatch(words[words.Count - 1], @"^(\d{1,2}|ii|iii|iv|v|vi|vii|viii|ix|x|xi|xii|xiii|xiv|xv)$"))
            {
                words.RemoveAt(words.Count - 1);
                marked = true;
            }

            return string.Join(" ", words.ToArray());
        }

        /// <summary>Games with no series whose name suggests they belong to one.</summary>
        public static List<Finding> MissingSeries(List<CheckGame> games)
        {
            // names where some copy already has a series are reported by Copies instead
            var copies = games.GroupBy(g => Key(g.Name)).Where(g => g.Key.Length > 0).ToList();
            var open = copies.Where(g => g.All(x => x.Series.Count == 0)).ToList();
            var known = games.SelectMany(g => g.Series).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(s => Key(s).Length >= 3).OrderByDescending(s => Key(s).Length).ToList();

            var found = new List<Finding>();
            var rest = new List<IGrouping<string, CheckGame>>();
            foreach (var group in open)
            {
                var series = known.FirstOrDefault(s => (group.Key + " ").StartsWith(Key(s) + " ", StringComparison.Ordinal));
                if (series == null)
                {
                    rest.Add(group);
                }
                else
                {
                    found.Add(Make(group.First().Name + "\n    could belong to the series: " + series, group));
                }
            }

            // games that look like each other, with no series on any of them
            var stems = rest.Select(g =>
            {
                bool marked;
                var stem = Stem(g.First().Name, out marked);
                return new { Stem = stem, Marked = marked, Copies = g };
            });
            foreach (var family in stems.GroupBy(x => x.Stem).Where(f => f.Key.Length >= 3 && f.Count() > 1 && f.Any(x => x.Marked)))
            {
                var names = family.Select(x => "    " + x.Copies.First().Name).OrderBy(n => n).ToArray();
                found.Add(Make("These look related, none has a series:\n" + string.Join("\n", names), family.SelectMany(x => x.Copies)));
            }

            return found.OrderBy(f => f.Text.StartsWith("These", StringComparison.Ordinal) ? 1 : 0).ThenBy(f => f.Text).ToList();
        }

        public static List<Finding> NoDate(List<CheckGame> games)
        {
            return games.Where(g => g.Date == null).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => Make(g.Name + "  (" + g.Source + ")", new[] { g })).ToList();
        }
    }
}
