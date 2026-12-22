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
        public string Text; // used for sorting
        public List<Guid> Ids = new List<Guid>();
        public string Title;
        public string Reason; // goes into the export so Claude knows what to fix
        public string Kind; // the middle column, or null
        public List<FindingLine> Lines = new List<FindingLine>();
    }

    /// <summary>One line of the right-hand column. "Missing" values are shown dimmed.</summary>
    internal class FindingLine
    {
        public string Label; // the copy's source, or null
        public string Value;
        public bool Missing;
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
                var finding = Make(copies[0].Name + " (" + what + ")\n" + string.Join("\n", lines.ToArray()), copies);
                finding.Title = copies[0].Name;
                finding.Kind = dates && series ? "Date and Series" : (dates ? "Release Date" : "Series");
                foreach (var copy in copies)
                {
                    var label = copy.Source;
                    if (dates)
                    {
                        finding.Lines.Add(new FindingLine { Label = label, Value = copy.Date ?? "No date", Missing = copy.Date == null });
                        label = string.Empty; // the series line below belongs to the same copy
                    }

                    if (series)
                    {
                        var none = copy.Series.Count == 0;
                        finding.Lines.Add(new FindingLine { Label = label, Value = none ? "No series" : SeriesText(copy), Missing = none });
                    }
                }

                var reasons = new List<string>();
                if (dates)
                {
                    reasons.Add("Release dates differ between store copies: "
                        + string.Join(", ", copies.Select(g => g.Source + " " + (g.Date ?? "no date")).ToArray()) + ".");
                }

                if (series)
                {
                    reasons.Add("Series differ between store copies: "
                        + string.Join(", ", copies.Select(g => g.Source + " " + SeriesText(g)).ToArray()) + ".");
                }

                finding.Reason = string.Join(" ", reasons.ToArray()) + " Check which is correct.";
                found.Add(finding);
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
                    var finding = Make(group.First().Name + "\n    could belong to the series: " + series, group);
                    finding.Title = group.First().Name;
                    finding.Kind = "Known Series";
                    finding.Reason = "No series set. It could belong to the series \"" + series + "\". Check, and set it if that is right.";
                    finding.Lines.Add(new FindingLine { Value = series });
                    found.Add(finding);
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
                var finding = Make("These look related, none has a series:\n" + string.Join("\n", names), family.SelectMany(x => x.Copies));
                finding.Title = names.Length + " Related Games";
                finding.Kind = "Related Names";
                finding.Reason = "No series set. These names look related: " + string.Join(", ", names.Select(n => n.Trim()).ToArray())
                    + ". Check whether they share a series.";
                finding.Lines.AddRange(names.Select(n => new FindingLine { Value = n.Trim() }));
                found.Add(finding);
            }

            return found.OrderBy(f => f.Text.StartsWith("These", StringComparison.Ordinal) ? 1 : 0).ThenBy(f => f.Text).ToList();
        }

        public static List<Finding> NoDate(List<CheckGame> games)
        {
            return games.Where(g => g.Date == null).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var finding = Make(g.Name + "  (" + g.Source + ")", new[] { g });
                    finding.Title = g.Name;
                    finding.Reason = "No release date. Find the correct one.";
                    finding.Lines.Add(new FindingLine { Value = g.Source });
                    return finding;
                }).ToList();
        }
    }
}
