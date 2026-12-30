using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace PlayniteToolkit
{
    /// <summary>
    /// Finds an app's version in the text of its own web page. It only accepts a number that is clearly the app's:
    /// right after the app's name, after "latest version", or after words the user chose.
    /// </summary>
    internal static class PageVersion
    {
        private const string Number = @"(?<v>\d+(?:\.\d+)+(?:[a-z]\d?)?)(?![\w/]|\.\d|\s*[\-(]?\s*(?:alpha|beta|preview|rc)\b)";

        /// <summary>The version, or null when the page doesn't clearly say one. After: words in front of the version, or null.</summary>
        public static string Find(string html, string name, string after)
        {
            html = Regex.Replace(html ?? string.Empty, @"<!--.*?-->|<(script|style|noscript)\b.*?</\1\s*>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            var title = Text(Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value);
            var body = Text(html);
            if (!string.IsNullOrWhiteSpace(after))
            {
                var words = string.Join(@"\s+", after.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape).ToArray());
                return First(words + @"[^\d]{0,20}?(?<v>\d+(?:\.\d+)*(?:[a-z]\d?)?)(?![\w/]|\.\d)", body);
            }

            var parts = Regex.Matches(Regex.Replace(name ?? string.Empty, @"\[[^\]]*\]|\([^)]*\)", " "), @"[^\W_]+").Cast<Match>().Select(m => Regex.Escape(m.Value)).ToArray();
            if (parts.Length > 0)
            {
                var own = @"(?<![\w])" + string.Join(@"[\W_]{0,3}", parts) +
                    @"[\W_]{1,4}(?:(?:portable|freeware|latest|current|stable|version|ver|release|x64|64-?bit|for windows|v(?=\W?\d))[\W_]{0,3}){0,3}" + Number;
                var found = First(own, title) ?? First(own, body);
                if (found != null)
                {
                    return found;
                }
            }

            return First(@"\b(?:latest|current|newest)\s+(?:stable\s+)?(?:version|release)\W{0,4}(?:is\W{1,3})?v?" + Number, body);
        }

        /// <summary>
        /// A download on the page whose file name has the app's name and a version (GloriousCORE_2.1.25_Setup.zip); the
        /// highest one. Null when there is none. Such a link says more than the text, which can mention older versions.
        /// </summary>
        public static string FindLink(string html, string page, string name, out string version)
        {
            version = null;
            string best = null;
            var parts = Regex.Matches(Regex.Replace(name ?? string.Empty, @"\[[^\]]*\]|\([^)]*\)", " "), @"[^\W_]+").Cast<Match>().Select(m => Regex.Escape(m.Value)).ToArray();
            if (parts.Length == 0)
            {
                return null;
            }

            html = Regex.Replace(html ?? string.Empty, @"<!--.*?-->", " ", RegexOptions.Singleline);
            var start = @"(?<![^\W_])" + string.Join(@"[\W_]{0,3}", parts) + @"[\W_]{0,3}(?:(?:portable|setup|installer|install|windows|win|x64|win64|64-?bit|version|ver|v(?=\W?\d))[\W_]{0,3}){0,4}";
            foreach (Match link in Regex.Matches(html, @"\bhref\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase))
            {
                Uri address;
                var target = WebUtility.HtmlDecode(link.Groups[1].Success ? link.Groups[1].Value : link.Groups[2].Value).Trim();
                if (!Uri.TryCreate(new Uri(page), target, out address) || address.Scheme != "https")
                {
                    continue;
                }

                var file = Uri.UnescapeDataString(address.AbsolutePath.Split('/').LastOrDefault(p => Regex.IsMatch(p, @"\.(exe|zip|7z)$", RegexOptions.IgnoreCase)) ?? string.Empty);
                var found = Regex.Match(file, start + @"(?<v>\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
                if (!found.Success)
                {
                    found = Regex.Match(file, start + @"(?<v>\d+(?:_\d+)+|\d+(?:-\d+)+)(?![a-z\d])", RegexOptions.IgnoreCase); // 9_9_5
                }

                if (found.Success && !Regex.IsMatch(file, @"(?:^|[\W_])(?:mac|macos|osx|linux|arm64|beta|alpha|src|source)(?:$|[\W_\d])", RegexOptions.IgnoreCase))
                {
                    var number = found.Groups["v"].Value.Replace('_', '.').Replace('-', '.');
                    if (version == null || Higher(number, version))
                    {
                        version = number;
                        best = address.AbsoluteUri;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// The Windows download on the page for a version that is already known: its file name starts with the app's first
        /// word and has that version. The name can also be in the question part of a link that leads on to the file
        /// (download.php?file_name=MEmu-Setup-9.5.9.0-haf5bc3936), so a code that changes every time is no problem.
        /// </summary>
        public static string FindFor(string html, string page, string name, string version)
        {
            var first = Regex.Match(Regex.Replace(name ?? string.Empty, @"\[[^\]]*\]|\([^)]*\)", " "), @"[^\W_]+").Value;
            var number = Regex.Match(version ?? string.Empty, @"\d+(?:\.\d+)+").Value;
            if (first.Length < 3 || number.Length == 0)
            {
                return null;
            }

            var wanted = @"^" + Regex.Escape(first) + @"(?![a-z]).*?(?<![\d.])v?" + Regex.Escape(number).Replace(@"\.", @"[._\-]") + @"(?:[._]0+)*(?![._]?\d)";
            html = Regex.Replace(html ?? string.Empty, @"<!--.*?-->", " ", RegexOptions.Singleline);
            string best = null;
            foreach (Match link in Regex.Matches(html, @"\bhref\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase))
            {
                Uri address;
                if (!Uri.TryCreate(new Uri(page), WebUtility.HtmlDecode(link.Groups[1].Success ? link.Groups[1].Value : link.Groups[2].Value).Trim(), out address) || address.Scheme != "https")
                {
                    continue;
                }

                var file = Uri.UnescapeDataString(address.AbsolutePath.Split('/').LastOrDefault(p => Regex.IsMatch(p, @"\.(exe|zip|7z)$", RegexOptions.IgnoreCase)) ?? string.Empty);
                if (file.Length == 0)
                {
                    file = Uri.UnescapeDataString(Regex.Match(address.Query, @"[?&](?:file|filename|file_name|name|f)=([^&]+)", RegexOptions.IgnoreCase).Groups[1].Value);
                    file = Regex.IsMatch(file, @"\.(?!exe$|zip$|7z$)[a-z]\w{1,4}$", RegexOptions.IgnoreCase) ? string.Empty : file; // .apk, .dmg
                }

                if (!Regex.IsMatch(file, wanted, RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(file, @"(?:^|[\W_])(?:mac|macos|osx|linux|android|arm64|beta|alpha|src|source)(?:$|[\W_\d])", RegexOptions.IgnoreCase))
                {
                    continue;
                }

                if (Regex.IsMatch(file, "setup|install", RegexOptions.IgnoreCase))
                {
                    return address.AbsoluteUri;
                }

                best = best ?? address.AbsoluteUri;
            }

            return best;
        }

        /// <summary>
        /// A download on the page named just like the app, without a version (openwithview.zip). Wide: the 64-bit one is
        /// wanted when the page has both. Null when there is none.
        /// </summary>
        public static string FindPlain(string html, string page, string name, bool wide)
        {
            var plain = Regex.Replace(Regex.Replace(name ?? string.Empty, @"\[[^\]]*\]|\([^)]*\)", " "), @"[\W_]+", string.Empty).ToLowerInvariant();
            string narrow = null, big = null;
            foreach (Match link in Regex.Matches(html ?? string.Empty, @"\bhref\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase))
            {
                Uri address;
                if (!Uri.TryCreate(new Uri(page), WebUtility.HtmlDecode(link.Groups[1].Success ? link.Groups[1].Value : link.Groups[2].Value).Trim(), out address) || address.Scheme != "https")
                {
                    continue;
                }

                var file = Regex.Match(Uri.UnescapeDataString(address.AbsolutePath), @"([^/]+)\.(?:zip|7z)$", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
                var bits = Regex.IsMatch(file, @"(?:x64|win64|64-?bit)$");
                file = Regex.Replace(Regex.Replace(file, @"[\W_]*(?:x64|win64|64-?bit|x86|win32|32-?bit)$", string.Empty), @"[\W_]*portable$|[\W_]+", string.Empty);
                if (plain.Length < 3 || file != plain)
                {
                    continue;
                }

                narrow = bits ? narrow : narrow ?? address.AbsoluteUri;
                big = bits ? big ?? address.AbsoluteUri : big;
            }

            return wide ? big ?? narrow : narrow ?? big;
        }

        /// <summary>The project's name in a SourceForge address, or null.</summary>
        public static string SourceForgeProject(string page)
        {
            var found = Regex.Match(page ?? string.Empty, @"^https?://(?:www\.)?sourceforge\.net/(?:projects|p)/([\w.\-]+)", RegexOptions.IgnoreCase);
            return found.Success ? found.Groups[1].Value.ToLowerInvariant() : null;
        }

        /// <summary>
        /// Reads a SourceForge project's best_release.json: the file behind its green download button. The page itself only
        /// links to folders, or to old files beside them. Returns the version (null when no name has one).
        /// </summary>
        public static string FromSourceForge(string json, string project, out DateTime? date, out string download)
        {
            date = null;
            download = null;
            var root = JObject.Parse(json);
            var release = root.SelectToken("platform_releases.windows") as JObject ?? root["release"] as JObject;
            var path = release == null ? null : (string)release["filename"];
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            DateTime day;
            if (DateTime.TryParse((string)release["date"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day))
            {
                date = day.Date;
            }

            if (Regex.IsMatch(path, @"\.(zip|7z|exe|msi)$", RegexOptions.IgnoreCase))
            {
                download = "https://sourceforge.net/projects/" + project + "/files" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString).ToArray()) + "/download";
            }

            // the file's own name first, then the folders it is in
            foreach (var part in path.Split('/').Reverse())
            {
                var name = Regex.Replace(part, @"x86[_-]64|(?:win|x)(?:32|64)|\.(?:zip|7z|exe|msi)$", " ", RegexOptions.IgnoreCase);
                var found = new[] { @"(?<!\d|\d\.)\d+(?:\.\d+)+", @"(?<!\d)\d+(?:_\d+)+(?![a-z\d])", @"(?<!\d)\d+(?:-\d+)+(?![a-z\d])" }
                    .Select(p => Regex.Match(name, p, RegexOptions.IgnoreCase).Value).FirstOrDefault(v => v.Length > 0);
                if (found != null)
                {
                    return found.Replace('_', '.').Replace('-', '.');
                }
            }

            return null;
        }

        private static bool Higher(string a, string b)
        {
            var x = a.Split('.').Select(n => n.TrimStart('0')).ToList();
            var y = b.Split('.').Select(n => n.TrimStart('0')).ToList();
            for (var i = 0; i < Math.Max(x.Count, y.Count); i++)
            {
                var p = i < x.Count ? x[i] : string.Empty;
                var q = i < y.Count ? y[i] : string.Empty;
                var order = p.Length != q.Length ? p.Length.CompareTo(q.Length) : string.CompareOrdinal(p, q);
                if (order != 0)
                {
                    return order > 0;
                }
            }

            return false;
        }

        private static string First(string pattern, string text)
        {
            return Regex.Matches(text, pattern, RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups["v"].Value)
                .FirstOrDefault(v => !Regex.IsMatch(v, @"^(\d{1,2}\.\d{1,2}\.(19|20)\d\d|(19|20)\d\d\.\d{2}\.\d{2})$")); // a date
        }

        private static string Text(string html)
        {
            return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, @"<[^>]*>", " ")), @"\s+", " ");
        }
    }
}
