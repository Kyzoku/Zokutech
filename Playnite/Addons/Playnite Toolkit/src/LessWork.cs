using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// The parts of app updates that need nobody: noticing what is already updated, installing through Winget, setting up
    /// portable apps in one go, and finding sources for apps that have none.
    /// </summary>
    internal partial class AppUpdates
    {
        // ------------------------------------------------------------ apps that are already updated

        /// <summary>
        /// Writes the version of waiting updates that turn out to be installed: by UniGetUI, by the app's own updater or by
        /// hand. Returns "Name version" for each. AskWinget: also ask Winget, which takes a few seconds.
        /// </summary>
        private List<string> NoticeUpdated(bool askWinget)
        {
            using (ActivityLog.Auto())
            {
                return NoticeUpdatedCore(askWinget);
            }
        }

        private List<string> NoticeUpdatedCore(bool askWinget)
        {
            var done = new List<string>();
            var state = Load();
            var apps = Apps(state).Where(a => !a.Ignored).ToDictionary(a => a.Id);
            var waiting = state.Finish.Concat(state.Pending).Where(f => apps.ContainsKey(f.Id)).ToList();
            var installed = askWinget && waiting.Any(f => IsWingetSource(apps[f.Id].Source)) ? InstalledWinget() : null;
            foreach (var found in waiting)
            {
                try
                {
                    var app = apps[found.Id];
                    var game = api.Database.Games.Get(found.Id);
                    if (game == null)
                    {
                        continue;
                    }

                    if (!found.Rolling && RunsOnline(game))
                    {
                        WriteVersion(found, "Already updated"); // it always runs the newest version
                        done.Add(found.Name + " " + found.NewVersion);
                        continue;
                    }

                    string now;
                    if (installed != null && !IsPortable(game) && IsWingetSource(app.Source) &&
                        IsUpdated(WingetPackages(app.Source).Select(p => p[0]), installed, found.NewVersion, out now) == true)
                    {
                        var old = StillOld(game, app, found);
                        if (old != null)
                        {
                            Util.Log("Winget says " + found.Name + " is " + now + ", but its program is still " + old + "; the update stays on the list");
                            continue;
                        }

                        if (IsWingetApp(app) && state.Finish.All(f => f.Id != found.Id))
                        {
                            Enqueue(found.Id); // updated outside the Toolkit, so its installer isn't backed up yet
                        }

                        WriteVersion(found, "Already updated");
                        done.Add(found.Name + " " + found.NewVersion);
                        continue;
                    }

                    if (IsWingetApp(app))
                    {
                        continue; // only Winget's word counts for these
                    }

                    var program = ReadProgram(game, found.OldVersion, found.NewVersion);
                    if (program == null)
                    {
                        continue;
                    }

                    var real = WriteLike(program.Raw, found.OldVersion, found.NewVersion);
                    if (SameNumbers(real, found.OldVersion))
                    {
                        continue;
                    }

                    var order = CompareNumbers(Bare(real), Bare(found.NewVersion));
                    var alike = Numbers(real).Count > 1 && Numbers(real).Count == Numbers(found.NewVersion).Count;
                    if (found.Rolling)
                    {
                        if (Numbers(real).Count != Numbers(found.OldVersion).Count || CompareNumbers(Bare(real), Bare(found.OldVersion)) <= 0)
                        {
                            continue;
                        }

                        found.Date = BuildDate(game, found.Date, program.Made);
                        found.NewVersion = real;
                    }
                    else if (!alike || order < 0 || (order > 0 && Numbers(real)[0] != Numbers(found.NewVersion)[0]))
                    {
                        continue;
                    }
                    else if (order > 0)
                    {
                        found.NewVersion = real;
                        found.Date = program.Made;
                    }

                    WriteVersion(found, "Already updated");
                    done.Add(found.Name + " " + found.NewVersion);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: couldn't look at " + found.Name);
                }
            }

            if (done.Count > 0)
            {
                Util.Log("Already updated, version written: " + string.Join(", ", done.ToArray()));
                OnUi(() => ages.RunIfOn());
            }

            return done;
        }

        /// <summary>The same with a progress window, before a list is shown.</summary>
        private void LookForUpdated(bool askWinget)
        {
            var done = new List<string>();
            if (Work("Looking for apps that are already updated...", "Couldn't Look at the Installed Versions", progress => done = NoticeUpdated(askWinget)) && done.Count > 0)
            {
                Toast.Show(api, "Already updated: " + string.Join(", ", done.Take(5).ToArray()) + (done.Count > 5 ? " and " + (done.Count - 5) + " more" : string.Empty) + ".");
            }
        }

        private static bool IsWingetSource(string source)
        {
            return source != null && source.StartsWith("winget:", StringComparison.OrdinalIgnoreCase);
        }

        private void Enqueue(Guid id)
        {
            var state = Load();
            if (!state.Queue.Contains(id))
            {
                state.Queue.Add(id);
                Save(state);
            }
        }

        /// <summary>For Recent Activity: an installer the daily run backed up, or couldn't.</summary>
        private static void NoteInstaller(Game game, string version, string problem, bool byUser = false)
        {
            using (byUser ? null : ActivityLog.Auto())
            {
                if (problem != null)
                {
                    ActivityLog.Problem(ActivityLog.Backups, "installer", game.Id, game.Name, "Installer not backed up: " + problem);
                    return;
                }

                var link = game.Links == null ? null : game.Links.FirstOrDefault(l => string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase));
                ActivityLog.Add(new ActivityLog.Entry
                {
                    Kind = ActivityLog.Backups,
                    Topic = "installer",
                    Game = game.Id,
                    Name = game.Name,
                    Did = "Installer backed up" + (string.IsNullOrEmpty(version) ? string.Empty : ", " + version),
                    Folder = link == null ? null : link.Url
                });
            }
        }

        /// <summary>In the daily run: gets the installers that are still to be backed up, a few a day.</summary>
        private void BackUpWaiting()
        {
            var state = Load();
            var apps = Apps(state).Where(a => !a.Ignored && IsWingetApp(a)).ToDictionary(a => a.Id);
            foreach (var id in state.Queue.Concat(OutOfDate(state)).Distinct().Where(apps.ContainsKey).Take(8).ToList())
            {
                var game = api.Database.Games.Get(id);
                var app = apps[id];
                if (game == null || state.Pending.Any(p => p.Id == id))
                {
                    continue; // with an update waiting, the installer comes with that
                }

                var problem = BackUpInstaller(game, WingetPackages(app.Source), CancellationToken.None);
                Util.Log("Installer backup (daily): " + game.Name + ": " + (problem ?? "done"));
                NoteInstaller(game, app.Version, problem);
                if (problem == null)
                {
                    var latest = Load();
                    latest.Queue.RemoveAll(q => q == id);
                    if (app.Date.HasValue)
                    {
                        latest.Have[id] = app.Date.Value;
                    }

                    Save(latest);
                }
            }
        }

        // ------------------------------------------------------------ installing through Winget

        private const string StillInstalling = "still installing";

        /// <summary>
        /// Lets Winget install the new version, as UniGetUI does. Null when it said it worked, else why not.
        /// Again: installs it over itself, for when Winget already believes it is updated.
        /// </summary>
        private static string UpgradeByWinget(string id, bool again, CancellationToken cancel)
        {
            var start = new ProcessStartInfo("winget", (again ? "install --force" : "upgrade") + " --id \"" + id.Replace("\"", string.Empty) +
                "\" --exact --source winget --silent --accept-source-agreements --accept-package-agreements --disable-interactivity")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var process = Process.Start(start))
            {
                // an installer that is stopped halfway can leave a broken app, so Stop only stops the waiting
                var time = Stopwatch.StartNew();
                while (!process.WaitForExit(500))
                {
                    if (cancel.IsCancellationRequested)
                    {
                        return StillInstalling + " when you stopped";
                    }

                    if (time.Elapsed.TotalMinutes > 30)
                    {
                        return StillInstalling + " after 30 minutes";
                    }
                }

                switch ((uint)process.ExitCode)
                {
                    case 0: return null;
                    case 0x8A150014: return "Winget doesn't see it as installed";
                    case 0x8A15002B: return "Winget has no newer version for the way it is installed";
                    case 0x8A150103:
                    case 0x8A150101: return "it is running; close it first";
                    case 0x8A150102: return "another installation is running";
                    case 0x8A15010C: return "it was cancelled";
                    case 0x8A150109:
                    case 0x8A15010A: return "Windows has to restart first";
                    default: return "Winget said 0x" + ((uint)process.ExitCode).ToString("X8");
                }
            }
        }

        /// <summary>True when Winget's package is a Store style one (msix) and the copy on this PC isn't, as with ImageGlass 10.</summary>
        private static bool BecomesStoreApp(string id)
        {
            var type = Regex.Match(Winget("show --id \"" + id.Replace("\"", string.Empty) + "\" --exact --source winget"), @"(?m)^\s*Installer Type:\s*(\S+)");
            if (!type.Success || !IsStoreType(type.Groups[1].Value))
            {
                return false;
            }

            var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            return Directory.Exists(packages) && !IsPackageOf(id, Directory.GetDirectories(packages).Select(Path.GetFileName));
        }

        /// <summary>Is the app already there as a package? Its name differs from Winget's: ohmyposh.cli_96v5... is JanDeDobbeleer.OhMyPosh.</summary>
        internal static bool IsPackageOf(string id, IEnumerable<string> packages)
        {
            var name = Regex.Replace(id.Split('.').Last(), @"[\W_]+", string.Empty);
            return packages.Any(p => Regex.Replace(p.Split('_')[0], @"[\W_]+", string.Empty).IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static bool IsStoreType(string type)
        {
            return Regex.IsMatch(type, "^(?:msix|appx)", RegexOptions.IgnoreCase);
        }

        // ------------------------------------------------------------ Set Up All

        private bool IsPlaynite(Game game)
        {
            string problem;
            return PortableRoot(game, out problem) == null && problem != null && problem.StartsWith("Playnite can't");
        }

        private List<Game> NeedSetup()
        {
            var state = Load();
            var setups = LoadPortable();
            return Apps(state).Where(a => !a.Ignored && a.Source != null).Select(a => new { App = a, Game = api.Database.Games.Get(a.Id) })
                .Where(p => p.Game != null && InPortableCategory(p.Game) && !IsPlaynite(p.Game) && !RunsOnline(p.Game) && !HasSteps(p.Game, p.App.Source))
                .Where(p =>
                {
                    PortableSetup setup;
                    setups.TryGetValue(p.App.Id, out setup);
                    return !CanUpdate(setup, p.App.Source) && (GitHubRepo(p.App.Source) != null || WingetId(p.App.Source) != null ||
                        FileAddress(p.App.Source) != null || PafPage(p.App.Source) != null || PageAddress(p.App.Source) != null);
                }).Select(p => p.Game).OrderBy(g => g.Name).ToList();
        }

        /// <summary>Sets up every portable app where nothing has to be decided. The first update of each still shows its preview.</summary>
        public void SetUpAll()
        {
            var games = NeedSetup();
            if (games.Count == 0)
            {
                Dlg.Say(api, "Nothing to Set Up", "Every portable app with a source is set up already.");
                return;
            }

            if (Dlg.Ask(api, "Set Up " + games.Count + (games.Count == 1 ? " Portable App?" : " Portable Apps?"),
                    "It downloads a copy of each app to learn which files are yours. Nothing in their folders changes.\nApps where something isn't clear are left for you, with the reason.",
                    "Cancel", "Set Up All") != 1 || !TakePortable())
            {
                return;
            }

            var good = new List<string[]>();
            var left = new List<string[]>();
            try
            {
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.ProgressMaxValue = games.Count;
                    var log = UpdateLog();
                    foreach (var game in games)
                    {
                        if (progress.CancelToken.IsCancellationRequested)
                        {
                            break;
                        }

                        var title = "Setting up " + game.Name + "...  (" + (good.Count + left.Count + 1) + " of " + games.Count + ")";
                        progress.Text = title;
                        var temp = Util.NewTempDir();
                        try
                        {
                            good.Add(new[] { game.Name, SetUpAlone(game, temp, log, progress.CancelToken, Percent(progress, title + "\nDownloading")) });
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                        catch (Exception ex)
                        {
                            left.Add(new[] { game.Name, Explain(ex) });
                        }
                        finally
                        {
                            Util.DeleteDir(temp);
                        }

                        progress.CurrentProgressValue++;
                    }
                }, new GlobalProgressOptions("Setting up portable apps...", true) { IsIndeterminate = false });
            }
            finally
            {
                Interlocked.Exchange(ref portableBusy, 0);
            }

            Util.Log("Set Up All: " + string.Join(" | ", good.Select(g => "set up " + g[0] + ": " + g[1]).Concat(left.Select(l => "left " + l[0] + ": " + l[1])).ToArray()));
            Results("Set Up Updates", good.Count + left.Count == 0 ? "Stopped; nothing was set up."
                : good.Count + " of " + games.Count + " set up." + (left.Count > 0 ? " For the rest, click the app's name, then Set Up Updates." : string.Empty), panel =>
            {
                Dlg.AddGroup(panel, "Set Up", new SolidColorBrush(Ui.Good), good);
                Dlg.AddGroup(panel, "Left for You", new SolidColorBrush(Ui.Warn), left);
            });
        }

        /// <summary>Portable Setup without the window. Throws with the reason when anything needs a decision.</summary>
        private string SetUpAlone(Game game, string temp, List<string> log, CancellationToken cancel, Action<long, long> step)
        {
            string source, problem;
            Load().Sources.TryGetValue(game.Id, out source);
            var root = PortableRoot(game, out problem);
            if (root == null)
            {
                throw new InvalidOperationException(problem);
            }

            var wrong = FindWrongVersion(game, log);
            var fix = wrong == null ? null : wrong.Version; // when in doubt the older one: then the next update really replaces the files
            var fixDate = wrong == null ? null : wrong.Date;
            var sure = wrong == null || wrong.Sure;
            var program = ReadProgram(game, game.Version);
            if (program != null && Numbers(program.Raw).Count > 1 && !SameVersion(game.Version, program.Raw))
            {
                // the program knows best, as long as it writes its version like the entry and the entry is ahead of it
                var real = WriteLike(program.Raw, game.Version, null);
                if (Numbers(real).Count == Numbers(game.Version).Count && CompareNumbers(Bare(real), Bare(game.Version)) < 0 && Numbers(real)[0].Length == Numbers(game.Version)[0].Length)
                {
                    fix = real;
                    fixDate = program.Made;
                    sure = true;
                }
            }

            if (fix != null && !SameNumbers(fix, game.Version))
            {
                OnUi(() => SetVersion(game, fix, fixDate));
            }
            else
            {
                fix = null;
            }

            string origin = FromHub, place = GitHubRepo(source);
            var mine = ProgramOf(game);
            var home = PortableAppsFolder(game);
            var kit = KitOf(source);
            if (kit != null && (home != null || NeedsKit(kit, root)))
            {
                throw new InvalidOperationException("Its own portable version isn't in its folder yet. Click its name, then Set Up Updates.");
            }

            if (home != null || PafPage(source) != null)
            {
                // its files only fit the copy from PortableApps.com, wherever its version was looked up so far
                origin = FromPaf;
                place = PafPage(source) ?? PafPageOf(game, home);
                if (home == null || place == null || SevenZip() == null)
                {
                    throw new InvalidOperationException(home == null ? "The app in its folder isn't from PortableApps.com." : place == null ? "Its PortableApps.com page isn't known. Pick PortableApps.com as its source." : "7-Zip has to be installed to unpack it.");
                }
            }
            else if (KnownAddress(source) != null)
            {
                origin = FromAddress;
                place = KnownAddress(source);
            }
            else if (place == null && WingetId(source) != null)
            {
                origin = FromPackage;
                place = WingetId(source);
                if (WingetKinds(place, null).Count == 0)
                {
                    throw new InvalidOperationException("Winget only has an installer for it. It needs a download link.");
                }
            }
            else if (place == null)
            {
                origin = FromAddress;
                var release = FileAddress(source) != null ? null : FromPage(source, game.Name);
                place = FileAddress(source) ?? (release.Download == null ? null : PortableFiles.MakeAddress(release.Download, new[] { release.Version }));
                if (place == null)
                {
                    place = PageVersion.FindPlain(PageText(PageAddress(source)), PageAddress(source), game.Name, mine != null && IsWide(mine));
                }

                if (place == null)
                {
                    throw new InvalidOperationException("Its page has no download the Toolkit recognizes. It needs a download link.");
                }
            }

            bool exact;
            List<JToken> files;
            var found = FindRelease(origin, place, source, game.Name, game.Version, out exact, out files);
            exact &= sure;
            var tries = files;
            var part = origin == FromHub ? PartOf(source) : null;
            if (part != null)
            {
                if (SevenZip() == null)
                {
                    throw new InvalidOperationException("7-Zip has to be installed to take " + part.Program + " out of the download.");
                }

                tries = files.Where(f => Regex.IsMatch((string)f["name"], part.File, RegexOptions.IgnoreCase)).ToList();
                var there = PortableFiles.List(root).Select(r => PortableFiles.Full(root, r)).Where(f => string.Equals(Path.GetFileName(f), part.Program, StringComparison.OrdinalIgnoreCase) &&
                    (!PortableFiles.HasWrapper(root) || PortableFiles.Inside(f, Path.Combine(root, "Data")))).ToList();
                if (tries.Count != 1 || there.Count != 1)
                {
                    throw new InvalidOperationException(tries.Count != 1 ? "The release doesn't have the file " + part.Program + " comes in." : "It isn't clear which " + part.Program + " in its folder to replace.");
                }

                mine = there[0];
            }
            else if (kit != null)
            {
                tries = files.Where(f => Regex.IsMatch((string)f["name"], kit.File, RegexOptions.IgnoreCase)).ToList();
                if (tries.Count != 1)
                {
                    throw new InvalidOperationException("Its release has no installer the Toolkit knows.");
                }
            }
            else if (origin == FromHub)
            {
                // the program under its own name is the surest; then what looks like a portable Windows file
                var own = mine == null ? null : files.FirstOrDefault(f => string.Equals((string)f["name"], Path.GetFileName(mine), StringComparison.OrdinalIgnoreCase));
                tries = own != null || files.Count == 1 ? new List<JToken> { own ?? files[0] }
                    : files.Where(f => AssetScore((string)f["name"]) >= 2 && !Regex.IsMatch((string)f["name"], "setup|install", RegexOptions.IgnoreCase))
                        .OrderByDescending(f => AssetScore((string)f["name"])).ThenBy(f => ((string)f["name"]).EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
                if (tries.Count == 0)
                {
                    throw new InvalidOperationException("Its release has no file that is clearly the portable one.");
                }

                var top = AssetScore((string)tries[0]["name"]);
                // several look equally right: the one with the app's or its program's name (SubtitleEdit has a converter beside it)
                var fits = tries.Where(f => AssetScore((string)f["name"]) == top).Max(f => NameFit((string)f["name"], game.Name, mine == null ? null : Path.GetFileNameWithoutExtension(mine)));
                tries = tries.Where(f => AssetScore((string)f["name"]) < top || NameFit((string)f["name"], game.Name, mine == null ? null : Path.GetFileNameWithoutExtension(mine)) == fits).ToList();
                var equals = tries.Where(f => AssetScore((string)f["name"]) == top).Select(f => (string)f["name"]).ToList();
                if (equals.Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                {
                    throw new InvalidOperationException("More than one file could be the right one: " + string.Join(", ", equals.Take(4).ToArray()) + ".");
                }
            }

            Exception why = null;
            foreach (var asset in tries.Take(3))
            {
                var work = Path.Combine(temp, Guid.NewGuid().ToString("N").Substring(0, 8)); // short: some apps have long paths
                try
                {
                    var how = SetUpWith(game, root, mine, origin, place, asset, Tag(found), exact, work, cancel, step);
                    if (origin == FromPaf && PafPage(source) == null)
                    {
                        UsePaf(game, place);
                        how += "; checked at PortableApps.com from now on";
                    }

                    return how + (fix == null ? string.Empty : "; version corrected to " + fix);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    why = why ?? ex; // the first reason says most
                }
                finally
                {
                    Util.DeleteDir(work);
                }
            }

            throw why;
        }

        /// <summary>
        /// Which release a program is from: the one whose file has the same fingerprint, else the newest that was out when
        /// the file was put there. Null when neither can be told.
        /// </summary>
        private static string ReleaseOf(string repo, string program, out DateTime? made)
        {
            made = null;
            var all = GitHubJson(repo + "/releases?per_page=100") as JArray;
            if (all == null)
            {
                return null;
            }

            string print;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var stream = File.OpenRead(program))
            {
                print = "sha256:" + BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
            }

            var put = File.GetLastWriteTime(program).AddDays(1);
            // some projects' lists aren't in order (RPCS3), so the date proves nothing there
            var dates = all.Where(r => r["published_at"].Type == JTokenType.Date).Select(r => r["published_at"].Value<DateTime>()).ToList();
            var ordered = dates.Count > 0 && dates[0] >= dates.Max().AddDays(-60);
            var mine = all.FirstOrDefault(r => r["assets"] is JArray && r["assets"].Any(a => string.Equals((string)a["digest"], print, StringComparison.OrdinalIgnoreCase)))
                ?? all.Where(r => ordered && !(bool)r["draft"] && Named(r) && r["published_at"].Type == JTokenType.Date && r["published_at"].Value<DateTime>().ToLocalTime() <= put)
                    .OrderByDescending(r => r["published_at"].Value<DateTime>()).FirstOrDefault();
            if (mine == null)
            {
                return null;
            }

            made = mine["published_at"].Type == JTokenType.Date ? mine["published_at"].Value<DateTime>().ToLocalTime().Date : (DateTime?)null;
            return Tag(mine);
        }

        // ------------------------------------------------------------ one program out of a bigger download

        private class Part
        {
            public string File;    // which release file, as a pattern
            public string Program; // what is taken out of it
        }

        private static readonly Dictionary<string, Part> BigDownloads = new Dictionary<string, Part>(StringComparer.OrdinalIgnoreCase)
        {
            { "github:mamedev/mame", new Part { File = @"^mame\d+b_(?:x64|64bit)\.exe$", Program = "chdman.exe" } }
        };

        private static Part PartOf(string source)
        {
            Part part;
            return source != null && BigDownloads.TryGetValue(source.Trim(), out part) ? part : null;
        }

        /// <summary>Takes one program out of an archive, or out of a program that is a self-extracting one. Nothing is run.</summary>
        private static string TakeOut(string file, string program, string temp, CancellationToken cancel)
        {
            var seven = SevenZip();
            if (seven == null)
            {
                throw new InvalidOperationException("7-Zip has to be installed to take " + program + " out of the download.");
            }

            var folder = Path.Combine(temp, "part");
            var start = new ProcessStartInfo(seven, "e \"" + file + "\" -o\"" + folder + "\" \"" + program + "\" -r -y -bso0 -bsp0") { UseShellExecute = false, CreateNoWindow = true };
            using (var process = Process.Start(start))
            {
                while (!process.WaitForExit(200))
                {
                    if (cancel.IsCancellationRequested)
                    {
                        process.Kill();
                        cancel.ThrowIfCancellationRequested();
                    }
                }

                var found = Path.Combine(folder, program);
                if (process.ExitCode != 0 || !File.Exists(found))
                {
                    throw new PortableFiles.LayoutException("The download has no " + program + " any more.");
                }

                return found;
            }
        }

        // ------------------------------------------------------------ apps that are never installed

        /// <summary>True for an app that is only a line of script that runs the newest version from the web (winutil).</summary>
        private bool RunsOnline(Game game)
        {
            string problem;
            if (!InPortableCategory(game))
            {
                return false;
            }

            var root = PortableRoot(game, out problem);
            return root != null && new[] { root, Path.Combine(root, "Data") }.Where(Directory.Exists)
                .SelectMany(f => Directory.GetFiles(f)).Where(f => Regex.IsMatch(f, @"\.(ps1|bat|cmd)$", RegexOptions.IgnoreCase) && new FileInfo(f).Length < 4096)
                .Any(f => IsOnlineScript(File.ReadAllText(f)));
        }

        internal static bool IsOnlineScript(string text)
        {
            return Regex.IsMatch(text, @"\b(?:irm|iwr|invoke-restmethod|invoke-webrequest)\b[^\r\n]*\|\s*(?:iex|invoke-expression)\b|\b(?:iex|invoke-expression)\b[^\r\n]*\b(?:irm|iwr|invoke-restmethod|invoke-webrequest)\b", RegexOptions.IgnoreCase);
        }

        /// <summary>True for a 64-bit program.</summary>
        private static bool IsWide(string exe)
        {
            using (var reader = new BinaryReader(File.OpenRead(exe)))
            {
                reader.BaseStream.Position = 60;
                reader.BaseStream.Position = reader.ReadInt32() + 4;
                return reader.ReadUInt16() == 0x8664;
            }
        }

        /// <summary>Tries one download as the app's portable copy, and saves the setup when it fits.</summary>
        private string SetUpWith(Game game, string root, string mine, string origin, string place, JToken asset, string version, bool exact, string temp, CancellationToken cancel, Action<long, long> step)
        {
            var name = (string)asset["name"];
            var file = GetFile(origin, place, asset, version, temp, cancel, step);
            string source;
            Load().Sources.TryGetValue(game.Id, out source);
            var part = origin == FromHub ? PartOf(source) : null;
            var setup = new PortableSetup { From = origin, Address = origin == FromAddress ? place : null, Asset = name, Version = game.Version, Pick = part == null ? null : part.Program };
            if (part != null)
            {
                file = TakeOut(file, part.Program, temp, cancel);
            }
            else if (origin == FromHub && KitOf(source) != null)
            {
                file = AsKit(file);
            }

            var folder = UnpackFor(game, file, temp, cancel);
            Dictionary<string, string> map;
            if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                // a single program takes the place and name of the one that is there
                if (mine == null || !PortableFiles.Inside(mine, root) || (PortableFiles.HasWrapper(root) && !PortableFiles.Inside(mine, Path.Combine(root, "Data"))))
                {
                    throw new InvalidOperationException("It isn't clear which program in its folder the download replaces.");
                }

                setup.Folder = Path.GetDirectoryName(mine);
                setup.SaveAs = Path.GetFileName(mine);
                map = PortableFiles.Map(folder, setup);
            }
            else
            {
                string into, strip, theirs, own;
                PortableFiles.Match(root, origin == FromPaf ? PortableAppsFolder(game) : null, PortableFiles.List(folder), out into, out strip);
                setup.Folder = into;
                setup.Strip = strip;
                map = PortableFiles.Map(folder, setup);
                if (PortableFiles.OtherName(into, map, mine == null ? null : Path.GetFileName(mine), out theirs, out own))
                {
                    setup.RenameFrom = theirs;
                    setup.RenameTo = own;
                    map = PortableFiles.Map(folder, setup);
                }
            }

            var suspect = map.Count <= 3 ? map.Values.FirstOrDefault(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) : null;
            if (suspect != null && LooksLikeInstaller(suspect) && (mine == null || !LooksLikeInstaller(mine))) // yours is of that kind too: a portable program that unpacks itself
            {
                throw new InvalidOperationException("The download is an installer, not the app itself.");
            }

            string corrected = null;
            int equal;
            var learned = PortableFiles.Learn(setup.Folder, map, exact, version, out equal);
            NotYours(origin, learned);
            var known = map.Keys.Count(k => File.Exists(PortableFiles.Full(setup.Folder, k)));
            var programs = map.Keys.Where(k => k.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToList();
            var allThere = programs.Count > 0 && programs.All(k => File.Exists(PortableFiles.Full(setup.Folder, k))); // only a readme or license is missing
            if (known == 0 || (known * 2 < map.Count && !allThere))
            {
                throw new InvalidOperationException("Only " + known + " of the download's " + map.Count + " files are in its folder, so it may be another edition.");
            }

            var odd = exact && origin != FromPaf ? learned.FirstOrDefault(l => l.Rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && map.ContainsKey(l.Rel)) : null;
            if (odd != null)
            {
                // the entry's version is wrong, and the program doesn't say its own: its release can still be found
                DateTime? made = null;
                corrected = origin == FromHub && mine != null ? ReleaseOf(place, mine, out made) : null;
                corrected = corrected == null ? null : Fit(Bare(game.Version), corrected);
                if (corrected == null || SameNumbers(corrected, game.Version))
                {
                    throw new InvalidOperationException(odd.Rel + " isn't the one from " + version + ", so it may be another version or edition.");
                }

                OnUi(() => SetVersion(game, corrected, made));
                setup.Version = corrected;
                learned = PortableFiles.Learn(setup.Folder, map, false, version, out equal);
            }

            var keep = learned.Where(l => l.Ticked).Select(l => l.Rel).ToList();
            // what is missing from the very same version was deleted by the user, so it stays out
            setup.LeaveOut = PortableFiles.Deleted(setup, map.Keys, exact && corrected == null, MainFile(game, setup.Folder));
            PortableFiles.Remember(setup, map, keep);
            SavePortable(game.Id, setup);
            Util.Log("Portable setup saved (" + origin + ", Set Up All): " + game.Name + ", " + name + " into " + setup.Folder + ", keeps " + string.Join(", ", keep.ToArray()));
            return name + (setup.RenameTo == null ? string.Empty : ", saved as " + setup.RenameTo) + (keep.Count == 0 ? string.Empty : ", keeps " + string.Join(", ", keep.Take(6).ToArray()) + (keep.Count > 6 ? " and " + (keep.Count - 6) + " more" : string.Empty)) +
                (corrected == null ? string.Empty : "; version corrected to " + corrected);
        }

        // ------------------------------------------------------------ Find Sources

        /// <summary>For apps checked by hand: tries their links and Winget, and lists what really gives a version.</summary>
        public void FindSources()
        {
            var state = Load();
            var apps = Apps(state).Where(a => !a.Ignored && !Checkable(a)).OrderBy(a => a.Name).ToList();
            if (apps.Count == 0)
            {
                Dlg.Say(api, "Every App Has a Source", "There are no apps left that you check by hand.");
                return;
            }

            var hits = new List<Tuple<App, string, Release>>();
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = apps.Count;
                foreach (var app in apps)
                {
                    if (progress.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    progress.Text = "Looking for a source of " + app.Name + "...";
                    List<string> no;
                    state.NotSources.TryGetValue(app.Id, out no);
                    foreach (var source in Candidates(app))
                    {
                        if (no != null && no.Contains(source, StringComparer.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        try
                        {
                            var release = source.StartsWith("github:") ? FromGitHub(source.Substring(7)) : PafPage(source) != null ? FromPortableApps(source) : IsWingetSource(source) ? FromWinget(source.Substring(7), app.Version) : FromPage(source, app.Name);
                            if (Believable(app.Version, release))
                            {
                                hits.Add(Tuple.Create(app, source, release));
                                break;
                            }
                        }
                        catch (Exception)
                        {
                            // this one doesn't work; try the next
                        }
                    }

                    progress.CurrentProgressValue++;
                }
            }, new GlobalProgressOptions("Looking for sources...", true) { IsIndeterminate = false });

            var turnedDown = state.NotSources.Where(n => apps.Any(a => a.Id == n.Key)).Sum(n => n.Value.Count);
            if (hits.Count == 0)
            {
                var text = "None of the " + apps.Count + " apps you check by hand has " + (turnedDown > 0 ? "another" : "a") + " link or Winget package the Toolkit can read a version from.";
                if (turnedDown == 0)
                {
                    Dlg.Say(api, "No Sources Found", text);
                }
                else if (Dlg.Ask(api, "No New Sources Found", text + "\nYou turned down " + turnedDown + " before.", "Offer Those Again", "Close") == 0)
                {
                    OfferAgain();
                }

                return;
            }

            var again = false;
            var ticks = new List<CheckBox>();
            var list = new Dlg.Table(new double[] { 34, 190, 0, 120, 120 }, string.Empty, "App", "Source", "Yours", "Newest");
            foreach (var hit in hits)
            {
                var tick = new CheckBox { IsChecked = true };
                ticks.Add(tick);
                list.Add(tick, Dlg.OneLine(hit.Item1.Name), Dlg.OneLine(hit.Item2), Dlg.OneLine(string.IsNullOrEmpty(hit.Item1.Version) ? "None" : hit.Item1.Version, true),
                    Dlg.OneLine(hit.Item3.Version ?? "A newer build"));
            }

            if (!Window("Sources Found", hits.Count + " of " + apps.Count + " apps. Ticked ones are used from now on. Unticked ones aren't offered again.", list.Element, 940, "Save",
                turnedDown > 0 ? "Offer " + turnedDown + " Turned Down Again" : null, () => again = true, ticks))
            {
                if (again)
                {
                    OfferAgain();
                }

                return;
            }

            state = Load();
            for (var i = 0; i < hits.Count; i++)
            {
                if (ticks[i].IsChecked == true)
                {
                    state.Sources[hits[i].Item1.Id] = hits[i].Item2;
                    continue;
                }

                List<string> no;
                if (!state.NotSources.TryGetValue(hits[i].Item1.Id, out no))
                {
                    state.NotSources[hits[i].Item1.Id] = no = new List<string>();
                }

                no.Add(hits[i].Item2);
            }

            Save(state);
            var used = ticks.Count(t => t.IsChecked == true);
            Toast.Show(api, used + " source(s) saved" + (used < hits.Count ? ", " + (hits.Count - used) + " won't be offered again" : string.Empty) + ".");
        }

        private void OfferAgain()
        {
            var state = Load();
            state.NotSources.Clear();
            Save(state);
            FindSources();
        }

        private IEnumerable<string> Candidates(App app)
        {
            foreach (var url in app.Urls)
            {
                var repo = Regex.Match(url, @"^https?://(?:www\.)?github\.com/([\w.\-]+)/([\w.\-]+)", RegexOptions.IgnoreCase);
                if (repo.Success)
                {
                    yield return "github:" + repo.Groups[1].Value + "/" + repo.Groups[2].Value;
                }
            }

            var game = api.Database.Games.Get(app.Id);
            var paf = game != null && IsPortable(game) && PortableAppsFolder(game) != null;
            // Winget has the free edition; it must never go over a Pro one
            var edition = Regex.IsMatch(app.Version ?? string.Empty, @"\b(?:pro|professional|enterprise|premium|ultimate|technician|plus|mod|custom|portable)\b", RegexOptions.IgnoreCase);
            if (!paf && !edition && app.Category != "Drivers" && app.Category != "Operating Systems" && app.Category != "Android")
            {
                var name = Regex.Replace(app.Name, @"\[[^\]]*\]|\([^)]*\)", " ").Trim();
                var id = ExactPackage(name);
                if (id != null)
                {
                    yield return "winget:" + id;
                }
            }

            // a page of search results says nothing about the newest version
            foreach (var url in app.Urls.Where(u => Util.IsUrl(u) && !Regex.IsMatch(u, @"github\.com|[?&/](?:q|s|search|keywords|nm)=|/search|steampowered\.com|youtube\.com|reddit\.com|wikipedia\.org", RegexOptions.IgnoreCase)))
            {
                yield return !IsPortableAppsPage(url) ? "page:" + url : PafFiles.Page(url) != null ? "paf:" + PafFiles.Page(url) : "page:" + url + " > Version";
            }
        }

        private static string ExactPackage(string name)
        {
            try
            {
                return SearchRows(Winget("search --name \"" + name.Replace("\"", string.Empty) + "\" --source winget")).FirstOrDefault(r => Plain(r.Key) == Plain(name)).Value;
            }
            catch (Exception ex)
            {
                Util.Log("Find Sources: Winget search for " + name + " failed: " + ex.Message);
                return null;
            }
        }

        /// <summary>A version that could follow the entry's: written alike and not older.</summary>
        internal static bool Plausible(string mine, string theirs)
        {
            var a = Numbers(mine);
            var b = Numbers(theirs);
            if (b.Count == 0)
            {
                return false;
            }

            return a.Count == 0 || (Math.Abs(a.Count - b.Count) <= 1 && CompareNumbers(Bare(theirs), Bare(mine)) >= 0 && Math.Abs(a[0].Length - b[0].Length) <= 1);
        }

        private static bool Believable(string mine, Release release)
        {
            return release.Version == null ? release.Built.HasValue : Plausible(mine, release.Version);
        }
    }
}
