using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Looks for newer versions of software entries, in Winget or a GitHub repository's latest release.
    /// Each entry's source is "winget:Id" (several: "winget:Id; Id2"), "github:owner/repo", "choco:package", "page:address", "file:address", "steam:appid" or "manual".
    /// Nothing in the library changes without the review window.
    /// </summary>
    internal partial class AppUpdates
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        private class State
        {
            public DateTime? LastCheck;
            public Dictionary<Guid, string> Sources = new Dictionary<Guid, string>();
            public List<Found> Pending = new List<Found>();
            public List<Found> Finish = new List<Found>(); // Winget apps whose installer is backed up, waiting for UniGetUI
            public Dictionary<Guid, DateTime> Checked = new Dictionary<Guid, DateTime>(); // manual apps
            public List<Guid> Ignored = new List<Guid>(); // the user doesn't want updates for these
            public Dictionary<Guid, string> Steps = new Dictionary<Guid, string>(); // how the user updates an app
            public Dictionary<Guid, List<string>> NotSources = new Dictionary<Guid, List<string>>(); // Find Sources: turned down by the user
            public bool ByUniGetUI; // the user installs Winget updates in UniGetUI; otherwise Winget does it right away
            public string NoticeMonth;
            public List<Guid> Queue = new List<Guid>(); // applied updates whose installer isn't downloaded yet
            public Dictionary<Guid, DateTime> Have = new Dictionary<Guid, DateTime>(); // release date already downloaded
        }

        private class Found
        {
            public Guid Id;
            public string Name;
            public string OldVersion;
            public string NewVersion;
            public DateTime Date;
            public bool DateGuessed;
            public bool Sure;
            public string Download; // the installer a page: source found
            public bool Rolling; // a newer build without a number; the version is read from the program once updated
            public string Page;
        }

        private class App
        {
            public Guid Id;
            public string Name;
            public string Version;
            public DateTime? Date;
            public string Category;
            public bool Ignored;
            public List<string> Urls;
            public string Source;
            public string Page;
        }

        private class Release
        {
            public string Version;
            public DateTime? Date;
            public string Page;
            public string Download; // the file a page: source links to
            public DateTime? Built; // the project keeps replacing one release without a number: the day of that build
        }

        private readonly IPlayniteAPI api;
        private readonly AppAges ages;
        private readonly string stateFile;
        private int busy;

        public AppUpdates(IPlayniteAPI api, string dataPath, AppAges ages)
        {
            this.api = api;
            this.ages = ages;
            stateFile = Path.Combine(dataPath, "app-updates.json");
            LoadPortable(); // fills handled
        }

        // ------------------------------------------------------------ sources

        /// <summary>The list where each app is told where to look.</summary>
        public void EditSources()
        {
            var state = Load();
            var apps = Apps(state);
            if (apps.Count == 0)
            {
                Toast.Show(api, "There are no games in a category containing \"Apps (\".");
                return;
            }

            var boxes = new Dictionary<Guid, TextBox>();
            var list = new StackPanel();
            foreach (var app in apps.OrderBy(a => a.Source == null ? 0 : 1).ThenBy(a => a.Name))
            {
                var box = new TextBox { Text = app.Source ?? string.Empty, Width = 360 };
                boxes[app.Id] = box;
                list.Children.Add(Row(app.Name + "  (" + app.Category + ")", box));
            }

            var suggest = false;
            var save = Window("Update Source List - " + apps.Count + " apps",
                "Where to look for each app: winget:Publisher.Name, github:owner/repo, choco:package, page:https://address (its web page), file:https://address (a download that never changes its address), steam:appid, self (an app that updates itself: its version is read from the installed program), or manual. " +
                "Blank ones can be filled in for you; check them before saving.",
                list, "Save", "Fill in Blanks", () => suggest = true);

            if (!save && !suggest)
            {
                return;
            }

            foreach (var app in apps)
            {
                var text = boxes[app.Id].Text.Trim();
                if (text.Length == 0)
                {
                    state.Sources.Remove(app.Id);
                }
                else
                {
                    state.Sources[app.Id] = text;
                }
            }

            Save(state);
            if (suggest)
            {
                Suggest(state);
                EditSources();
            }
        }

        private void Suggest(State state)
        {
            var blank = Apps(state).Where(a => a.Source == null).ToList();
            string error = null;
            var found = new Dictionary<Guid, string>();
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = blank.Count;
                foreach (var app in blank)
                {
                    if (progress.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    progress.Text = "Looking for " + app.Name + "...";
                    try
                    {
                        var source = SuggestOne(app);
                        if (source != null)
                        {
                            found[app.Id] = source;
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "Playnite Toolkit: no source suggestion for " + app.Name);
                        error = ex.Message;
                    }

                    progress.CurrentProgressValue++;
                }
            }, new GlobalProgressOptions("Looking for app sources...", true) { IsIndeterminate = false });

            foreach (var pair in found)
            {
                state.Sources[pair.Key] = pair.Value;
            }

            Save(state);
            api.Dialogs.ShowMessage("Filled in " + found.Count + " of " + blank.Count + ". Please check them; the rest are blank." +
                (error == null ? string.Empty : "\n\nLast problem: " + error), ToolkitPlugin.Title);
        }

        private static string SuggestOne(App app)
        {
            if (app.Category == "Drivers" || app.Category == "Operating Systems")
            {
                return "manual";
            }

            var repo = app.Urls
                .Select(u => Regex.Match(u, @"^https?://github\.com/([^/?#]+)/([^/?#]+)", RegexOptions.IgnoreCase))
                .FirstOrDefault(m => m.Success);
            var store = app.Urls
                .Select(u => Regex.Match(u, @"^https?://store\.steampowered\.com/app/(\d+)", RegexOptions.IgnoreCase))
                .FirstOrDefault(m => m.Success);
            if (app.Category != "Winget" && app.Category != "Android" && store != null)
            {
                return "steam:" + store.Groups[1].Value;
            }

            if (app.Category == "Android")
            {
                // Winget only lists Windows programs
                return repo == null ? "manual" : "github:" + repo.Groups[1].Value + "/" + repo.Groups[2].Value;
            }

            if (app.Category != "Winget" && repo != null)
            {
                return "github:" + repo.Groups[1].Value + "/" + repo.Groups[2].Value;
            }

            var output = Winget("search --name \"" + app.Name.Replace("\"", string.Empty) + "\" --source winget");
            var rows = SearchRows(output);
            var exact = rows.FirstOrDefault(r => Plain(r.Key) == Plain(app.Name));
            if (exact.Value != null)
            {
                return "winget:" + exact.Value;
            }

            // for apps you already get through Winget, offer the closest one to check
            return app.Category == "Winget" && rows.Count > 0 ? "winget:" + rows[0].Value : null;
        }

        private static List<KeyValuePair<string, string>> SearchRows(string output)
        {
            var rows = new List<KeyValuePair<string, string>>();
            int id = -1, version = -1;
            foreach (var raw in output.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                line = line.Substring(line.LastIndexOf('\r') + 1); // drop the progress spinner
                if (id < 0)
                {
                    if (line.StartsWith("Name", StringComparison.Ordinal))
                    {
                        id = line.IndexOf("Id", StringComparison.Ordinal);
                        version = line.IndexOf("Version", StringComparison.Ordinal);
                    }

                    continue;
                }

                if (version <= id || line.Length <= id || line.StartsWith("-", StringComparison.Ordinal))
                {
                    continue;
                }

                var name = line.Substring(0, id).Trim();
                var value = line.Substring(id).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (value != null && value.IndexOf('…') < 0)
                {
                    rows.Add(new KeyValuePair<string, string>(name, value));
                }
            }

            return rows;
        }

        // ------------------------------------------------------------ checking

        /// <summary>The button: check everything that has a source, then review.</summary>
        public void CheckNow()
        {
            var state = Load();
            var apps = Apps(state).Where(Checkable).ToList();
            if (apps.Count == 0)
            {
                api.Dialogs.ShowMessage("No app has a source yet. Use \"Update Source List...\" first.", ToolkitPlugin.Title);
                return;
            }

            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                api.Dialogs.ShowMessage("A check is already running. Try again in a while.", ToolkitPlugin.Title);
                return;
            }

            var found = new List<Found>();
            var problems = new List<string>();
            var finished = false;
            try
            {
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.ProgressMaxValue = apps.Count;
                    finished = Check(apps, found, problems, progress.CancelToken, name =>
                    {
                        progress.Text = "Checking " + name + "...";
                        progress.CurrentProgressValue++;
                    });
                }, new GlobalProgressOptions("Checking for app updates...", true) { IsIndeterminate = false });
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }

            state = Load();
            found = Fresh(state, found);
            if (finished)
            {
                state.LastCheck = DateTime.Now;
                state.Pending = found;
            }
            else
            {
                state.Pending = found.Concat(state.Pending.Where(p => found.All(f => f.Id != p.Id))).ToList();
            }

            Save(state);
            LookForUpdated(true);
            Review(problems);
        }

        /// <summary>Right-click: check only the selected apps, then review.</summary>
        public void CheckSelected(List<Game> games)
        {
            var state = Load();
            var ids = new HashSet<Guid>(games.Select(g => g.Id));
            var apps = Apps(state).Where(a => ids.Contains(a.Id) && Checkable(a)).ToList();
            if (apps.Count == 0)
            {
                api.Dialogs.ShowMessage("None of these can be checked automatically, or their updates are ignored. Set a source in \"Update Source List...\"; " +
                    "ones marked manual are listed in \"Manual Checks Due...\".", ToolkitPlugin.Title);
                return;
            }

            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                api.Dialogs.ShowMessage("A check is already running. Try again in a while.", ToolkitPlugin.Title);
                return;
            }

            var found = new List<Found>();
            var problems = new List<string>();
            try
            {
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.ProgressMaxValue = apps.Count;
                    Check(apps, found, problems, progress.CancelToken, name =>
                    {
                        progress.Text = "Checking " + name + "...";
                        progress.CurrentProgressValue++;
                    });
                }, new GlobalProgressOptions("Checking for app updates...", true) { IsIndeterminate = false });
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }

            state = Load();
            found = Fresh(state, found);
            state.Pending = found.Concat(state.Pending.Where(p => found.All(f => f.Id != p.Id))).ToList();
            Save(state);
            if (found.Count == 0 && problems.Count == 0)
            {
                Toast.Show(api, "No newer version found for the selected app(s).");
                return;
            }

            LookForUpdated(found.Any(f => apps.Any(a => a.Id == f.Id && IsWingetSource(a.Source))));
            Review(problems);
        }

        /// <summary>True for entries in an "Apps (...)" category.</summary>
        public static bool IsApp(Game game)
        {
            return game.Categories != null && game.Categories.Any(c => Regex.IsMatch(c.Name ?? string.Empty, @"Apps \((.+)\)"));
        }

        /// <summary>The numbers shown on the Toolkit's Home page.</summary>
        public void Summary(out int found, out int manual, out int installers, out DateTime? lastCheck)
        {
            var state = Load();
            found = state.Pending.Count;
            manual = state.Sources.Count == 0 ? 0 : Due(state).Count;
            installers = state.Queue.Union(OutOfDate(state)).Count(id => api.Database.Games.Get(id) != null);
            lastCheck = state.LastCheck;
        }

        /// <summary>When the last check finished, if there was one.</summary>
        public DateTime? LastCheckTime()
        {
            return Load().LastCheck;
        }

        /// <summary>Once per day, quietly; a notification appears only when more updates are waiting than before.</summary>
        public void RunIfDue()
        {
            var state = Load();
            if (state.Sources.Count == 0 ||
                (state.LastCheck.HasValue && state.LastCheck.Value.Date == DateTime.Today))
            {
                return;
            }

            var apps = Apps(state).Where(Checkable).ToList();
            if (apps.Count == 0 || Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    var found = new List<Found>();
                    var problems = new List<string>();
                    Check(apps, found, problems, CancellationToken.None, null);
                    var latest = Load();
                    var waitingBefore = latest.Pending.Count;
                    latest.LastCheck = DateTime.Now;
                    latest.Pending = Fresh(latest, found);
                    Save(latest);
                    AutoTasks.Ran(AutoTasks.AppUpdates);
                    var noticed = NoticeUpdated(true);
                    if (noticed.Count > 0)
                    {
                        api.Notifications.Add(new NotificationMessage("toolkit-app-noticed", "Playnite Toolkit: already updated, so the version was written: " +
                            string.Join(", ", noticed.ToArray()) + ".", NotificationType.Info));
                    }

                    AutoUpdatePortable();
                    var waiting = Load().Pending.Count;
                    if (waiting > waitingBefore)
                    {
                        api.Notifications.Add(new NotificationMessage("toolkit-app-updates",
                            "Playnite Toolkit: " + waiting + " app update(s) waiting. Click to review.",
                            NotificationType.Info, () => Review(problems)));
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: daily app update check failed");
                }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                }

                try
                {
                    BackUpWaiting(); // can take long, so it doesn't hold up a check by hand
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: daily installer backup failed");
                }
            });
        }

        private static bool Checkable(App app)
        {
            return !app.Ignored && app.Source != null && !app.Source.Equals("manual", StringComparison.OrdinalIgnoreCase);
        }

        private bool Check(List<App> apps, List<Found> found, List<string> problems, CancellationToken cancel, Action<string> step)
        {
            var githubStopped = false;
            foreach (var app in apps)
            {
                if (cancel.IsCancellationRequested)
                {
                    return false;
                }

                if (step != null)
                {
                    step(app.Name);
                }

                try
                {
                    if (UpdatesItself(app.Source))
                    {
                        FollowInstalled(app);
                        continue;
                    }

                    Release release;
                    var colon = app.Source.IndexOf(':');
                    var kind = colon < 0 ? string.Empty : app.Source.Substring(0, colon).Trim().ToLowerInvariant();
                    var value = app.Source.Substring(colon + 1).Trim();
                    if (kind == "winget")
                    {
                        release = FromWinget(value, app.Version);
                    }
                    else if (kind == "github")
                    {
                        if (githubStopped)
                        {
                            problems.Add(app.Name + ": skipped, GitHub's hourly limit was reached");
                            continue;
                        }

                        release = FromGitHub(value);
                    }
                    else if (kind == "choco")
                    {
                        release = FromChoco(value);
                    }
                    else if (kind == "page")
                    {
                        release = FromPage(app.Source, app.Name);
                        var mine = Regex.Replace(app.Version ?? string.Empty, @"\s*\[[^\]]*\]", string.Empty).Trim();
                        if (mine.Length > 0 && !IsCommit(mine) && CompareNumbers(release.Version, mine) < 0)
                        {
                            problems.Add(app.Name + ": its page says " + release.Version + ", older than your " + mine + ". The page may be behind, or the wrong number was read");
                            continue;
                        }
                    }
                    else if (kind == "file")
                    {
                        release = FromFile(app.Source, cancel);
                    }
                    else if (kind == "steam")
                    {
                        release = FromSteam(value);
                    }
                    else
                    {
                        problems.Add(app.Name + ": the source must start with winget:, github:, choco:, page:, file: or steam:, or be self or manual");
                        continue;
                    }

                    var update = Compare(app, release);
                    if (update != null)
                    {
                        found.Add(update);
                    }
                }
                catch (WebException ex)
                {
                    var response = ex.Response as HttpWebResponse;
                    var code = response == null ? 0 : (int)response.StatusCode;
                    var hub = GitHubRepo(app.Source) != null;
                    githubStopped |= hub && (code == 403 || code == 429);
                    problems.Add(app.Name + ": " + (!hub ? ex.Message : code == 404 ? "no release found on GitHub"
                        : code == 403 || code == 429 ? "GitHub's hourly limit was reached; check again in an hour"
                        : ex.Message));
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: couldn't check " + app.Name);
                    problems.Add(app.Name + ": " + ex.Message);
                }
            }

            return true;
        }

        private static Release FromWinget(string ids, string current)
        {
            var versions = new List<string>();
            var result = new Release();
            foreach (var id in ids.Split(';').Select(i => i.Split('>')[0].Trim()).Where(i => i.Length > 0))
            {
                var output = Winget("show --id \"" + id.Replace("\"", string.Empty) + "\" --exact --source winget");
                var version = Regex.Match(output, @"(?m)^Version:\s*(.+?)\s*$");
                if (!version.Success)
                {
                    throw new InvalidOperationException("Winget has no package " + id);
                }

                versions.Add(version.Groups[1].Value);
                var date = Regex.Match(output, @"(?m)^\s*Release Date:\s*(\d{4}-\d{2}-\d{2})");
                DateTime parsed;
                if (date.Success && (current == null || !current.Contains(version.Groups[1].Value)) && DateTime.TryParseExact(date.Groups[1].Value, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                {
                    if (!result.Date.HasValue || parsed > result.Date.Value)
                    {
                        result.Date = parsed;
                    }
                }
            }

            var separator = current != null && current.Contains("|") ? "  |  " : " • ";
            result.Version = string.Join(separator, versions.ToArray());
            return result;
        }

        private static Release FromGitHub(string repo)
        {
            JToken rolling;
            var json = LatestHub(repo.Trim('/'), out rolling);
            var built = rolling == null ? null : NewestFile(rolling);
            var tag = (string)json["tag_name"] ?? string.Empty;
            var digit = Regex.Match(tag, @"\d.*$");
            if (!digit.Success)
            {
                // rolling releases such as Vita3K's "continuous" name the build in the notes;
                // the date is that of the newest file, since the release itself may be old
                var build = Regex.Match((string)json["body"] ?? string.Empty, @"Build:\s*(\d+)");
                if (build.Success)
                {
                    return new Release { Version = build.Groups[1].Value, Date = Day0(NewestFile(json)), Page = (string)json["html_url"] };
                }

                if (built.HasValue)
                {
                    return new Release { Date = Day0(built), Built = built, Page = (string)json["html_url"] };
                }

                throw new InvalidOperationException("the latest release is called \"" + tag + "\", which has no version number");
            }

            return new Release
            {
                Version = digit.Value,
                Date = json["published_at"] == null ? (DateTime?)null : json["published_at"].Value<DateTime>().ToLocalTime().Date,
                Page = (string)(rolling ?? json)["html_url"],
                Built = built,
                Download = built.HasValue ? null : WindowsInstaller(json)
            };
        }

        /// <summary>The address of a release's one 64-bit .msi, for apps that are really installed (ImageGlass). Null when there is none or a choice.</summary>
        private static string WindowsInstaller(JToken release)
        {
            var files = release["assets"] as JArray;
            var fit = files == null ? new List<JToken>() : files.Where(f => IsWindowsInstaller((string)f["name"] ?? string.Empty)).ToList();
            return fit.Count == 1 ? (string)fit[0]["browser_download_url"] : null;
        }

        internal static bool IsWindowsInstaller(string name)
        {
            return Regex.IsMatch(name, @"\.msi$", RegexOptions.IgnoreCase) && !Regex.IsMatch(name, @"arm|x86(?!_64)|win32|32.?bit|ia32", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// The project's latest release. When that one has no version (DuckStation's is always "latest"),
        /// the newest finished release that does.
        /// </summary>
        private static JToken LatestHub(string repo)
        {
            JToken rolling;
            return LatestHub(repo, out rolling);
        }

        private static DateTime? Day0(DateTime? moment)
        {
            return moment.HasValue ? moment.Value.Date : (DateTime?)null;
        }

        /// <summary>When the newest file of a release was put there.</summary>
        private static DateTime? NewestFile(JToken release)
        {
            var files = release["assets"] as JArray;
            return files == null || files.Count == 0 ? (DateTime?)null : files.Max(f => f["updated_at"].Value<DateTime>()).ToLocalTime();
        }

        /// <summary>Rolling: the latest release when it has no version of its own, else null.</summary>
        private static JToken LatestHub(string repo, out JToken rolling)
        {
            rolling = null;
            var latest = GitHubJson(repo + "/releases/latest");
            if (Named(latest) || Regex.IsMatch((string)latest["body"] ?? string.Empty, @"Build:\s*\d+"))
            {
                return latest;
            }

            rolling = latest;
            var all = GitHubJson(repo + "/releases?per_page=30") as JArray;
            return (all == null ? null : NewestNamed(all)) ?? latest;
        }

        private static JToken NewestNamed(IEnumerable<JToken> releases)
        {
            return releases.FirstOrDefault(r => !(bool)r["draft"] && !(bool)r["prerelease"] && Named(r));
        }

        private static bool Named(JToken release)
        {
            return Regex.IsMatch((string)release["tag_name"] ?? string.Empty, @"\d");
        }

        /// <summary>
        /// The newest Steam announcement with a version number in its title. If Steam's files changed well after it
        /// (or no announcement names one), the build number and its date instead.
        /// </summary>
        private static Release FromSteam(string value)
        {
            int appId;
            if (!int.TryParse(value.Trim(), out appId))
            {
                throw new InvalidOperationException("a Steam source looks like steam:388080");
            }

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var page = "https://store.steampowered.com/news/app/" + appId;
            Release named = null;
            string build = null;
            DateTime? updated = null;
            using (var web = new WebClient { Encoding = Encoding.UTF8 })
            {
                web.Headers[HttpRequestHeader.UserAgent] = "PlayniteToolkit";
                var news = JObject.Parse(web.DownloadString("https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid=" +
                    appId + "&count=40&maxlength=1&feeds=steam_community_announcements"));
                var items = news["appnews"] == null ? null : news["appnews"]["newsitems"] as JArray;
                foreach (var item in (items ?? new JArray()).OrderByDescending(i => (long)i["date"]))
                {
                    var version = Regex.Match((string)item["title"] ?? string.Empty, @"(?<![\d.])\d+(\.\d+)+");
                    if (version.Success)
                    {
                        named = new Release { Version = version.Value, Date = SteamDate((long)item["date"]), Page = page };
                        break;
                    }
                }

                // Steam itself doesn't publish build dates; this free service reads them from SteamCMD
                try
                {
                    web.Headers[HttpRequestHeader.UserAgent] = "PlayniteToolkit";
                    var info = JObject.Parse(web.DownloadString("https://api.steamcmd.net/v1/info/" + appId));
                    var branch = info.SelectToken("data." + appId + ".depots.branches.public");
                    if (branch != null && branch["timeupdated"] != null)
                    {
                        build = (string)branch["buildid"];
                        updated = SteamDate(long.Parse((string)branch["timeupdated"], CultureInfo.InvariantCulture));
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: no Steam build date for " + appId);
                }
            }

            if (named != null && (!updated.HasValue || updated.Value <= named.Date.Value.AddDays(45)))
            {
                return named;
            }

            if (build != null)
            {
                return new Release { Version = build, Date = updated, Page = page };
            }

            throw new InvalidOperationException("Steam has no version or build date for app " + appId);
        }

        private static DateTime SteamDate(long seconds)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime().Date;
        }

        /// <summary>Null when the entry is already current.</summary>
        private Found Compare(App app, Release release)
        {
            if (release.Built.HasValue)
            {
                var game = api.Database.Games.Get(app.Id);
                PortableSetup setup;
                LoadPortable().TryGetValue(app.Id, out setup);
                if (!IsPortable(game))
                {
                    return CompareBuild(app, release);
                }

                if (setup == null || Origin(setup) == FromHub)
                {
                    return CompareBuild(app, release, game, setup);
                }
            }

            if (string.IsNullOrEmpty(release.Version))
            {
                throw new InvalidOperationException("the latest release has no version number");
            }

            var old = app.Version ?? string.Empty;
            var bare = Regex.Replace(old, @"\s*\[[^\]]*\]", string.Empty).Trim();
            if (IsCommit(bare))
            {
                bare = string.Empty; // its digits say nothing about being newer or older, so offer the release
            }

            var version = Fit(bare, release.Version);
            if (Regex.Replace(bare, @"\D", string.Empty) == Regex.Replace(version, @"\D", string.Empty))
            {
                return null;
            }

            var order = CompareNumbers(version, bare);
            var later = release.Date.HasValue && app.Date.HasValue && release.Date.Value > app.Date.Value;
            if (order == 0 || (order < 0 && !later))
            {
                return null;
            }

            var suffix = Regex.Match(old, @"\s*\[[^\]]*\]\s*$");
            if (suffix.Success && !version.Contains("["))
            {
                version += " " + suffix.Value.Trim();
            }

            return new Found
            {
                Id = app.Id,
                Name = app.Name,
                OldVersion = old,
                NewVersion = version,
                Date = release.Date ?? DateTime.Today,
                DateGuessed = !release.Date.HasValue,
                Sure = order > 0 && bare.Length > 0 && (!release.Date.HasValue || !app.Date.HasValue || release.Date >= app.Date),
                Page = release.Page,
                Download = release.Download
            };
        }

        /// <summary>True for a Git commit id (ada626051) used as a version.</summary>
        private static bool IsCommit(string version)
        {
            return Regex.IsMatch(version, @"^(?=.*[a-f])(?=.*\d)[0-9a-f]{7,40}$");
        }

        /// <summary>Writes a found version the way the entry already writes it.</summary>
        private static string Fit(string old, string found)
        {
            // MAME tags 0.289 as "mame0289"
            if (Regex.IsMatch(old, @"^0\.\d+$") && Regex.IsMatch(found, @"^0\d+$"))
            {
                return "0." + found.Substring(1);
            }

            // a bare build number replaces the last part: 0.2.1.3935 and 4601 make 0.2.1.4601
            var dotted = Regex.Match(old, @"^(\d+\.\d+\.\d+\.)\d+$");
            if (dotted.Success && Regex.IsMatch(found, @"^\d{3,}$"))
            {
                return dotted.Groups[1].Value + found;
            }

            // several versions in one field: swap the numbers, keep separators, labels and year ranges
            var parts = found.Split('|', '\u2022').Select(p => p.Trim()).ToArray();
            var segments = Regex.Split(old, @"(\s*[|\u2022][\s\u200E]*)"); // separators land on odd positions
            if (parts.Length == 1 && segments.Length > 1)
            {
                // one version found, several in the field ("Installer 3519 - Archive 21.12"): only the first changes
                var first = new Regex(@"\d[\w.\-+]*");
                segments[0] = first.Replace(segments[0], x => parts[0], 1);
                return string.Concat(segments);
            }

            if (parts.Length < 2 || segments.Length != parts.Length * 2 - 1)
            {
                return found;
            }

            for (var i = 0; i < parts.Length; i++)
            {
                var m = Regex.Match(segments[i * 2], @"^(\s*(?:\d{4}-\d{4}\.)?)(\d[\w.\-+]*)(.*)$");
                segments[i * 2] = m.Success ? m.Groups[1].Value + parts[i] + m.Groups[3].Value : parts[i];
            }

            return string.Concat(segments);
        }

        private static int CompareNumbers(string a, string b)
        {
            var x = Regex.Matches(a, @"\d+").Cast<Match>().Select(m => m.Value.TrimStart('0')).ToList();
            var y = Regex.Matches(b, @"\d+").Cast<Match>().Select(m => m.Value.TrimStart('0')).ToList();
            for (var i = 0; i < Math.Max(x.Count, y.Count); i++)
            {
                var p = i < x.Count ? x[i] : string.Empty;
                var q = i < y.Count ? y[i] : string.Empty;
                var order = p.Length != q.Length ? p.Length.CompareTo(q.Length) : string.CompareOrdinal(p, q);
                if (order != 0)
                {
                    return Math.Sign(order);
                }
            }

            return 0;
        }

        private static string Winget(string arguments)
        {
            var start = new ProcessStartInfo("winget", arguments + " --accept-source-agreements --disable-interactivity")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(60000))
                {
                    process.Kill();
                    throw new TimeoutException("Winget took too long");
                }

                return output.Result;
            }
        }

        // ------------------------------------------------------------ review

        // ------------------------------------------------------------ manual checks

        /// <summary>
        /// Manual apps (and ones with no source yet) not checked this month; those two years
        /// without a release only once each calendar year.
        /// </summary>
        private List<App> Due(State state)
        {
            var now = DateTime.Today;
            return Apps(state).Where(app =>
            {
                if (app.Ignored || Checkable(app))
                {
                    return false;
                }

                DateTime last;
                if (!state.Checked.TryGetValue(app.Id, out last))
                {
                    return true;
                }

                var discontinued = app.Date.HasValue && app.Date.Value <= now.AddMonths(-24);
                return discontinued ? last.Year < now.Year : last.Year < now.Year || last.Month < now.Month;
            }).OrderBy(a => a.Category).ThenBy(a => a.Name).ToList();
        }

        public void ShowManual()
        {
            var state = Load();
            var due = Due(state);
            if (due.Count == 0)
            {
                Toast.Show(api, "No manual checks are due.");
                return;
            }

            var rows = new List<Tuple<App, CheckBox, TextBox, TextBox>>();
            var list = new StackPanel();
            foreach (var app in due)
            {
                var tick = new CheckBox { Content = app.Name + "  (" + app.Category + (app.Source == null ? ", no source yet" : string.Empty) + ")" };
                tick.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                var version = new TextBox { Text = app.Version ?? string.Empty, Width = 220 };
                var date = new TextBox { Text = Day(app.Date), Width = 90, Margin = new Thickness(6, 0, 0, 0) };

                var right = new StackPanel { Orientation = Orientation.Horizontal };
                right.Children.Add(version);
                right.Children.Add(date);
                AddCalendar(right, date);
                var page = LinksButton(api.Database.Games.Get(app.Id), null);
                page.Padding = new Thickness(10, 2, 10, 2);
                page.Margin = new Thickness(6, 0, 0, 0);
                right.Children.Add(page);

                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);
                row.Children.Add(tick);
                list.Children.Add(row);
                rows.Add(Tuple.Create(app, tick, version, date));
            }

            if (!Window("Manual Checks Due - " + due.Count,
                "Open each page. If there is a newer version, type it over the old one, then pick its date with the calendar button (or type it, like 2026-12-31). " +
                "If not, just tick the box. Then click Save; the rest stay on this list.",
                list, "Save", null, null, false, rows.Select(r => r.Item2).ToList(),
                () => BadDates(rows.Where(r => r.Item4.Text.Trim() != Day(r.Item1.Date))
                    .Select(r => Tuple.Create(r.Item1.Name, r.Item4)))))
            {
                return;
            }

            using (api.Database.BufferedUpdate())
            {
                foreach (var row in rows)
                {
                    var app = row.Item1;
                    var version = row.Item3.Text.Trim();
                    var text = row.Item4.Text.Trim();
                    var newVersion = version != (app.Version ?? string.Empty).Trim();
                    var newDate = text != Day(app.Date);
                    if (row.Item2.IsChecked != true && !newVersion && !newDate)
                    {
                        continue;
                    }

                    var date = DateTime.MinValue;
                    if (newDate && !ParseDay(text, out date))
                    {
                        continue;
                    }

                    var game = api.Database.Games.Get(app.Id);
                    if (game == null)
                    {
                        continue;
                    }

                    if (newVersion || newDate)
                    {
                        if (newVersion)
                        {
                            game.Version = version;
                        }

                        if (newDate)
                        {
                            game.ReleaseDate = new ReleaseDate(date);
                        }

                        api.Database.Games.Update(game);
                    }

                    state.Checked[app.Id] = DateTime.Today;
                }
            }

            Save(state);
            ages.RunIfOn();
        }

        /// <summary>A reminder, at most once a month.</summary>
        public void RemindIfDue()
        {
            var state = Load();
            var month = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            if (state.Sources.Count == 0 || state.NoticeMonth == month)
            {
                return;
            }

            var count = Due(state).Count;
            if (count == 0)
            {
                return;
            }

            state.NoticeMonth = month;
            Save(state);
            api.Notifications.Add(new NotificationMessage("toolkit-app-manual",
                "Playnite Toolkit: " + count + " app(s) to check by hand. Click for the list.",
                NotificationType.Info, ShowManual));
        }

        /// <summary>A button after a date box that opens a calendar in the theme's colors; picking a day writes it into the box.</summary>
        private static void AddCalendar(Panel panel, TextBox box)
        {
            var glyph = new TextBlock { Text = "\uE787", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16 };
            var button = new Button
            {
                Content = glyph,
                ToolTip = "Pick a Date",
                Padding = new Thickness(9, 2, 9, 2),
                Margin = new Thickness(4, 0, 0, 0)
            };
            var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false };
            button.Click += delegate
            {
                // Built on each click, so it opens on the date now in the box.
                DateTime picked;
                var hasDate = ParseDay(box.Text, out picked);
                var start = hasDate ? picked : DateTime.Today;
                var frame = new Border { Padding = new Thickness(10), BorderThickness = new Thickness(1) };
                frame.Background = ThemeBrush(panel, new SolidColorBrush(Color.FromRgb(32, 33, 36)), "PopupBackgroundBrush", "WindowBackgourndBrush");
                frame.BorderBrush = ThemeBrush(panel, Brushes.Gray, "PopupBorderBrush", "GlyphBrush");
                popup.Child = frame;
                ShowMonth(frame, new DateTime(start.Year, start.Month, 1), hasDate ? picked : (DateTime?)null, day =>
                {
                    box.Text = Day(day);
                    popup.IsOpen = false;
                });
                popup.IsOpen = true;
            };
            panel.Children.Add(button);
            panel.Children.Add(popup);
        }

        /// <summary>Fills the calendar with one month: arrows for year and month, weekday names, then the days.</summary>
        private static void ShowMonth(Border frame, DateTime month, DateTime? selected, Action<DateTime> pick)
        {
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            Func<string, string, int, Dock, Button> arrow = (text, tip, months, side) =>
            {
                var move = CalendarButton(text, 18);
                move.ToolTip = tip;
                move.Click += delegate
                {
                    if (month.Year > 1900 && month.Year < 2200)
                    {
                        ShowMonth(frame, month.AddMonths(months), selected, pick);
                    }
                };
                DockPanel.SetDock(move, side);
                return move;
            };
            header.Children.Add(arrow("\u00AB", "Previous Year", -12, Dock.Left));
            header.Children.Add(arrow("\u2039", "Previous Month", -1, Dock.Left));
            header.Children.Add(arrow("\u00BB", "Next Year", 12, Dock.Right));
            header.Children.Add(arrow("\u203A", "Next Month", 1, Dock.Right));
            var title = CalendarText(month.ToString("MMMM yyyy", CultureInfo.InvariantCulture), 17);
            title.FontWeight = FontWeights.Bold;
            header.Children.Add(title);

            var grid = new UniformGrid { Columns = 7 };
            var firstDay = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            for (var i = 0; i < 7; i++)
            {
                var name = CalendarText(CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedDayNames[(firstDay + i) % 7].Substring(0, 2), 13);
                name.Opacity = 0.7;
                name.Margin = new Thickness(0, 0, 0, 4);
                grid.Children.Add(name);
            }

            var blank = ((int)month.DayOfWeek - firstDay + 7) % 7;
            for (var i = 0; i < blank; i++)
            {
                grid.Children.Add(new Border());
            }

            for (var number = 1; number <= DateTime.DaysInMonth(month.Year, month.Month); number++)
            {
                var day = new DateTime(month.Year, month.Month, number);
                var choose = CalendarButton(number.ToString(CultureInfo.InvariantCulture), 15);
                var label = (TextBlock)choose.Content;
                if (selected.HasValue && selected.Value == day)
                {
                    label.SetResourceReference(TextBlock.ForegroundProperty, "GlyphBrush");
                    label.FontSize = 19;
                    label.FontWeight = FontWeights.Bold;
                }

                if (day == DateTime.Today)
                {
                    label.TextDecorations = TextDecorations.Underline;
                }

                choose.Click += delegate { pick(day); };
                grid.Children.Add(choose);
            }

            var all = new StackPanel { Width = 300 };
            all.Children.Add(header);
            // Room for six weeks, so the arrows stay put from month to month.
            all.Children.Add(new Border { Height = 252, Child = new Border { Child = grid, VerticalAlignment = VerticalAlignment.Top } });
            frame.Child = all;
        }

        private static TextBlock CalendarText(string text, double size)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = size,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return block;
        }

        private static Button CalendarButton(string text, double size)
        {
            return new Button
            {
                Content = CalendarText(text, size),
                Width = 38,
                Height = 34,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                Margin = new Thickness(2)
            };
        }

        private static Brush ThemeBrush(FrameworkElement element, Brush fallback, params string[] keys)
        {
            return keys.Select(k => element.TryFindResource(k) as Brush).FirstOrDefault(b => b != null) ?? fallback;
        }

        private static string Day(DateTime? date)
        {
            return date.HasValue ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
        }

        // ------------------------------------------------------------ helpers

        private static bool ParseDay(string text, out DateTime date)
        {
            return DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

        /// <summary>Outlines unreadable dates in red and says which; null when all are fine.</summary>
        private static string BadDates(IEnumerable<Tuple<string, TextBox>> boxes)
        {
            var bad = new List<string>();
            foreach (var pair in boxes)
            {
                DateTime date;
                if (ParseDay(pair.Item2.Text, out date))
                {
                    pair.Item2.ClearValue(Control.BorderBrushProperty);
                }
                else
                {
                    pair.Item2.BorderBrush = Brushes.Red;
                    bad.Add(pair.Item1);
                }
            }

            return bad.Count == 0 ? null
                : "Please fix the date (like 2026-12-31) for:\n" + string.Join("\n", bad.ToArray());
        }

        private List<App> Apps(State state)
        {
            var apps = new List<App>();
            foreach (var game in api.Database.Games.ToList())
            {
                var category = game.Categories == null ? null
                    : game.Categories.Select(c => Regex.Match(c.Name ?? string.Empty, @"Apps \((.+)\)")).FirstOrDefault(m => m.Success);
                if (category == null)
                {
                    continue;
                }

                string source;
                state.Sources.TryGetValue(game.Id, out source);
                var date = game.ReleaseDate;
                apps.Add(new App
                {
                    Id = game.Id,
                    Name = game.Name,
                    Version = game.Version,
                    Date = date.HasValue && date.Value.Month.HasValue
                        ? new DateTime(date.Value.Year, date.Value.Month.Value, date.Value.Day ?? 1)
                        : (DateTime?)null,
                    Category = category.Groups[1].Value,
                    Ignored = state.Ignored.Contains(game.Id),
                    Urls = game.Links == null ? new List<string>() : game.Links.Select(l => l.Url ?? string.Empty).ToList(),
                    Source = source,
                    Page = game.Links == null ? null : game.Links
                        .OrderBy(l => (l.Name ?? string.Empty).StartsWith("Official Website", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                        .Select(l => l.Url).FirstOrDefault(Util.IsUrl)
                });
            }

            return apps;
        }

        private static string Plain(string name)
        {
            return Regex.Replace(name ?? string.Empty, @"[^\p{L}\p{Nd}+]", string.Empty).ToLowerInvariant();
        }

        private static TextBlock Note(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return block;
        }

        private static FrameworkElement Row(string label, FrameworkElement right)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var text = Note(label);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            return row;
        }

        private static Button DialogButton(string text)
        {
            return new Button { Content = text, Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(0, 0, 8, 0) };
        }

        /// <summary>A scrolling list with OK, Cancel and an optional extra button. True if OK was clicked.</summary>
        private bool Window(string title, string help, UIElement list, string okText, string extraText, Action extra, bool large = false,
            List<CheckBox> ticks = null, Func<string> check = null)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
            Look.Apply(window);
            var ok = false;

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            if (extraText != null)
            {
                var more = DialogButton(extraText);
                more.Click += delegate { extra(); window.Close(); };
                buttons.Children.Add(more);
            }

            var yes = DialogButton(okText);
            yes.Click += delegate
            {
                var problem = check == null ? null : check();
                if (problem != null)
                {
                    api.Dialogs.ShowMessage(problem, ToolkitPlugin.Title);
                    return;
                }

                ok = true;
                window.Close();
            };
            buttons.Children.Add(yes);
            var cancel = DialogButton("Cancel");
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0);
            buttons.Children.Add(cancel);

            var bottom = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            var select = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 10, 0, 0)
            };
            if (ticks != null && ticks.Count > 0)
            {
                var all = DialogButton("Select All");
                all.Click += delegate { ticks.ForEach(t => t.IsChecked = true); };
                var none = DialogButton("Deselect All");
                none.Click += delegate { ticks.ForEach(t => t.IsChecked = false); };
                select.Children.Add(all);
                select.Children.Add(none);
                var count = ListTools.CountText();
                count.Margin = new Thickness(6, 0, 0, 0);
                select.Children.Add(count);
                // "Apply Ticked (3)": only buttons that act on the ticked ones change; "Save" stays as it is
                var acts = okText.EndsWith(" Ticked");
                ListTools.Track(ticks, count, acts ? yes : null, okText);
            }

            bottom.Children.Add(select);

            var top = Note(help);
            top.Margin = new Thickness(0, 0, 0, 8);
            var panel = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            panel.Children.Add(top);
            panel.Children.Add(bottom);
            panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            window.Title = title;
            window.Content = panel;
            window.Width = large ? Math.Min(1100, SystemParameters.WorkArea.Width * 0.95) : 820;
            window.Height = large ? SystemParameters.WorkArea.Height * 0.9 : 600;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowDialog();
            return ok;
        }

        private State Load()
        {
            try
            {
                if (File.Exists(stateFile))
                {
                    var state = JsonConvert.DeserializeObject<State>(Util.ReadText(stateFile)) ?? new State();
                    savedSteps = new Dictionary<Guid, string>(state.Steps);
                    return state;
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read app-updates.json");
                File.Copy(stateFile, stateFile + ".bad", true);
            }

            return new State();
        }

        private void Save(State state)
        {
            Util.WriteText(stateFile, JsonConvert.SerializeObject(state, Formatting.Indented));
            savedSteps = new Dictionary<Guid, string>(state.Steps);
        }
    }
}
