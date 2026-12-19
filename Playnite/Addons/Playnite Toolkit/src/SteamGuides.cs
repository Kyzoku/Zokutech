using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Keeps the names of Steam Guides links true to what Steam has:
    /// "Steam Guides", "Steam Guides (No English)" or "Steam Guides (None)".
    /// A link with any other name is the user's own and is never touched.
    /// </summary>
    internal class SteamGuides
    {
        private const string HasEnglish = "Steam Guides";
        private const string NoEnglish = "Steam Guides (No English)";
        private const string NoGuides = "Steam Guides (None)";
        private const string SignInNeeded = "sign in needed"; // Steam hides some adult games' pages from visitors
        private const int PauseMs = 1500;       // between requests, so Steam doesn't block us
        private const int SkipDays = 7;         // "check all" skips these, so a cancelled run carries on
        private const int FailuresToStop = 5;   // in a row: offline or blocked
        private const int ReviewAtOnce = 100;   // new links shown per run
        private const int RetryNoMatchDays = 30;
        private static readonly Guid SteamLibrary = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");

        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Regex GuidesUrl = new Regex(
            @"^https?://(www\.)?steamcommunity\.com/app/(\d+)/guides/?([?#].*)?$", RegexOptions.IgnoreCase);

        private readonly IPlayniteAPI api;
        private readonly string dataDir;
        private readonly CancellationTokenSource closing = new CancellationTokenSource();
        private int busy;

        private class State
        {
            public string LastQuarter;
            public Dictionary<string, DateTime> Checked = new Dictionary<string, DateTime>();
            public List<Rejected> Rejected = new List<Rejected>();
            public Dictionary<string, DateTime> Unmatched = new Dictionary<string, DateTime>(); // by game Id
        }

        /// <summary>"This game is not that Steam game": never offered again, for any copy.</summary>
        private class Rejected
        {
            public string Key;
            public int AppId;
            public string Name;
            public string SteamName;
        }

        private class Candidate
        {
            public Guid Id;
            public string Name;
            public string Source;
            public int AppId;       // 0 = search Steam by name
            public bool ByName;
            public string SteamName;  // set when matched by name
            public bool SignIn;       // guides couldn't be read without a Steam account
            public string CloseTitle; // Steam's title, when it differs enough to ask
            public string Edition;    // Steam's title, when only the edition name differs
            public bool MayMatchName;
            public string LinkName;
        }

        private class Target
        {
            public Guid Id;
            public string Name;
            public string AppId;
            public string LinkName;
        }

        private class Result
        {
            public int Looked;
            public int Skipped;
            public bool Stopped;    // cancelled, blocked or offline: not the whole list
            public string StopReason;
            public List<string> Changed = new List<string>();
            public List<string> Failed = new List<string>();
            public List<string> NoMatch = new List<string>();
            public List<string> SignIn = new List<string>();
        }

        public SteamGuides(IPlayniteAPI api, string dataDir)
        {
            this.api = api;
            this.dataDir = dataDir;
        }

        private string StateFile { get { return Path.Combine(dataDir, "steam-guides.json"); } }
        private string ReportFile { get { return Path.Combine(dataDir, "steam-guides-report.txt"); } }

        // ================================================================ menu actions

        public void CheckAll()
        {
            var since = DateTime.Now.AddDays(-SkipDays);
            RunWithProgress(Find(api.Database.Games, n => true), since);
        }

        public void Recheck()
        {
            RunWithProgress(Find(api.Database.Games, IsMissing), null);
        }

        public void CheckSelected(List<Game> games)
        {
            RunWithProgress(Find(games, n => true), null);
        }

        /// <summary>Every game with no guides link, leaving out ones that had no match lately.</summary>
        public void AddMissing()
        {
            var state = Load();
            var games = api.Database.Games.ToList().Where(g =>
            {
                DateTime last;
                return !(state.Unmatched.TryGetValue(g.Id.ToString(), out last) && (DateTime.Now - last).TotalDays < RetryNoMatchDays);
            });
            RunAdd(Candidates(games));
        }

        public void AddToSelected(List<Game> games)
        {
            RunAdd(Candidates(games));
        }

        public void ShowReport()
        {
            if (!File.Exists(ReportFile))
            {
                api.Dialogs.ShowMessage("No Steam Guides check has been run yet.", ToolkitPlugin.Title);
                return;
            }

            ShowText(Util.ReadText(ReportFile));
        }

        // ================================================================ quarterly run

        /// <summary>
        /// Called on start and after library updates. Runs once per quarter (from Jan 1, Apr 1,
        /// Jul 1 and Oct 1), the first time Playnite is open, on links marked as missing guides.
        /// </summary>
        public void RunIfDue()
        {
            var now = DateTime.Now;
            var quarterStart = new DateTime(now.Year, now.Month, 1); // the start of this month
            var quarter = quarterStart.ToString("yyyy-MM");
            var state = Load();
            if (state.LastQuarter == null)
            {
                state.LastQuarter = quarter; // just installed: wait for the next quarter
                Save(state);
                return;
            }

            if (state.LastQuarter == quarter || Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                return;
            }

            var targets = Find(api.Database.Games, IsMissing);
            Task.Run(() =>
            {
                try
                {
                    // let Playnite finish starting
                    if (closing.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(60)))
                    {
                        return;
                    }

                    var result = Check(targets, quarterStart, closing.Token, null);
                    if (!result.Stopped)
                    {
                        var latest = Load();
                        latest.LastQuarter = quarter;
                        Save(latest);
                        AutoTasks.Ran(AutoTasks.Guides);
                    }

                    if (closing.IsCancellationRequested || targets.Count == 0)
                    {
                        return;
                    }

                    var report = Report(result);
                    Util.WriteText(ReportFile, report);
                    api.Notifications.Add(new NotificationMessage("toolkit-steam-guides",
                        "Playnite Toolkit: Steam Guides check done, " + result.Changed.Count + " link(s) changed. Click for details.",
                        NotificationType.Info, ShowReport));
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: monthly Steam Guides check failed");
                }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                }
            });
        }

        public void Stop()
        {
            closing.Cancel();
        }

        /// <summary>How many Steam Guides links are marked as having no guides.</summary>
        public int MissingCount()
        {
            return Find(api.Database.Games, IsMissing).Count;
        }

        // ================================================================ work

        private static bool IsMissing(string linkName)
        {
            return Same(linkName, NoEnglish) || Same(linkName, NoGuides);
        }

        private static bool Same(string a, string b)
        {
            return string.Equals((a ?? string.Empty).Trim(), b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsManaged(string linkName)
        {
            return Same(linkName, HasEnglish) || IsMissing(linkName);
        }

        private static string AppId(Link link)
        {
            var m = GuidesUrl.Match((link.Url ?? string.Empty).Trim());
            return m.Success ? m.Groups[2].Value : null;
        }

        private static List<Target> Find(IEnumerable<Game> games, Func<string, bool> wanted)
        {
            var list = new List<Target>();
            foreach (var game in games.ToList())
            {
                if (game.Links == null)
                {
                    continue;
                }

                foreach (var link in game.Links.ToList())
                {
                    var appId = AppId(link);
                    if (appId != null && IsManaged(link.Name) && wanted(link.Name))
                    {
                        list.Add(new Target { Id = game.Id, Name = game.Name, AppId = appId, LinkName = link.Name });
                    }
                }
            }

            return list;
        }

        private void RunWithProgress(List<Target> targets, DateTime? skipSince)
        {
            if (targets.Count == 0)
            {
                api.Dialogs.ShowMessage("No matching Steam Guides links.\n\nThe link's address must look like " +
                    "https://steamcommunity.com/app/123/guides and its name must be \"" + HasEnglish + "\", \"" +
                    NoEnglish + "\" or \"" + NoGuides + "\".", ToolkitPlugin.Title);
                return;
            }

            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                api.Dialogs.ShowMessage("A Steam Guides check is already running. Try again in a while.", ToolkitPlugin.Title);
                return;
            }

            try
            {
                Result result = null;
                Exception error = null;
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    try
                    {
                        progress.ProgressMaxValue = targets.Count;
                        result = Check(targets, skipSince, progress.CancelToken, (done, name) =>
                        {
                            progress.CurrentProgressValue = done;
                            progress.Text = "Checking Steam Guides (" + done + " of " + targets.Count + "): " + name;
                        });
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                }, new GlobalProgressOptions("Checking Steam Guides...", true) { IsIndeterminate = false });

                if (error != null)
                {
                    throw error;
                }

                var report = Report(result);
                Util.WriteText(ReportFile, report);
                ShowText(report);
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }
        }

        private Result Check(List<Target> targets, DateTime? skipSince, CancellationToken cancel, Action<int, string> report)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var result = new Result();
            var state = Load();
            var done = 0;
            var failures = 0;

            // one look per Steam game, however many copies of it there are
            foreach (var group in targets.GroupBy(t => t.AppId))
            {
                if (cancel.IsCancellationRequested)
                {
                    result.Stopped = true;
                    result.StopReason = "Cancelled.";
                    break;
                }

                var name = group.First().Name;
                done += group.Count();
                if (report != null)
                {
                    report(done, name);
                }

                DateTime last;
                if (skipSince != null && state.Checked.TryGetValue(group.Key, out last) && last >= skipSince.Value)
                {
                    result.Skipped++;
                    continue;
                }

                string newName;
                try
                {
                    newName = Lookup(group.Key, cancel);
                }
                catch (OperationCanceledException)
                {
                    result.Stopped = true;
                    result.StopReason = "Cancelled.";
                    break;
                }
                catch (WebException ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: Steam Guides check failed for app " + group.Key);
                    var response = ex.Response as HttpWebResponse;
                    if (response != null && (int)response.StatusCode == 429)
                    {
                        result.Stopped = true;
                        result.StopReason = "Steam asked us to slow down. Run it again later.";
                        break;
                    }

                    newName = null;
                }
                catch (IOException ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: Steam Guides check failed for app " + group.Key);
                    newName = null;
                }

                if (newName == null)
                {
                    result.Failed.Add(name + "  (app " + group.Key + ")");
                    if (++failures >= FailuresToStop)
                    {
                        result.Stopped = true;
                        result.StopReason = "Stopped after " + failures + " failures in a row. Check your connection and try again later.";
                        break;
                    }

                    continue;
                }

                failures = 0;
                if (newName == SignInNeeded)
                {
                    result.SignIn.Add(name + "  (app " + group.Key + ")"); // the link stays as it is
                    state.Checked[group.Key] = DateTime.Now;
                    continue;
                }

                result.Looked++;
                foreach (var target in group.GroupBy(t => t.Id).Select(g => g.First()))
                {
                    Rename(target, newName, result);
                }

                state.Checked[group.Key] = DateTime.Now;
                if (result.Looked % 20 == 0)
                {
                    SaveChecked(state);
                }
            }

            SaveChecked(state);
            return result;
        }

        private static List<SteamTitle> SearchStore(string query, CancellationToken cancel)
        {
            if (cancel.WaitHandle.WaitOne(PauseMs))
            {
                throw new OperationCanceledException();
            }

            var request = (HttpWebRequest)WebRequest.Create(
                "https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(query));
            request.UserAgent = "PlayniteToolkit";
            request.Timeout = 20000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            var titles = new List<SteamTitle>();
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                foreach (var item in Util.Items(JObject.Parse(reader.ReadToEnd())["items"]))
                {
                    int id;
                    if (Util.Str(item, "type") == "app" && int.TryParse(Util.Str(item, "id"), out id))
                    {
                        titles.Add(new SteamTitle { AppId = id, Name = Util.Str(item, "name") });
                    }
                }
            }

            return titles;
        }

        /// <summary>The name the link should have, or null if Steam's answer wasn't a guides page.</summary>
        private string Lookup(string appId, CancellationToken cancel)
        {
            // "Top Rated" obeys the language filter; the default guides page ignores it
            var url = "https://steamcommunity.com/app/" + appId + "/guides/?browsefilter=toprated&l=english";
            var english = Fetch(url + "&requiredtags%5B%5D=english", appId, cancel);
            if (english == null || english == SignInNeeded)
            {
                return english;
            }

            if (HasEntries(english))
            {
                return HasEnglish;
            }

            var any = Fetch(url, appId, cancel);
            if (any == null || any == SignInNeeded)
            {
                return any;
            }

            return HasEntries(any) ? NoEnglish : NoGuides;
        }

        private static bool HasEntries(string html)
        {
            return html.Contains("workshopItemApp guide");
        }

        private static string Fetch(string url, string appId, CancellationToken cancel)
        {
            if (cancel.WaitHandle.WaitOne(PauseMs))
            {
                throw new OperationCanceledException();
            }

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) PlayniteToolkit";
            request.Timeout = 20000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            // answers Steam's age and mature content questions for this one game
            request.Headers[HttpRequestHeader.Cookie] = "wants_mature_content_apps=" + appId +
                "; wants_mature_content=1; birthtime=0; lastagecheckage=1-0-1970; Steam_Language=english";

            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                var html = reader.ReadToEnd();
                if (html.Contains("You must be logged in to view this Community Hub"))
                {
                    return SignInNeeded;
                }

                var samePage = response.ResponseUri.AbsolutePath.StartsWith("/app/" + appId + "/", StringComparison.Ordinal);
                return samePage && html.Contains("apphub_Guides") ? html : null;
            }
        }

        private void Rename(Target target, string newName, Result result)
        {
            api.MainView.UIDispatcher.Invoke(new Action(() =>
            {
                var game = api.Database.Games.Get(target.Id);
                if (game == null || game.Links == null)
                {
                    return;
                }

                var changed = false;
                var links = new ObservableCollection<Link>();
                foreach (var link in game.Links)
                {
                    if (AppId(link) == target.AppId && IsManaged(link.Name) && link.Name != newName)
                    {
                        result.Changed.Add(game.Name + ":  " + link.Name + "  ->  " + newName);
                        links.Add(new Link(newName, link.Url));
                        changed = true;
                    }
                    else
                    {
                        links.Add(link);
                    }
                }

                if (changed)
                {
                    game.Links = links;
                    api.Database.Games.Update(game);
                }
            }));
        }

        // ================================================================ adding missing links

        private static bool HasGuidesLink(Game game)
        {
            return game.Links != null && game.Links.Any(l => AppId(l) != null ||
                (l.Name ?? string.Empty).Trim().StartsWith(HasEnglish, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The app number the game already carries: from the Steam library or a Steam/SteamDB link.</summary>
        private static int KnownAppId(Game game)
        {
            int id;
            if (game.PluginId == SteamLibrary && int.TryParse(game.GameId, out id))
            {
                return id;
            }

            if (game.Links != null)
            {
                foreach (var pattern in new[] { @"store\.steampowered\.com/app/(\d+)", @"(?:steamcommunity\.com|steamdb\.info)/app/(\d+)" })
                {
                    foreach (var link in game.Links)
                    {
                        var m = Regex.Match(link.Url ?? string.Empty, pattern, RegexOptions.IgnoreCase);
                        if (m.Success && int.TryParse(m.Groups[1].Value, out id))
                        {
                            return id;
                        }
                    }
                }
            }

            return 0;
        }

        private static List<Candidate> Candidates(IEnumerable<Game> games)
        {
            return games.ToList()
                .Where(g => !string.IsNullOrWhiteSpace(g.Name) && !AppUpdates.IsApp(g) && !HasGuidesLink(g)) // apps have no Steam guides
                .Select(g => new Candidate
                {
                    Id = g.Id,
                    Name = g.Name,
                    Source = g.Source == null ? "no source" : g.Source.Name,
                    AppId = KnownAppId(g),
                    // a console copy shouldn't pick up the PC version's guides by name alone
                    MayMatchName = g.Platforms == null || g.Platforms.Count == 0 || g.Platforms.Any(p =>
                        (p.Name ?? string.Empty).StartsWith("PC", StringComparison.OrdinalIgnoreCase) ||
                        (p.SpecificationId ?? string.Empty).StartsWith("pc_", StringComparison.OrdinalIgnoreCase))
                })
                .OrderBy(c => c.AppId == 0 ? 1 : 0).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void RunAdd(List<Candidate> candidates)
        {
            if (candidates.Count == 0)
            {
                Toast.Show(api, "Nothing to add: these games already have a Steam Guides link, or had no Steam match lately.\n\n" +
                    "Right-click a game to try it again.");
                return;
            }

            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                api.Dialogs.ShowMessage("A Steam Guides check is already running. Try again in a while.", ToolkitPlugin.Title);
                return;
            }

            try
            {
                var found = new List<Candidate>();
                var result = new Result();
                Exception error = null;
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    try
                    {
                        progress.ProgressMaxValue = 1000; // whichever is further along: games checked, or links found out of the limit
                        FindGuides(candidates, found, result, progress.CancelToken, (done, name) =>
                        {
                            progress.CurrentProgressValue = (long)(1000.0 * Math.Max((double)done / Math.Max(1, candidates.Count), Math.Min(1.0, (double)found.Count / ReviewAtOnce)));
                            progress.Text = "Checked " + done + " of " + candidates.Count + ". Found " + found.Count + " (stops at " + ReviewAtOnce + "). Looking up: " + name;
                        });
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                }, new GlobalProgressOptions("Looking for Steam Guides...", true) { IsIndeterminate = false });

                if (error != null)
                {
                    throw error;
                }

                if (found.Count > 0)
                {
                    Review(found, result);
                }

                var report = Report(result);
                Util.WriteText(ReportFile, report);
                ShowText(report);
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }
        }

        private void FindGuides(List<Candidate> candidates, List<Candidate> found, Result result, CancellationToken cancel, Action<int, string> report)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var state = Load();
            var names = new Dictionary<string, TitleResult>(StringComparer.OrdinalIgnoreCase);
            var guides = new Dictionary<int, string>();
            var done = 0;
            var failures = 0;
            foreach (var game in candidates)
            {
                if (cancel.IsCancellationRequested)
                {
                    result.Stopped = true;
                    result.StopReason = "Cancelled.";
                    break;
                }

                if (found.Count >= ReviewAtOnce)
                {
                    result.Stopped = true;
                    result.StopReason = "Stopped at " + ReviewAtOnce + " links. " + (candidates.Count - done) + " of " + candidates.Count +
                        " games are still to be checked. Run it again for more.";
                    break;
                }

                report(++done, game.Name);
                try
                {
                    if (game.AppId == 0)
                    {
                        TitleResult match = null;
                        if (game.MayMatchName && !names.TryGetValue(game.Name, out match))
                        {
                            var key = TitleMatch.Key(game.Name);
                            match = TitleMatch.Find(game.Name, query => SearchStore(query, cancel),
                                appId => state.Rejected.Any(r => r.Key == key && r.AppId == appId));
                            names[game.Name] = match;
                        }

                        if (match == null || match.AppId == 0)
                        {
                            state.Unmatched[game.Id.ToString()] = DateTime.Now;
                            result.NoMatch.Add(game.Name + "  (" + game.Source + ")");
                            continue;
                        }

                        game.AppId = match.AppId;
                        game.SteamName = match.Name;
                        game.CloseTitle = match.Sure ? null : match.Name;
                        game.Edition = match.Sure && !match.Exact ? match.Name : null;
                        game.ByName = true;
                    }

                    string linkName;
                    if (!guides.TryGetValue(game.AppId, out linkName))
                    {
                        linkName = Lookup(game.AppId.ToString(), cancel);
                        guides[game.AppId] = linkName;
                    }

                    result.Looked++;
                    if (linkName == null)
                    {
                        result.Failed.Add(game.Name + "  (app " + game.AppId + ")");
                    }
                    else
                    {
                        if (linkName == SignInNeeded)
                        {
                            game.SignIn = true;
                            linkName = HasEnglish;
                            result.SignIn.Add(game.Name + "  (app " + game.AppId + ")");
                        }

                        game.LinkName = linkName;
                        found.Add(game);
                    }

                    failures = 0;
                }
                catch (OperationCanceledException)
                {
                    result.Stopped = true;
                    result.StopReason = "Cancelled.";
                    break;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: Steam Guides lookup failed for " + game.Name);
                    result.Failed.Add(game.Name);
                    var text = ex.ToString();
                    if (text.Contains("429") || ++failures >= FailuresToStop)
                    {
                        result.Stopped = true;
                        result.StopReason = "Steam stopped answering. Run it again later.";
                        break;
                    }
                }
            }

            state.LastQuarter = Load().LastQuarter;
            Save(state);
        }

        /// <summary>Shows what would be added; only ticked games change.</summary>
        private void Review(List<Candidate> found, Result result)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var list = new StackPanel();
            var boxes = new List<CheckBox>();
            // the ones that need a decision go first
            found = found.OrderBy(g => g.CloseTitle != null ? 0 : (g.ByName ? 1 : 2)).ToList();
            foreach (var game in found)
            {
                // the box has no text of its own: theme checkboxes don't wrap it
                var box = new CheckBox { IsChecked = game.CloseTitle == null && !game.SignIn, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
                boxes.Add(box);

                var lines = new StackPanel();
                Action<string, bool> line = (content, bold) =>
                {
                    var block = new TextBlock { Text = content, TextWrapping = TextWrapping.Wrap };
                    block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    if (bold)
                    {
                        block.FontWeight = FontWeights.Bold;
                    }

                    lines.Children.Add(block);
                };
                line(game.Name + "  (" + game.Source + ")", true);
                line("Adds: " + game.LinkName, false);
                if (game.CloseTitle != null)
                {
                    line("CLOSE MATCH, is this it? Steam calls it: " + game.CloseTitle, false);
                }
                else if (game.ByName)
                {
                    line("Matched by name" + (game.Edition != null ? ", Steam calls it: " + game.Edition : ""), false);
                }

                if (game.SignIn)
                {
                    line("NOT CHECKED: Steam only shows this game's guides when signed in. Tick to add a plain Steam Guides link.", false);
                }

                // clicking the text ticks the box too
                lines.Background = System.Windows.Media.Brushes.Transparent;
                lines.MouseLeftButtonUp += delegate { box.IsChecked = box.IsChecked != true; };

                var url = "https://store.steampowered.com/app/" + game.AppId;
                var view = new Button { Content = "View", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
                view.Click += delegate { System.Diagnostics.Process.Start(url); };

                var buttonsHere = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                buttonsHere.Children.Add(view);
                if (game.ByName)
                {
                    var current = game;
                    var not = new Button { Content = "Not This Game", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 8, 0) };
                    var rejected = false;
                    not.Click += delegate
                    {
                        rejected = !rejected;
                        SetRejected(current, rejected); // saved at once, even if the window is then cancelled
                        if (rejected)
                        {
                            box.IsChecked = false;
                        }

                        box.IsEnabled = !rejected;
                        lines.IsEnabled = !rejected;
                        lines.Opacity = rejected ? 0.45 : 1;
                        not.Content = rejected ? "Undo" : "Not This Game";
                    };
                    buttonsHere.Children.Add(not);
                }

                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
                DockPanel.SetDock(box, Dock.Left);
                DockPanel.SetDock(buttonsHere, Dock.Right);
                row.Children.Add(box);
                row.Children.Add(buttonsHere);
                row.Children.Add(lines); // last: takes the width that is left, so it wraps
                list.Children.Add(row);
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Func<string, Button> button = label =>
            {
                var b = new Button { Content = label, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 12, 0, 0) };
                buttons.Children.Add(b);
                return b;
            };
            var add = button("Add Ticked");
            add.Click += delegate { window.DialogResult = true; };
            button("Cancel").IsCancel = true;
            var count = ListTools.CountText();
            ListTools.Track(boxes, count, add, "Add Ticked");
            var top = ListTools.TopBar("Tick the games to add a Steam Guides link to. Close matches and games Steam only shows when signed in start unticked. Anything left unticked is offered again next time.", count, boxes);

            var panel = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

            window.Title = ToolkitPlugin.Title;
            window.Content = panel;
            window.Width = 800;
            window.Height = 600;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            if (window.ShowDialog() != true)
            {
                return;
            }

            var rejections = Load().Rejected;
            for (var i = 0; i < found.Count; i++)
            {
                if (boxes[i].IsChecked != true)
                {
                    continue; // not now: it is offered again next time
                }

                var pick = found[i];
                if (pick.ByName && rejections.Any(r => r.Key == TitleMatch.Key(pick.Name) && r.AppId == pick.AppId))
                {
                    continue; // said "not this game" on another copy
                }

                var game = api.Database.Games.Get(pick.Id);
                if (game == null || HasGuidesLink(game))
                {
                    continue;
                }

                try
                {
                    var link = new Link(pick.LinkName, "https://steamcommunity.com/app/" + pick.AppId + "/guides");
                    game.Links = new ObservableCollection<Link>(LinkOrder.Insert(game.Links, link));
                    api.Database.Games.Update(game);
                    result.Changed.Add(game.Name + ":  added " + link.Name);
                }
                catch (Exception ex)
                {
                    // one odd game shouldn't stop the rest
                    result.Failed.Add(game.Name + ": " + ex.Message);
                }
            }
        }

        private void SetRejected(Candidate game, bool rejected)
        {
            var state = Load();
            var key = TitleMatch.Key(game.Name);
            state.Rejected.RemoveAll(r => r.Key == key && r.AppId == game.AppId);
            if (rejected)
            {
                state.Rejected.Add(new Rejected { Key = key, AppId = game.AppId, Name = game.Name, SteamName = game.SteamName });
            }

            Save(state);
        }

        /// <summary>The "not this game" list, so a mistake can be taken back.</summary>
        public void ShowRejected()
        {
            var entries = Load().Rejected.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (entries.Count == 0)
            {
                Toast.Show(api, "No matches have been turned down.");
                return;
            }

            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var list = new StackPanel();
            var shown = entries.Count;
            var counter = ListTools.CountText();
            Action recount = () => counter.Text = shown + " turned down";
            recount();
            var note = new TextBlock { Text = "Steam titles you marked \"Not This Game\". Allow one again if it was a mistake.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            counter.Margin = new Thickness(0, 0, 0, 10);
            foreach (var entry in entries)
            {
                var current = entry;
                var text = new TextBlock { Text = current.Name + "\nis not: " + current.SteamName, TextWrapping = TextWrapping.Wrap };
                text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var allow = new Button { Content = "Allow Again", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
                allow.Click += delegate
                {
                    var state = Load();
                    state.Rejected.RemoveAll(r => r.Key == current.Key && r.AppId == current.AppId);
                    // also forget "no match" notes, so the library-wide run looks again
                    state.Unmatched.Clear();
                    Save(state);
                    row.Visibility = Visibility.Collapsed;
                    shown--;
                    recount();
                };
                DockPanel.SetDock(allow, Dock.Right);
                row.Children.Add(allow);
                row.Children.Add(text);
                list.Children.Add(row);
            }

            window.Title = ToolkitPlugin.Title;
            var body = new DockPanel { Margin = new Thickness(16) };
            var header = new StackPanel();
            header.Children.Add(note);
            header.Children.Add(counter);
            DockPanel.SetDock(header, Dock.Top);
            body.Children.Add(header);
            body.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            window.Content = body;
            window.Width = 600;
            window.Height = 500;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowDialog();
        }

        // ================================================================ report and state

        private static string Report(Result r)
        {
            var text = new StringBuilder();
            text.AppendLine("Steam Guides check, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            if (r.Stopped)
            {
                text.AppendLine(r.StopReason);
            }

            text.AppendLine("Games looked up: " + r.Looked + ".  Links changed: " + r.Changed.Count + ".");
            if (r.Skipped > 0)
            {
                text.AppendLine("Skipped (checked recently): " + r.Skipped + ".");
            }

            if (r.Changed.Count > 0)
            {
                text.AppendLine().AppendLine("Changed:");
                foreach (var line in r.Changed)
                {
                    text.AppendLine("    " + line);
                }
            }

            if (r.Failed.Count > 0)
            {
                text.AppendLine().AppendLine("Couldn't check (left as they were):");
                foreach (var line in r.Failed)
                {
                    text.AppendLine("    " + line);
                }
            }

            if (r.SignIn.Count > 0)
            {
                text.AppendLine().AppendLine("Not checked, Steam only shows these when signed in (look in your browser):");
                foreach (var line in r.SignIn)
                {
                    text.AppendLine("    " + line);
                }
            }

            if (r.NoMatch.Count > 0)
            {
                text.AppendLine().AppendLine("No Steam match (add a Steam store link to a game to include it):");
                foreach (var line in r.NoMatch)
                {
                    text.AppendLine("    " + line);
                }
            }

            return text.ToString();
        }

        private void ShowText(string text)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            window.Title = ToolkitPlugin.Title;
            window.Content = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                Margin = new Thickness(16),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            window.Width = 650;
            window.Height = 500;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowDialog();
        }

        private State Load()
        {
            try
            {
                if (File.Exists(StateFile))
                {
                    var state = JsonConvert.DeserializeObject<State>(Util.ReadText(StateFile));
                    if (state != null)
                    {
                        if (state.Rejected == null)
                        {
                            state.Rejected = new List<Rejected>();
                        }

                        if (state.Unmatched == null)
                        {
                            state.Unmatched = new Dictionary<string, DateTime>();
                        }

                        if (state.Checked == null)
                        {
                            state.Checked = new Dictionary<string, DateTime>();
                        }

                        return state;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read steam-guides.json");
            }

            return new State();
        }

        private void Save(State state)
        {
            Directory.CreateDirectory(dataDir);
            Util.WriteText(StateFile, JsonConvert.SerializeObject(state, Formatting.Indented));
        }

        /// <summary>Saves the check dates without changing which quarter is done.</summary>
        private void SaveChecked(State state)
        {
            var saved = Load(); // keep what may have changed since this run read the file
            state.LastQuarter = saved.LastQuarter;
            state.Rejected = saved.Rejected;
            Save(state);
        }
    }
}
