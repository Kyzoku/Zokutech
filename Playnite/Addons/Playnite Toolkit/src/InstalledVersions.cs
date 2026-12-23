using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Reads an app's version from its own program, for apps the user updates (often with their built-in updater).
    /// Also the monthly rule for projects that keep replacing one unnumbered release, such as DuckStation's "latest".
    /// </summary>
    internal partial class AppUpdates
    {
        private class ProgramVersion
        {
            public string Raw;      // as the program says it: 0.1.13282
            public DateTime Made;   // the file's date: when it was put there
            public string File;
        }

        /// <summary>The program behind an entry: the chosen installed file, else its play action; a wrapper leads to the real one. Null = none.</summary>
        private string ProgramOf(Game game)
        {
            string file;
            if (!LoadInstalled().Files.TryGetValue(game.Id, out file) || !IsProgram(file))
            {
                file = DerivedFile(game);
            }

            if (!IsProgram(file))
            {
                return null;
            }

            var from = string.Empty;
            return RealProgram(file, ref from);
        }

        private static bool IsProgram(string file)
        {
            return !string.IsNullOrEmpty(file) && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(file);
        }

        /// <summary>Null when there is no program, or it has no version inside. Like: versions whose way of writing is preferred.</summary>
        private ProgramVersion ReadProgram(Game game, params string[] like)
        {
            try
            {
                if (IsApp(game) && Plain(game.Name) == "playnite")
                {
                    // its own files all say 1.0, but the running Playnite tells its version
                    var running = Path.Combine(api.Paths.ApplicationPath, "Playnite.DesktopApp.exe");
                    return new ProgramVersion { Raw = api.ApplicationInfo.ApplicationVersion.ToString(), Made = File.GetLastWriteTime(running).Date, File = running };
                }

                var file = ProgramOf(game);
                if (file == null)
                {
                    return null;
                }

                // PortableApps.com: the program is only a launcher with a version of its own
                var note = Path.Combine(Path.GetDirectoryName(file), "App", "AppInfo", "appinfo.ini");
                var told = File.Exists(note) ? LauncherVersion(File.ReadAllText(note)) : null;
                if (told != null)
                {
                    return new ProgramVersion { Raw = told, Made = File.GetLastWriteTime(note).Date, File = note };
                }

                var own = OwnRecord(file, like);
                if (own != null)
                {
                    return own;
                }

                var info = FileVersionInfo.GetVersionInfo(file);
                var all = new[] { info.ProductVersion, info.FileVersion }.Select(v => Regex.Match(v ?? string.Empty, @"\d+(?:\.\d+)+").Value).Where(v => v.Trim('0', '.').Length > 0).ToList(); // 0.0.0.0 means its makers never filled it in (FurMark)
                var raw = all.FirstOrDefault(v => like.Any(l => Numbers(l).Count == Numbers(v).Count)) ?? all.FirstOrDefault();
                if (raw == null || Regex.IsMatch(raw, @"^1(\.0)+$"))
                {
                    // nobody numbered this one (PowerChute's tray program always says 1.0), so the app's other programs are asked
                    var better = VersionBeside(game, file, info.ProductName, like);
                    if (better != null)
                    {
                        return better;
                    }
                }

                return raw == null ? null : new ProgramVersion { Raw = raw, Made = File.GetLastWriteTime(file).Date, File = file };
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't read the version of " + game.Name + "'s program: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// The version in another program of the same product: in the program's folder or the two above it, never in a
        /// folder that apps share. One written as the entry writes it goes first. Null = none.
        /// </summary>
        private static ProgramVersion VersionBeside(Game game, string program, string product, string[] like)
        {
            var name = Regex.Replace(game.Name ?? string.Empty, @"\s*[\[(].*$", string.Empty).Trim();
            var shared = new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)", "SystemRoot", "LOCALAPPDATA", "APPDATA", "USERPROFILE", "ProgramData" }
                .Select(Environment.GetEnvironmentVariable).Where(p => !string.IsNullOrEmpty(p)).Select(p => p.TrimEnd('\\')).ToList();
            var found = new List<ProgramVersion>();
            var folder = Path.GetDirectoryName(program);
            for (var level = 0; level < 3 && folder != null && Path.GetDirectoryName(folder) != null && !shared.Contains(folder, StringComparer.OrdinalIgnoreCase); level++)
            {
                foreach (var file in Directory.GetFiles(folder, "*.exe").Where(f => !string.Equals(f, program, StringComparison.OrdinalIgnoreCase)))
                {
                    var info = FileVersionInfo.GetVersionInfo(file);
                    var theirs = (info.ProductName ?? string.Empty).Trim();
                    var raw = Regex.Match(info.ProductVersion ?? info.FileVersion ?? string.Empty, @"\d+(?:\.\d+)+").Value;
                    if (theirs.Length > 2 && (string.Equals(theirs, (product ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(theirs, name, StringComparison.OrdinalIgnoreCase)) &&
                        raw.Trim('0', '.').Length > 0 && !Regex.IsMatch(raw, @"^1(\.0)+$"))
                    {
                        found.Add(new ProgramVersion { Raw = raw, Made = File.GetLastWriteTime(file).Date, File = file });
                    }
                }

                folder = Path.GetDirectoryName(folder);
            }

            return found.FirstOrDefault(v => like.Any(l => Numbers(l).Count > 0 && Numbers(WriteLike(v.Raw, l, null)).Count == Numbers(l).Count)) ?? found.FirstOrDefault();
        }

        /// <summary>What an app that updates itself wrote down about it: JDownloader's build.json, RPCS3's update history.</summary>
        private static ProgramVersion OwnRecord(string program, string[] like)
        {
            var folder = Path.GetDirectoryName(program);
            var note = Path.Combine(folder, "build.json");
            if (File.Exists(note) && Path.GetFileName(program).StartsWith("JDownloader", StringComparison.OrdinalIgnoreCase))
            {
                string version;
                DateTime? made;
                ReadJDownloader(File.ReadAllText(note), like.FirstOrDefault(), out version, out made);
                return version == null ? null : new ProgramVersion { Raw = version, Made = made ?? File.GetLastWriteTime(note).Date, File = note };
            }

            note = Path.Combine(folder, "update_history.log");
            if (File.Exists(note) && Path.GetFileName(program).Equals("rpcs3.exe", StringComparison.OrdinalIgnoreCase) &&
                File.GetLastWriteTime(note) >= File.GetLastWriteTime(program).AddMinutes(-2)) // older when something else updated it since
            {
                var last = Regex.Matches(File.ReadAllText(note), @"to ""(\d[\d.\-]+)""").Cast<Match>().LastOrDefault();
                return last == null ? null : new ProgramVersion { Raw = last.Groups[1].Value, Made = File.GetLastWriteTime(program).Date, File = note };
            }

            return null;
        }

        /// <summary>
        /// JDownloader's build as its About window lists it: 2.0, then core, updater, AppWork utilities, browser and update
        /// client (2.0.50639.5770.4055.52119.1061). Only the core's when the entry has just a number.
        /// </summary>
        internal static void ReadJDownloader(string json, string entry, out string version, out DateTime? made)
        {
            var all = new[] { "JDownloaderRevision", "JDownloaderUpdaterRevision", "AppWorkUtilsRevision", "JDBrowserRevision", "UpdateClientV2Revision" }
                .Select(k => Regex.Match(json, "\"" + k + "\"\\s*:\\s*(\\d+)").Groups[1].Value).ToList();
            var revision = all[0];
            var stamp = Regex.Match(json, @"""buildTimestamp""\s*:\s*(\d{12,14})").Groups[1].Value;
            version = revision.Length == 0 ? null : Regex.IsMatch(Bare(entry), @"^\D*\d{3,}\D*$") ? revision : "2.0." + string.Join(".", all.Where(a => a.Length > 0).ToArray());
            made = stamp.Length == 0 ? (DateTime?)null : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(long.Parse(stamp)).ToLocalTime().Date;
        }

        private static bool UpdatesItself(string source)
        {
            return source != null && source.Trim().Equals("self", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>For an app that updates itself: its entry follows the version that is installed.</summary>
        private void FollowInstalled(App app)
        {
            var game = api.Database.Games.Get(app.Id);
            var program = game == null ? null : ReadProgram(game, app.Version);
            if (program == null)
            {
                throw new InvalidOperationException("the version couldn't be read from its program. Its play action has to point to the program itself");
            }

            var now = WriteLike(program.Raw, app.Version, null);
            if (SameNumbers(now, app.Version))
            {
                return;
            }

            WriteVersion(new Found { Id = app.Id, Name = app.Name, OldVersion = app.Version, NewVersion = now, Date = program.Made });
            Util.Log("It updated itself: " + app.Name + " " + app.Version + " -> " + now);
            OnUi(() => Toast.Show(api, app.Name + " updated itself to " + now + "; its entry is up to date again."));
        }

        /// <summary>The app's version in a PortableApps.com appinfo.ini, or null.</summary>
        internal static string LauncherVersion(string ini)
        {
            var version = Regex.Match(ini, @"(?mi)^\s*DisplayVersion\s*=\s*[^\d\r\n]*(\d+(?:\.\d+)+)").Groups[1].Value;
            return version.Length == 0 ? null : version;
        }

        private static string Bare(string version)
        {
            return Regex.Replace(version ?? string.Empty, @"\s*\[[^\]]*\]", string.Empty).Trim();
        }

        private static List<string> Numbers(string version)
        {
            var bare = Bare(version);
            return IsCommit(bare) ? new List<string>() : Regex.Matches(bare, @"\d+").Cast<Match>().Select(m => m.Value).ToList();
        }

        /// <summary>Writes a program's version the way the entry (or else the release) writes it: 0.1.13282 becomes 0.1-13282.</summary>
        internal static string WriteLike(string raw, string entry, string release)
        {
            var label = Regex.Match(entry ?? string.Empty, @"\s*\[[^\]]*\]\s*$").Value.TrimEnd();
            foreach (var model in new[] { entry, release })
            {
                var parts = Numbers(raw);
                var wanted = Numbers(model).Count;
                while (wanted > 1 && parts.Count > wanted && parts[parts.Count - 1].Trim('0').Length == 0)
                {
                    parts.RemoveAt(parts.Count - 1); // 1.19.2.0 is 1.19.2
                }

                if (wanted > 0 && parts.Count == wanted)
                {
                    var next = 0;
                    return Regex.Replace(Bare(model), @"\d+", m => parts[next++]) + label;
                }
            }

            return raw + label;
        }

        // ------------------------------------------------------------ PortableApps.com programs

        /// <summary>The folder a PortableApps.com installer has to go in, or null when the app isn't one of those.</summary>
        private string PortableAppsFolder(Game game)
        {
            string problem;
            var root = PortableRoot(game, out problem);
            return root == null ? null : new[] { root, Path.Combine(root, "Data") }.FirstOrDefault(f =>
            {
                var note = Path.Combine(f, "App", "AppInfo", "appinfo.ini");
                return File.Exists(note) && Regex.IsMatch(File.ReadAllText(note), @"(?mi)^\s*Type\s*=\s*PortableApps(\.com)?Format");
            });
        }

        /// <summary>These come as an installer that goes over the old copy, so the user runs it. Says how, and gets things ready.</summary>
        private void ShowPortableAppsHelp(Game game, string folder)
        {
            var page = game.Links == null ? null : game.Links.Select(l => l.Url ?? string.Empty).FirstOrDefault(IsPortableAppsPage);
            if (page == null)
            {
                var home = Regex.Match(File.ReadAllText(Path.Combine(folder, "App", "AppInfo", "appinfo.ini")), @"(?mi)^\s*Homepage\s*=\s*(\S+)").Groups[1].Value;
                page = IsPortableAppsPage(home) ? home : null;
            }

            var state = Load();
            string source;
            state.Sources.TryGetValue(game.Id, out source);
            var follow = page != null && (source ?? string.Empty).IndexOf("portableapps.com", StringComparison.OrdinalIgnoreCase) < 0;
            var buttons = new List<string> { "Close" };
            if (follow)
            {
                buttons.Add("Check PortableApps from Now On");
            }

            if (page != null)
            {
                buttons.Add("Open Page and Copy Folder");
            }

            var text = game.Name + " is from PortableApps.com, which gives an installer (.paf.exe) that goes over the old copy. Your data is kept.\n\n" +
                "1. Download the installer from its PortableApps page.\n" +
                "2. Close " + game.Name + ", run the installer and set its destination to exactly this folder:\n     " + folder + "\n" +
                "3. Come back to App Updates, tick " + game.Name + " and choose Mark as Updated." +
                (follow ? "\n\nIts updates are now looked up at " + (source ?? "nowhere") + ". PortableApps can be a little later, so it's better to check there." : string.Empty);
            while (true)
            {
                var answer = Dlg.Ask(api, "How to Update " + game.Name, text, buttons.ToArray());
                var choice = answer < 0 ? "Close" : buttons[answer];
                if (choice.StartsWith("Check"))
                {
                    state = Load();
                    state.Sources[game.Id] = "page:" + page + " > Version";
                    Save(state);
                    buttons.Remove(choice);
                    text = text.Substring(0, text.LastIndexOf("\n\n", StringComparison.Ordinal)) + "\n\nDone: its updates are now looked up on its PortableApps page.";
                    continue;
                }

                if (choice.StartsWith("Open"))
                {
                    try
                    {
                        System.Windows.Clipboard.SetText(folder);
                        Toast.Show(api, "The folder is copied. Paste it as the installer's destination.");
                    }
                    catch (Exception)
                    {
                        // another program holds the clipboard; the folder is in the message
                    }

                    Process.Start(page);
                }

                return;
            }
        }

        private static bool IsPortableAppsPage(string url)
        {
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme.StartsWith("http") &&
                   (uri.Host.Equals("portableapps.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".portableapps.com", StringComparison.OrdinalIgnoreCase));
        }

        // ------------------------------------------------------------ a release that is replaced over and over

        /// <summary>
        /// A project whose current build has no number: offered once a month at most, and only when the build on GitHub
        /// is newer than the entry's date.
        /// </summary>
        private static Found CompareBuild(App app, Release release)
        {
            var built = release.Built.Value;
            return !BuildIsDue(app.Date, built, DateTime.Today)
                ? null
                : NewBuild(app, release);
        }

        private static Found NewBuild(App app, Release release)
        {
            return new Found
            {
                Id = app.Id,
                Name = app.Name,
                OldVersion = app.Version ?? string.Empty,
                NewVersion = release.Version ?? string.Empty,
                Date = release.Built.Value.Date,
                Rolling = true,
                Sure = true,
                Page = release.Page
            };
        }

        /// <summary>For an app the Toolkit updates itself: every newer build counts, since it knows which build it put there.</summary>
        private Found CompareBuild(App app, Release release, Game game, PortableSetup setup)
        {
            var file = ProgramOf(game);
            return HasBuild(setup == null ? null : setup.Built, app.Date, file == null ? (DateTime?)null : File.GetLastWriteTime(file), release.Built.Value)
                ? null
                : NewBuild(app, release);
        }

        /// <summary>
        /// True when the build is already there. Installed: the build the Toolkit put there. Written: the program file's own
        /// time, which is later than the build when the app's own updater fetched it.
        /// </summary>
        internal static bool HasBuild(DateTime? installed, DateTime? entry, DateTime? written, DateTime build)
        {
            if (written.HasValue && written.Value > build)
            {
                return true;
            }

            return installed.HasValue ? build <= installed.Value.AddSeconds(1) : entry.HasValue && build.Date <= entry.Value.Date;
        }

        /// <summary>Takes the version from a freshly downloaded program, since the release has no number.</summary>
        private static void VersionFromProgram(Found found, Release release, Dictionary<string, string> download)
        {
            foreach (var file in download.Where(d => d.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && d.Key.IndexOf('\\') < 0)
                .Select(d => d.Value).OrderByDescending(f => new FileInfo(f).Length))
            {
                var info = FileVersionInfo.GetVersionInfo(file);
                var raw = new[] { info.ProductVersion, info.FileVersion }.Select(v => Regex.Match(v ?? string.Empty, @"\d+(?:\.\d+)+").Value).FirstOrDefault(v => v.Length > 0);
                if (raw != null)
                {
                    found.NewVersion = WriteLike(raw, found.OldVersion, release.Version);
                    return;
                }
            }

            found.NewVersion = "Build " + release.Built.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------ letting the Toolkit update an app outside Apps (Portable)

        private static readonly HashSet<Guid> handled = new HashSet<Guid>(); // apps with a Portable Setup

        private static void Handled(IEnumerable<Guid> ids)
        {
            lock (handled)
            {
                handled.Clear();
                handled.UnionWith(ids);
            }
        }

        private static bool HasSetup(Game game)
        {
            lock (handled)
            {
                return handled.Contains(game.Id);
            }
        }

        private static bool InPortableCategory(Game game)
        {
            return InCategory(game, "Apps (Portable)");
        }

        private static bool InCategory(Game game, string name)
        {
            return game.Categories != null && game.Categories.Any(c => (c.Name ?? string.Empty).IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>True for apps whose own folder can be updated by replacing files: not Winget's, whose installers do that.</summary>
        internal static bool CanSetUp(Game game)
        {
            return game != null && (IsPortable(game) || (InCategory(game, "Apps (") && !InCategory(game, "Apps (Winget)")));
        }

        /// <summary>Back to updating it by hand. Nothing in its folder changes.</summary>
        private void ForgetSetup(Game game)
        {
            lock (portableLock)
            {
                var all = LoadPortable();
                all.Remove(game.Id);
                WritePortable(all);
            }
        }

        internal static bool BuildIsDue(DateTime? mine, DateTime built, DateTime today)
        {
            return !mine.HasValue || (built.Date > mine.Value.Date && (mine.Value.Year < today.Year || (mine.Value.Year == today.Year && mine.Value.Month < today.Month)));
        }

        /// <summary>The day the build in the program was released: GitHub's date, unless the program is older than that.</summary>
        private DateTime BuildDate(Game game, DateTime known, DateTime made)
        {
            string source;
            Load().Sources.TryGetValue(game.Id, out source);
            known = known.Date;
            var repo = GitHubRepo(source);
            var date = known;
            if (repo != null)
            {
                try
                {
                    date = (FromGitHub(repo).Built ?? known).Date; // it may have been replaced since the last check
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't look up the build date of " + game.Name + ": " + ex.Message);
                }
            }

            return made < date ? made : date;
        }

        // ------------------------------------------------------------ Mark as Updated

        /// <summary>Marks an app the user updated, with the version its program really has. Null = left on the list.</summary>
        private string MarkByProgram(UpdateRow row)
        {
            var found = row.Found;
            var game = row.Game;
            var program = ReadProgram(game, found.OldVersion, found.NewVersion);
            if (program == null)
            {
                if (found.Rolling)
                {
                    var answer = api.Dialogs.SelectString("The Toolkit can't read the version from " + game.Name + "'s program. Which version does it show now?", ToolkitPlugin.Title, found.OldVersion);
                    if (!answer.Result || answer.SelectedString.Trim().Length == 0)
                    {
                        return null;
                    }

                    found.NewVersion = answer.SelectedString.Trim();
                }

                WriteVersion(found);
                return found.NewVersion;
            }

            var real = WriteLike(program.Raw, found.OldVersion, found.NewVersion);
            if (found.Rolling)
            {
                if (SameNumbers(real, found.OldVersion) && program.Made < found.Date.Date)
                {
                    Dlg.Say(api, game.Name + " Isn't Updated Yet", "Its program still says " + real + ". Update it first, then mark it.");
                    return null;
                }

                var day = found.Date;
                Work("Looking up the build's date...", "Couldn't Look Up the Date", progress => day = BuildDate(game, found.Date, program.Made));
                found.Date = day;
                found.NewVersion = real;
                WriteVersion(found);
                return real;
            }

            var order = CompareNumbers(Bare(real), Bare(found.NewVersion));
            var alike = Numbers(real).Count == Numbers(found.NewVersion).Count && Numbers(real).Count > 0;
            if (order < 0 && alike)
            {
                var choice = Dlg.Ask(api, game.Name + " Still Says " + real, "The new version is " + found.NewVersion + ", but the program in its folder is " + real + ".\n" + program.File,
                    "Cancel", "Mark as " + found.NewVersion + " Anyway", "Correct It to " + real);
                if (choice == 2)
                {
                    CorrectEntry(game, real, program.Made);
                    return null; // the update is still waiting
                }

                if (choice != 1)
                {
                    return null;
                }
            }
            else if (order > 0 && alike && Numbers(real)[0] == Numbers(found.NewVersion)[0])
            {
                found.NewVersion = real; // its own updater was ahead of the list
                found.Date = program.Made;
            }

            WriteVersion(found);
            return found.NewVersion;
        }

        private static bool SameNumbers(string a, string b)
        {
            return Numbers(a).SequenceEqual(Numbers(b));
        }

        /// <summary>Puts the real version in the entry and keeps a waiting update on the list.</summary>
        private void CorrectEntry(Game game, string version, DateTime date)
        {
            var waiting = Load().Pending.Where(p => p.Id == game.Id).ToList();
            SetVersion(game, version, date);
            if (waiting.Count > 0)
            {
                waiting.ForEach(w => w.OldVersion = version);
                var state = Load();
                state.Pending.AddRange(waiting);
                Save(state);
            }
        }

        // ------------------------------------------------------------ Read Version from Program

        /// <summary>For apps updated outside the Toolkit: takes each version from the program itself.</summary>
        public void ReadVersions(List<Game> games)
        {
            var changes = new List<Tuple<Game, string, DateTime>>();
            var same = 0;
            var unknown = new List<string>();
            if (!Work("Reading the programs...", "Couldn't Read the Versions", progress =>
            {
                foreach (var game in games.OrderBy(g => g.Name))
                {
                    var program = ReadProgram(game, game.Version);
                    if (program == null)
                    {
                        unknown.Add(game.Name);
                        continue;
                    }

                    var real = WriteLike(program.Raw, game.Version, null);
                    if (SameNumbers(real, game.Version) || SameVersion(game.Version, program.Raw))
                    {
                        same++;
                        continue;
                    }

                    changes.Add(Tuple.Create(game, real, BuildDate(game, program.Made, program.Made)));
                }
            }))
            {
                return;
            }

            var rest = (same > 0 ? "\n" + same + " already right." : string.Empty) +
                (unknown.Count > 0 ? "\nNo version to read: " + string.Join(", ", unknown.Take(15).ToArray()) + (unknown.Count > 15 ? " and " + (unknown.Count - 15) + " more" : string.Empty) + "." : string.Empty);
            if (changes.Count == 0)
            {
                Dlg.Say(api, "Nothing to Change", rest.Trim());
                return;
            }

            var shown = string.Join("\n", changes.Take(20).Select(c => c.Item1.Name + ":  " + (string.IsNullOrEmpty(c.Item1.Version) ? "none" : c.Item1.Version) + "  \u2192  " + c.Item2 + "  (" + Day(c.Item3) + ")").ToArray()) +
                (changes.Count > 20 ? "\n... and " + (changes.Count - 20) + " more" : string.Empty);
            if (Dlg.Ask(api, "Use the Programs' Versions?", shown + "\n" + rest, "Cancel", "Change " + changes.Count) != 1)
            {
                return;
            }

            changes.ForEach(c => SetVersion(c.Item1, c.Item2, c.Item3));
            ages.RunIfOn();
            Toast.Show(api, changes.Count == 1 ? changes[0].Item1.Name + " is now " + changes[0].Item2 + "." : changes.Count + " versions corrected.");
        }
    }
}
