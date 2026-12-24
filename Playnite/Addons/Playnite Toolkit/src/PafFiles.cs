using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace PlayniteToolkit
{
    /// <summary>
    /// PortableApps.com: which file its page offers, and what of an unpacked .paf.exe belongs in the app's folder.
    /// The installer is only unpacked, never run. No windows and no network here.
    /// </summary>
    internal static class PafFiles
    {
        public const string Site = "https://portableapps.com/";

        /// <summary>One download on a page.</summary>
        public class Offer
        {
            public string File;    // FileZillaPortable_3.72.1.paf.exe
            public string Version;
            public string Address;
        }

        /// <summary>The page as it is saved ("internet/filezilla_portable"), out of its address or that same form. Null = neither.</summary>
        public static string Page(string text)
        {
            text = Regex.Replace((text ?? string.Empty).Trim(), @"^(?:https?://)?(?:www\.)?portableapps\.com/(?:apps/)?", string.Empty, RegexOptions.IgnoreCase);
            text = text.Split('?', '#', '>')[0].Trim().Trim('/');
            return Regex.IsMatch(text, @"^[\w\-]+/[\w.\-]+$") ? text : null;
        }

        /// <summary>The version in the name of a download, or null.</summary>
        public static string Version(string file)
        {
            var found = Regex.Match(file ?? string.Empty, @"_v?(\d+(?:\.\d+)*(?:[a-z]\d*)?)(?=[_.])", RegexOptions.IgnoreCase);
            return found.Success ? found.Groups[1].Value : null;
        }

        /// <summary>The address in the form the site's own download button ends up with.</summary>
        private static Offer Make(string file, string app, string server, string kind)
        {
            Func<string, string, string> or = (value, other) => string.IsNullOrEmpty(value) ? other : Uri.EscapeDataString(value);
            return new Offer
            {
                File = file,
                Version = Version(file),
                Address = Site + "redir2/?a=" + or(app, file.Split('_')[0]) + "&s=" + or(server, "s") + "&d=" + or(kind, "pa") + "&f=" + Uri.EscapeDataString(file)
            };
        }

        private static string Letters(string text)
        {
            return Regex.Replace(text ?? string.Empty, @"[^A-Za-z0-9]", string.Empty).ToLowerInvariant();
        }

        /// <summary>
        /// The page's own download: the one named like the page, English when there are several languages. Null when the page has none.
        /// </summary>
        public static Offer Find(string html, string page)
        {
            var text = WebUtility.HtmlDecode(html ?? string.Empty);
            var wanted = Letters(page.Substring(page.IndexOf('/') + 1));
            var all = new List<Offer>();
            foreach (Match link in Regex.Matches(text, @"[""'](?<link>[^""'<>]*?\.paf\.exe[^""'<>]*)[""']", RegexOptions.IgnoreCase))
            {
                // links can have spaces in them and more in the address than is needed (a name, a mirror)
                var address = link.Groups["link"].Value;
                Func<string, string> part = key => Uri.UnescapeDataString(Regex.Match(address, @"[?&]" + key + "=([^&]*)").Groups[1].Value.Replace('+', ' ')).Trim();
                var file = part("f");
                if (file.EndsWith(".paf.exe", StringComparison.OrdinalIgnoreCase))
                {
                    all.Add(Make(file, part("a"), part("s"), part("d")));
                }
            }

            foreach (Match name in Regex.Matches(text, @"(?<![\w.+\-])[A-Za-z][\w.+\-]*\.paf\.exe", RegexOptions.IgnoreCase))
            {
                all.Add(Make(name.Value, null, null, null)); // only named on the page
            }

            return all.Where(o => o.Version != null && Letters(o.File.Split('_')[0]) == wanted && o.File.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                .OrderBy(o => Regex.IsMatch(o.File, @"_English\b", RegexOptions.IgnoreCase) ? 0 : Regex.IsMatch(o.File, @"_\d[\w.]*\.paf\.exe$", RegexOptions.IgnoreCase) ? 1 : 2)
                .FirstOrDefault();
        }

        /// <summary>The download a page in between leads to, or null.</summary>
        public static string Next(string html, string asked)
        {
            var file = Uri.UnescapeDataString(Regex.Match(asked, @"\bf=([^&]+)").Groups[1].Value);
            foreach (Match link in Regex.Matches(WebUtility.HtmlDecode(html ?? string.Empty), @"(?:https?:/|(?<=[""'=]))/[^""'<>\\]*?\.paf\.exe[^""'<>\\]*", RegexOptions.IgnoreCase))
            {
                Uri next;
                if (file.Length > 0 && Uri.UnescapeDataString(link.Value).IndexOf(file, StringComparison.OrdinalIgnoreCase) >= 0 && Uri.TryCreate(new Uri(asked), link.Value.Trim(), out next) &&
                    next.Scheme == "https" && Regex.IsMatch(next.Host, @"(?:^|\.)(?:portableapps\.com|sourceforge\.net)$", RegexOptions.IgnoreCase) && next.AbsoluteUri != new Uri(asked).AbsoluteUri)
                {
                    return next.AbsoluteUri;
                }
            }

            return null;
        }

        private static string Local(string folder, string rel)
        {
            return Path.Combine(folder, rel.Trim().Trim('\\').Replace('\\', Path.DirectorySeparatorChar));
        }

        private static string Value(string ini, string key)
        {
            return Regex.Match(ini, @"(?mi)^[ \t]*" + key + @"[ \t]*=[ \t]*([^\r\n]*?)[ \t]*\r?$").Groups[1].Value;
        }

        /// <summary>
        /// Leaves only what the installer would have put in the app's folder. Optional parts (32-bit copies, languages) stay
        /// out unless the app has them already. Throws when this isn't a whole PortableApps.com app.
        /// </summary>
        public static void Clean(string unpacked, string home)
        {
            foreach (var part in Directory.GetDirectories(unpacked, "$*"))
            {
                Directory.Delete(part, true); // the installer's own pieces
            }

            foreach (var script in Directory.GetFiles(unpacked, "*.nsi"))
            {
                File.Delete(script);
            }

            var note = Local(unpacked, @"App\AppInfo\appinfo.ini");
            var info = File.Exists(note) ? File.ReadAllText(note) : string.Empty;
            if (!Regex.IsMatch(info, @"(?mi)^\s*Type\s*=\s*PortableApps(\.com)?Format"))
            {
                throw new PortableFiles.LayoutException("The download isn't a PortableApps.com app.");
            }

            var rules = Local(unpacked, @"App\AppInfo\installer.ini");
            var plan = File.Exists(rules) ? File.ReadAllText(rules) : string.Empty;
            if (Value(plan, "DownloadURL").Length > 0)
            {
                throw new PortableFiles.LayoutException("Its installer downloads the program itself, so it can't be unpacked. Run it from its page.");
            }

            var left = false;
            if (Value(plan, "OptionalComponents").Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Match rule in Regex.Matches(plan, @"(?mi)^[ \t]*Optional(Directory|File)\d+[ \t]*=[ \t]*([^\r\n]+?)[ \t]*\r?$"))
                {
                    var rel = rule.Groups[2].Value;
                    if (rel.Contains("..") || Path.IsPathRooted(rel) || rel.Trim('\\', ' ').Length == 0)
                    {
                        continue;
                    }

                    var directory = rule.Groups[1].Value.Equals("Directory", StringComparison.OrdinalIgnoreCase);
                    var mine = Local(home, rel);
                    var theirs = Local(unpacked, rel);
                    if (directory ? !Directory.Exists(mine) && Directory.Exists(theirs) : !File.Exists(mine) && File.Exists(theirs))
                    {
                        left = true;
                        if (directory)
                        {
                            Directory.Delete(theirs, true);
                        }
                        else
                        {
                            File.Delete(theirs);
                        }
                    }
                }
            }

            var type = Value(plan, "OptionalSectionNotSelectedInstallType");
            if (left && type.Length > 0)
            {
                // the installer writes down that the optional part was left out
                File.WriteAllText(note, Regex.Replace(info, @"(?mi)^([ \t]*InstallType[ \t]*=[ \t]*)[^\r\n]*", m => m.Groups[1].Value + type));
            }

            if (!Directory.GetFiles(Path.Combine(unpacked, "App"), "*.exe", SearchOption.AllDirectories).Any())
            {
                throw new PortableFiles.LayoutException("The download holds no program.");
            }
        }

        /// <summary>The day the unpacked package was made, or null.</summary>
        public static DateTime? Made(string unpacked)
        {
            var rules = Local(unpacked, @"App\AppInfo\pac_installer_log.ini");
            DateTime day;
            return File.Exists(rules) && DateTime.TryParseExact(Value(File.ReadAllText(rules), "PackagingDate"), "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day) ? day : (DateTime?)null;
        }

        /// <summary>True for the parts every version brings itself. What the user has is in Data, or didn't come with the app.</summary>
        public static bool IsProgramPart(string rel)
        {
            return rel.StartsWith(@"App\", StringComparison.OrdinalIgnoreCase) || rel.StartsWith(@"Other\", StringComparison.OrdinalIgnoreCase) ||
                   rel.Equals("help.html", StringComparison.OrdinalIgnoreCase);
        }
    }
}
