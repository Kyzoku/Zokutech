using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Where a portable app's files come from: its GitHub releases, Winget (only packages that are a zip or a plain
    /// program) or a download address. Winget only downloads here; it never installs.
    /// The version always comes from the entry's own source (winget:, github:, choco: or page:).
    /// </summary>
    internal partial class AppUpdates
    {
        private const string FromHub = "github";
        private const string FromPackage = "winget";
        private const string FromAddress = "web";
        private static readonly string[] Origins = { FromHub, FromPackage, FromAddress, FromPaf };
        private static readonly string[] OriginNames = { "GitHub", "Winget", "Download Link", "PortableApps.com" };

        private static string WingetId(string source)
        {
            if (source == null || !source.StartsWith("winget:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var packages = WingetPackages(source);
            return packages.Count == 1 ? packages[0][0] : null;
        }

        private static string ChocoId(string source)
        {
            if (source == null || !source.StartsWith("choco:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var id = source.Substring(6).Trim();
            return Regex.IsMatch(id, @"^[\w.\-]+$") ? id : null;
        }

        /// <summary>True when the entry's source can tell its newest version.</summary>
        private static bool TellsVersion(string source)
        {
            return WingetId(source) != null || GitHubRepo(source) != null || ChocoId(source) != null || PafPage(source) != null || PageAddress(source) != null || FileAddress(source) != null;
        }

        /// <summary>The address in a "page:https://..." source; "> words" behind it say what stands in front of the version.</summary>
        private static string PageAddress(string source)
        {
            if (source == null || !source.StartsWith("page:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            Uri uri;
            var address = Regex.Replace(source.Substring(5).Split('>')[0].Trim(), "^http://", "https://", RegexOptions.IgnoreCase);
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == "https" ? address : null;
        }

        private static string PageText(string address)
        {
            var request = GitHubRequest(address);
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (!(response.ContentType ?? "text/html").StartsWith("text/", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("the page: source has to be a web page, not a download");
                }

                using (var reader = new StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                {
                    var text = new System.Text.StringBuilder();
                    var buffer = new char[1 << 15];
                    int read;
                    while (text.Length < 4000000 && (read = reader.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        text.Append(buffer, 0, read);
                    }

                    return text.ToString();
                }
            }
        }

        /// <summary>Reads the newest version from the app's own web page. The page gives no date.</summary>
        private static Release FromPage(string source, string name)
        {
            var address = PageAddress(source);
            if (address == null)
            {
                throw new InvalidOperationException("the page: source needs a full web address (page:https://...)");
            }

            var arrow = source.IndexOf('>');
            var forge = arrow < 0 ? FromSourceForge(PageVersion.SourceForgeProject(address)) : null;
            if (forge != null)
            {
                return forge;
            }

            var html = PageText(address);
            string version = null;
            var link = arrow < 0 ? PageVersion.FindLink(html, address, name, out version) : null;
            version = version ?? PageVersion.Find(html, name, arrow < 0 ? null : source.Substring(arrow + 1));
            if (version == null)
            {
                throw new InvalidOperationException("no version found on its page. Fill in Words Before It in the app's window");
            }

            return new Release { Version = version, Page = address, Download = link ?? KnownInstaller(address) ?? PageVersion.FindFor(html, address, name, version) };
        }

        /// <summary>The newest file of a SourceForge project, or null when it doesn't say one; then its page is read like any other.</summary>
        private static Release FromSourceForge(string project)
        {
            if (project == null)
            {
                return null;
            }

            try
            {
                string json;
                using (var response = GitHubRequest("https://sourceforge.net/projects/" + project + "/best_release.json").GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                {
                    json = reader.ReadToEnd();
                }

                DateTime? date;
                string download;
                var version = PageVersion.FromSourceForge(json, project, out date, out download);
                return version == null ? null : new Release { Version = version, Date = date, Page = "https://sourceforge.net/projects/" + project + "/files/", Download = download };
            }
            catch (Exception ex)
            {
                Util.Log("SourceForge: couldn't read the newest file of " + project + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>The installer for a page whose download button isn't an ordinary link. The address always gives the newest one.</summary>
        private static string KnownInstaller(string page)
        {
            // PowerChute Serial Shutdown
            return page.IndexOf("se.com/", StringComparison.OrdinalIgnoreCase) >= 0 && page.IndexOf("SPD-PCSS_WIN_EN", StringComparison.OrdinalIgnoreCase) >= 0
                ? "https://download.se.com/files?p_Doc_Ref=SPD-PCSS_WIN_EN&p_enDocType=Software+-+Release" : null;
        }

        /// <summary>The highest listed release of a Chocolatey package. Only the version is used, never the package itself.</summary>
        private static Release FromChoco(string id)
        {
            var all = new List<Release>();
            var url = "https://community.chocolatey.org/api/v2/FindPackagesById()?id='" + id + "'";
            for (var page = 0; page < 10 && url != null; page++)
            {
                string feed;
                using (var response = GitHubRequest(url).GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                {
                    feed = reader.ReadToEnd();
                }

                all.AddRange(ReadFeed(feed, out url));
                if (url != null && !url.StartsWith("https://community.chocolatey.org/", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }

            var newest = all.OrderByDescending(r => r.Version, Comparer<string>.Create(CompareNumbers)).FirstOrDefault();
            if (newest == null)
            {
                throw new InvalidOperationException("Chocolatey has no package " + id);
            }

            newest.Page = "https://community.chocolatey.org/packages/" + id;
            return newest;
        }

        /// <summary>The finished, listed versions in one page of Chocolatey's answer, and the next page's address.</summary>
        private static List<Release> ReadFeed(string feed, out string next)
        {
            var more = Regex.Match(feed, @"<link\s[^>]*rel=""next""[^>]*>");
            var address = Regex.Match(more.Value, @"href=""([^""]+)""");
            next = address.Success ? WebUtility.HtmlDecode(address.Groups[1].Value) : null;
            var releases = new List<Release>();
            foreach (Match entry in Regex.Matches(feed, @"<entry>.*?</entry>", RegexOptions.Singleline))
            {
                Func<string, string> value = name => Regex.Match(entry.Value, @"<d:" + name + @"(?:\s[^>]*)?>([^<]*)</d:" + name + ">").Groups[1].Value.Trim();
                DateTime made;
                var version = value("Version");
                if (version.Length == 0 || value("IsPrerelease") == "true" ||
                    !DateTime.TryParse(value("Published"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out made) || made.Year < 1901)
                {
                    continue; // 1900 marks a version taken off the list
                }

                // Chocolatey adds a date when it repairs a package (1.2.3.20260105); that isn't part of the app's version
                releases.Add(new Release { Version = Regex.Replace(version, @"\.20\d{6}$", string.Empty), Date = made.Date });
            }

            return releases;
        }

        // portable downloads that Winget or GitHub don't have; {v.0} and {v_0} are the version
        private static readonly Dictionary<string, string> KnownAddresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "winget:CrystalDewWorld.CrystalDiskInfo", "https://sourceforge.net/projects/crystaldiskinfo/files/{v.0}/CrystalDiskInfo{v_0}.zip/download" },
            { "winget:CrystalDewWorld.CrystalDiskMark", "https://sourceforge.net/projects/crystaldiskmark/files/{v.0}/CrystalDiskMark{v_0}.zip/download" },
            { "winget:AngusJohnson.ResourceHacker", "https://www.angusj.com/resourcehacker/resource_hacker.zip" },
            { "winget:Microsoft.Sysinternals.Autoruns", "https://download.sysinternals.com/files/Autoruns.zip" }, // replaced in place, so Winget's fingerprint is often behind
            { "winget:Microsoft.Sysinternals.ProcessExplorer", "https://download.sysinternals.com/files/ProcessExplorer.zip" },
            { "github:hrydgard/ppsspp", "https://www.ppsspp.org/files/{v_0}/ppsspp_win.zip" }
        };

        private static string KnownAddress(string source)
        {
            string address;
            // Sordum's own links open a page; the number stays the same when the version in the page's address changes
            if ((PageAddress(source) ?? "").IndexOf("sordum.org/8585/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "https://www.sordum.org/files/download/webcam-on-off/WebcamOnOff.zip";
            }

            return source != null && KnownAddresses.TryGetValue(source.Trim(), out address) ? address : null;
        }

        private static string Origin(PortableSetup setup)
        {
            return setup.From ?? FromHub;
        }

        /// <summary>True when the setup can still be used with the entry's source.</summary>
        private static bool CanUpdate(PortableSetup setup, string source)
        {
            if (setup == null)
            {
                return false;
            }

            var origin = Origin(setup);
            return origin == FromHub ? GitHubRepo(source) != null
                : origin == FromPackage ? WingetId(source) != null
                : origin == FromPaf ? PafPage(source) != null
                : setup.Address != null && TellsVersion(source);
        }

        private Release NewestRelease(string source, string name)
        {
            var repo = GitHubRepo(source);
            if (repo != null)
            {
                var release = FromGitHub(repo);
                if (string.IsNullOrEmpty(release.Version) && !release.Built.HasValue)
                {
                    throw new InvalidOperationException("None of its GitHub releases has a version number.");
                }

                return release;
            }

            var package = ChocoId(source);
            if (package != null)
            {
                return FromChoco(package);
            }

            if (PafPage(source) != null)
            {
                return FromPortableApps(source);
            }

            if (PageAddress(source) != null)
            {
                return FromPage(source, name);
            }

            if (FileAddress(source) != null)
            {
                var made = FromFile(source, CancellationToken.None);
                if (made.Version == null)
                {
                    throw new InvalidOperationException("The file at its file: source has no version inside.");
                }

                return made;
            }

            var id = WingetId(source);
            if (id == null)
            {
                throw new InvalidOperationException("The Toolkit can't look up its newest version. Pick a source first.");
            }

            return FromWinget(id, null);
        }

        /// <summary>The usable kinds Winget has of a package: "zip" and "portable" (a plain program). A version can be asked for.</summary>
        private static List<string> WingetKinds(string id, string version)
        {
            var ask = "show --id \"" + id.Replace("\"", string.Empty) + "\" --exact --source winget" +
                (version == null ? string.Empty : " --version \"" + version.Replace("\"", string.Empty) + "\"");
            var kinds = new[] { "zip", "portable" }.Where(k => Regex.IsMatch(Winget(ask + " --installer-type " + k), @"(?m)^\s*Installer Url:\s*\S+")).ToList();
            if (kinds.Count == 2)
            {
                kinds.Remove("portable"); // a zip with a plain program in it answers to both names
            }

            if (kinds.Count == 0)
            {
                // an older Winget doesn't know that option; its own pick still tells the kind
                var type = Regex.Match(Winget(ask), @"(?m)^\s*Installer Type:\s*(.+?)\s*$").Groups[1].Value.ToLowerInvariant();
                if (type.Contains("zip"))
                {
                    kinds.Add("zip");
                }
                else if (type.Contains("portable"))
                {
                    kinds.Add("portable");
                }
            }

            return kinds;
        }

        private static JObject OneFile(string name)
        {
            return new JObject { { "name", name }, { "size", 0 } };
        }

        /// <summary>The file name at the end of an address, or a stand-in when it has none.</summary>
        private static string AddressFile(string address)
        {
            var part = new Uri(address).AbsolutePath.Split('/').Select(Uri.UnescapeDataString).LastOrDefault(p => Regex.IsMatch(p, @"\.(zip|exe|7z)$", RegexOptions.IgnoreCase));
            return part ?? "download.zip";
        }

        private static bool AddressWorks(string address)
        {
            try
            {
                var request = GitHubRequest(address);
                request.AddRange(0, 0); // one byte is enough to know
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    var file = !(response.ContentType ?? string.Empty).StartsWith("text/html", StringComparison.OrdinalIgnoreCase);
                    request.Abort(); // don't fetch the rest if the site sends it all
                    return file;
                }
            }
            catch (WebException)
            {
                return false;
            }
        }

        /// <summary>
        /// Finds the release to compare with: the installed version if it is still offered, else the newest.
        /// Fills the files to pick from, best first.
        /// </summary>
        private JToken FindRelease(string origin, string place, string source, string name, string installedVersion, out bool exact, out List<JToken> files)
        {
            var bare = Regex.Match(Regex.Replace(installedVersion ?? string.Empty, @"\[[^\]]*\]", string.Empty), @"\d[\w.\-+]*").Value;
            exact = false;
            if (origin == FromHub)
            {
                AskHubAgain(place);
                var all = GitHubJson(place + "/releases?per_page=100") as JArray;
                var usable = all == null ? new List<JToken>() : all.Where(r => !(bool)r["draft"] && UsableAssets(r).Count > 0).ToList();
                if (usable.Count == 0)
                {
                    throw new InvalidOperationException("None of its releases has a .zip or .exe file" + (SevenZip() == null ? "." : " (or .7z)."));
                }

                var installed = Digits(installedVersion);
                var found = installed.Length == 0 ? null : usable.FirstOrDefault(r => Digits(Tag(r)) == installed);
                exact = found != null;
                if (found == null)
                {
                    // the build behind "latest" is what updates will use
                    JToken rolling;
                    var latest = LatestHub(place, out rolling);
                    found = rolling == null ? (UsableAssets(latest).Count > 0 ? latest : null) : usable.FirstOrDefault(r => (string)r["tag_name"] == (string)rolling["tag_name"]);
                }

                found = found ?? NewestNamed(usable) ?? usable.FirstOrDefault(r => !(bool)r["prerelease"]) ?? usable[0];
                files = UsableAssets(found).OrderByDescending(a => AssetScore((string)a["name"])).ThenByDescending(a => NameFit((string)a["name"], name)).ToList();
                return found;
            }

            if (origin == FromPaf)
            {
                var offer = PafOffer(place); // only the newest one is offered
                exact = bare.Length > 0 && SameVersion(bare, offer.Version);
                files = new List<JToken> { PafAsset(offer) };
                return new JObject { { "tag_name", exact ? bare : offer.Version } };
            }

            var newest = NewestRelease(source, name).Version;
            if (origin == FromPackage)
            {
                var kinds = bare.Length == 0 ? new List<string>() : WingetKinds(place, bare);
                exact = kinds.Count > 0;
                kinds = exact ? kinds : WingetKinds(place, null);
                if (kinds.Count == 0)
                {
                    throw new InvalidOperationException("Winget only has an installer for it, which would break the portable copy. Use GitHub or a download link instead.");
                }

                files = kinds.Select(k => (JToken)OneFile(place + (k == "zip" ? ".zip" : ".exe"))).ToList();
                return new JObject { { "tag_name", exact ? bare : newest } };
            }

            var changes = PortableFiles.HasVersion(place);
            // 0.5 in the entry and 0.5.0 on the site are the same, but only the site's way of writing it is in its links
            var equal = bare.Length > 0 && CompareNumbers(bare, newest) == 0;
            exact = equal || (bare.Length > 0 && (changes ? AddressWorks(PortableFiles.FillAddress(place, bare)) : SameVersion(bare, newest)));
            var version = exact && !equal ? bare : newest;
            files = new List<JToken> { OneFile(AddressFile(PortableFiles.FillAddress(place, version))) };
            return new JObject { { "tag_name", version } };
        }

        /// <summary>Gets one file: a GitHub asset, a Winget package's download, or what is at the address.</summary>
        private static string GetFile(string origin, string place, JToken asset, string version, string folder, CancellationToken cancel, Action<long, long> step)
        {
            if (origin == FromHub)
            {
                return DownloadAsset(asset, folder, cancel, step);
            }

            if (origin == FromPackage)
            {
                var kind = ((string)asset["name"]).EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "portable" : "zip";
                return RunDownload(Path.Combine(folder, "winget"), place, kind, cancel, version);
            }

            if (origin == FromPaf)
            {
                return DownloadPaf((string)asset["browser_download_url"], place, folder, cancel, step);
            }

            return DownloadAddress(PortableFiles.FillAddress(place, version), folder, cancel, step);
        }

        private static string DownloadAddress(string address, string folder, CancellationToken cancel, Action<long, long> step, string from = null)
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, Util.SafeFileName(Path.GetFileName(AddressFile(address))));
            var request = GitHubRequest(address);
            request.Referer = from; // the page the link is on, for sites that want to know
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.ResponseUri.Scheme != "https")
                {
                    throw new InvalidOperationException("The address leads to an unprotected (http) download, so it wasn't used.");
                }

                if ((response.ContentType ?? string.Empty).StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The address opens a web page instead of a file. Copy the link of the download button itself.");
                }

                if (address.IndexOf(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase) < 0)
                {
                    file = Path.Combine(folder, Util.SafeFileName(Path.GetFileName(AddressFile(response.ResponseUri.AbsoluteUri)))); // the link only led to the file
                }

                NeedRoom(folder, response.ContentLength);
                var done = Receive(request, response, file, response.ContentLength, cancel, step);
                if (response.ContentLength > 0 && done != response.ContentLength)
                {
                    throw new IOException("The download stopped early. Try again.");
                }
            }

            // the content decides what it is, whatever the address calls it
            var type = PortableFiles.FileType(file);
            if (type == null)
            {
                throw new InvalidOperationException("The file at the address isn't a zip, 7z or program.");
            }

            if (type == ".7z" && SevenZip() == null)
            {
                throw new InvalidOperationException("The file is a .7z, which needs 7-Zip installed.");
            }

            var right = Path.ChangeExtension(file, type);
            if (!string.Equals(right, file, StringComparison.OrdinalIgnoreCase))
            {
                File.Move(file, right);
            }

            return right;
        }

        /// <summary>Stops before a download that wouldn't fit: the file, its unpacked copy and the backup need room.</summary>
        private static void NeedRoom(string folder, long size)
        {
            if (size <= 0)
            {
                return;
            }

            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)));
            if (drive.AvailableFreeSpace < size * 4)
            {
                throw new IOException("Not enough free space on " + drive.Name + " (about " + Util.FormatSize(size * 4.0) + " is needed while updating).");
            }
        }

        /// <summary>
        /// Chocolatey's version can be behind and its date is only that of its page, so the new program itself decides:
        /// its own version (when written the same way) and the day it was signed.
        /// </summary>
        private static void TrustProgram(Found found, Release release, Dictionary<string, string> download)
        {
            foreach (var file in download.Where(d => d.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && d.Key.IndexOf('\\') < 0)
                .Select(d => d.Value).OrderByDescending(f => new FileInfo(f).Length))
            {
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
                var own = new[] { info.ProductVersion, info.FileVersion }.Select(v => (v ?? string.Empty).Trim())
                    .FirstOrDefault(v => Regex.IsMatch(v, @"^\d+(\.\d+)+$") && Parts(v).Count == Parts(release.Version).Count && Parts(v)[0] == Parts(release.Version)[0]);
                if (own == null)
                {
                    continue; // a helper program
                }

                var label = Regex.Match(found.NewVersion, @"\s*\[[^\]]*\]\s*$").Value.TrimEnd();
                found.NewVersion = own + label;
                var signed = PortableFiles.SignedDate(file);
                if (signed.HasValue)
                {
                    found.Date = signed.Value;
                    found.DateGuessed = false;
                }

                return;
            }
        }

        /// <summary>A web page gives no date: use the day the new program was signed, else the day its main file was made.</summary>
        private static void DateFromProgram(Found found, Dictionary<string, string> download, bool packed)
        {
            var main = download.Where(d => d.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && d.Key.IndexOf('\\') < 0)
                .Select(d => d.Value).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
            if (main == null)
            {
                return;
            }

            var made = PortableFiles.SignedDate(main) ?? (packed ? File.GetLastWriteTime(main).Date : (DateTime?)null);
            if (made.HasValue && made.Value.Year > 1995 && made.Value <= DateTime.Today)
            {
                found.Date = made.Value;
                found.DateGuessed = false;
            }
        }

        /// <summary>Asks for the download link and turns the version in it into a placeholder. Null = cancelled.</summary>
        private string AskAddress(Game game, string source, string current)
        {
            Release latest = null;
            if (!Work("Looking up the newest version of " + game.Name + "...", "Couldn't Look Up the Version", progress => latest = NewestRelease(source, game.Name)))
            {
                return null;
            }

            var newest = latest.Version;
            var text = current == null ? FileAddress(source) ?? PortableFiles.FillAddress(KnownAddress(source) ?? latest.Download ?? string.Empty, newest) : PortableFiles.FillAddress(current, newest);
            while (true)
            {
                var answer = Dlg.Input(api, "Download Link of " + game.Name, "On its site, right-click the portable download and copy the link. Newest version: " + newest, text, "OK");
                if (answer == null)
                {
                    return null;
                }

                text = answer.Trim();
                Uri uri;
                if (!Uri.TryCreate(text, UriKind.Absolute, out uri) || uri.Scheme != "https")
                {
                    Dlg.Say(api, "That Link Can't Be Used", "It has to be a full address that starts with https://.");
                    continue;
                }

                var address = PortableFiles.MakeAddress(text, new[] { newest, game.Version });
                if (!PortableFiles.HasVersion(address))
                {
                    var use = Dlg.Ask(api, "No Version in This Link", "The link has neither " + newest + " nor " + game.Version + " in it, so the same address is used for every update. That's right if the site always keeps its newest file there.",
                        "Change Link", "Use It");
                    if (use != 1)
                    {
                        continue;
                    }
                }

                return address;
            }
        }

        /// <summary>The project, package or address for a kind of source. Null = cancelled or not possible.</summary>
        private string AskPlace(string origin, Game game, string source, string current)
        {
            if (origin == FromHub)
            {
                return AskRepo(game, current);
            }

            if (origin == FromPackage)
            {
                var id = WingetId(source);
                if (id == null)
                {
                    Dlg.Say(api, "No Winget Source", "Pick Winget as its source first, with one package id.");
                }

                return id;
            }

            if (origin == FromPaf)
            {
                if (PafPage(source) == null)
                {
                    Dlg.Say(api, "No PortableApps.com Source", "Pick PortableApps.com as its source first.");
                }

                return PafPage(source);
            }

            if (!TellsVersion(source))
            {
                Dlg.Say(api, "The Version Is Missing", "Pick a source first, so the Toolkit can learn about new versions.");
                return null;
            }

            return AskAddress(game, source, current);
        }

        /// <summary>The best first choice for an app that isn't set up yet. False = cancelled.</summary>
        private bool FirstPlace(Game game, string source, string hubGuess, out string origin, out string place)
        {
            origin = FromHub;
            place = GitHubRepo(source);
            if (place != null)
            {
                return true;
            }

            if (PafPage(source) != null)
            {
                origin = FromPaf;
                place = PafPage(source);
                return true;
            }

            var id = WingetId(source);
            if (id != null)
            {
                var kinds = new List<string>();
                if (!Work("Asking Winget what it has of " + game.Name + "...", "Couldn't Ask Winget", progress => kinds = WingetKinds(id, null)))
                {
                    return false;
                }

                if (kinds.Count > 0)
                {
                    origin = FromPackage;
                    place = id;
                    return true;
                }

                var answer = Dlg.Ask(api, "Where Do " + game.Name + "'s Files Come From?", "Winget only has an installer for it, which would break the portable copy.\n" +
                    "If its site has a portable download, use that link. Winget still tells when there is a new version.", "Cancel", "GitHub...", "Download Link...");
                if (answer <= 0)
                {
                    return false;
                }

                origin = answer == 1 ? FromHub : FromAddress;
            }

            else if (ChocoId(source) != null || PageAddress(source) != null || FileAddress(source) != null)
            {
                origin = FromAddress; // these only tell the version
            }

            place = AskPlace(origin, game, source, origin == FromHub ? hubGuess : null);
            return place != null;
        }
    }
}
