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
        private const string DualLanguage = "Steam Guides (Dual Language)"; // the old way of saying "leave this alone"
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

        // ================================================================ keep as Steam Guides

        private string KeptFile { get { return Path.Combine(dataDir, "kept-guides.json"); } }

        /// <summary>Games whose Steam Guides link stays as it is: checks never rename it.</summary>
        private HashSet<Guid> LoadKept()
        {
            try
            {
                if (File.Exists(KeptFile))
                {
                    return JsonConvert.DeserializeObject<HashSet<Guid>>(Util.ReadText(KeptFile)) ?? new HashSet<Guid>();
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read kept-guides.json");
                Util.Damaged(KeptFile, ex);
            }

            return new HashSet<Guid>();
        }

        private void SaveKept(HashSet<Guid> kept)
        {
            Directory.CreateDirectory(dataDir);
            Util.WriteText(KeptFile, JsonConvert.SerializeObject(kept.ToList(), Formatting.Indented));
        }

        public bool IsKept(Guid id)
        {
            return LoadKept().Contains(id);
        }

        public int KeptCount()
        {
            return LoadKept().Count(id => api.Database.Games.Get(id) != null);
        }

        /// <summary>Whether the right-click menu should offer the Keep setting for this game.</summary>
        public static bool CanKeep(Game game)
        {
            return game.Links != null && game.Links.Any(l => AppId(l) != null &&
                (IsManaged(l.Name) || Same(l.Name, DualLanguage)));
        }

        public bool AllKept(List<Game> games)
        {
            var kept = LoadKept();
            var able = games.Where(CanKeep).ToList();
            return able.Count > 0 && able.All(g => kept.Contains(g.Id));
        }

        /// <summary>Turns the setting on or off, for every copy that links the same Steam guides.</summary>
        public void SetKept(List<Game> games, bool keep)
        {
            var apps = new HashSet<string>(games.Where(g => g.Links != null).SelectMany(g => g.Links).Select(AppId).Where(a => a != null));
            var all = api.Database.Games.ToList().Where(g => g.Links != null && g.Links.Any(l => apps.Contains(AppId(l) ?? string.Empty))).ToList();
            var kept = LoadKept();
            foreach (var game in all)
            {
                if (keep)
                {
                    PlainLinks(game);
                    kept.Add(game.Id);
                }
                else
                {
                    kept.Remove(game.Id);
                }
            }

            SaveKept(kept);
            Toast.Show(api, keep
                ? "Keeping the Steam Guides link on " + all.Count + (all.Count == 1 ? " game." : " games.")
                : "Checks can rename the link again on " + all.Count + (all.Count == 1 ? " game." : " games."));
        }

        // names a game's guides links plain "Steam Guides"
        private bool PlainLinks(Game game)
        {
            Func<Link, bool> other = l => IsMissing(l.Name) || Same(l.Name, DualLanguage);
            if (game.Links == null || !game.Links.Any(other))
            {
                return false;
            }

            game.Links = new ObservableCollection<Link>(game.Links.Select(l => other(l) ? new Link(HasEnglish, l.Url) : l));
            api.Database.Games.Update(game);
            return true;
        }

        /// <summary>Old "Dual Language" links become plain "Steam Guides" with Keep turned on.</summary>
        public void MoveDualLanguage()
        {
            var games = api.Database.Games.ToList()
                .Where(g => g.Links != null && g.Links.Any(l => Same(l.Name, DualLanguage))).ToList();
            if (games.Count == 0)
            {
                return;
            }

            // remember them first, so a link is never renamed without being kept
            var kept = LoadKept();
            foreach (var game in games)
            {
                kept.Add(game.Id);
            }

            SaveKept(kept);
            using (api.Database.BufferedUpdate())
            {
                foreach (var game in games)
                {
                    PlainLinks(game);
                    Util.Log("Steam Guides: \"Dual Language\" link is now kept: " + game.Name);
                }
            }

            api.Notifications.Add(new NotificationMessage("toolkit-guides-kept",
                "Playnite Toolkit: " + games.Count + " Dual Language link(s) are now \"Steam Guides\" with Keep turned on.",
                NotificationType.Info));
        }

        /// <summary>The kept games, so the setting can be turned off again.</summary>
        public void ShowKept()
        {
            var games = LoadKept().Select(id => api.Database.Games.Get(id)).Where(g => g != null)
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (games.Count == 0)
            {
                Dlg.Say(api, "No Kept Games", "Right-click a game, then Playnite Toolkit > Steam Guides > Keep as Steam Guides.");
                return;
            }

            var rows = games.Select(game =>
            {
                var id = game.Id;
                return new Removable
                {
                    Title = game.Name,
                    Note = game.Source == null ? "no source" : game.Source.Name,
                    Button = "Stop Keeping",
                    Remove = () =>
                    {
                        var kept = LoadKept();
                        kept.Remove(id);
                        SaveKept(kept);
                    }
                };
            }).ToList();
            ShowRemovable("Kept Games", "Checks leave these Steam Guides links as they are.", rows);
        }

        private class Removable
        {
            public string Title;
            public string Note;
            public string Button;
            public Action Remove;
        }

        private void ShowRemovable(string heading, string subtitle, List<Removable> rows)
        {
            var list = new StackPanel();
            foreach (var entry in rows)
            {
                var current = entry;
                var row = new DockPanel { Margin = new Thickness(4, 5, 4, 5) };
                var button = new Button { Content = current.Button, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                button.Click += delegate
                {
                    current.Remove();
                    row.Visibility = Visibility.Collapsed;
                };
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
                var text = new StackPanel();
                text.Children.Add(Ui.Text(current.Title));
                text.Children.Add(new TextBlock { Text = current.Note, FontSize = 12, Foreground = Tk.MutedBrush, TextWrapping = TextWrapping.Wrap });
                row.Children.Add(text);
                list.Children.Add(row);
            }

            var close = new Button { Content = "Close", IsCancel = true, IsDefault = true };
            var window = Dlg.Shell(api, heading, subtitle, Scrolling(list), null, close);
            window.Width = 600;
            window.Height = 500;
            window.ShowDialog();
        }

        private static Border Scrolling(UIElement list)
        {
            return Dlg.Tile(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                new Thickness(10, 8, 6, 8));
        }

        /// <summary>When the monthly check will next run, as short text.</summary>
        public string NextCheck()
        {
            if (!AutoTasks.IsOn(AutoTasks.Guides))
            {
                return "Off";
            }

            var now = DateTime.Now;
            if (Load().LastQuarter != now.ToString("yyyy-MM"))
            {
                return "Next Start";
            }

            return new DateTime(now.Year, now.Month, 1).AddMonths(1).ToString("MMM d");
        }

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
                Dlg.Say(api, "No Report Yet", "No Steam Guides check has been run yet.");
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

                    Result result;
                    using (ActivityLog.Auto())
                    {
                        result = Check(targets, quarterStart, closing.Token, null);
                    }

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

        private List<Target> Find(IEnumerable<Game> games, Func<string, bool> wanted)
        {
            var list = new List<Target>();
            var kept = LoadKept();
            foreach (var game in games.ToList())
            {
                if (game.Links == null || kept.Contains(game.Id))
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
                Dlg.Say(api, "Nothing to Check", "No matching Steam Guides links. Kept games are left out.\n\nThe link's address must look like " +
                    "https://steamcommunity.com/app/123/guides and its name must be \"" + HasEnglish + "\", \"" +
                    NoEnglish + "\" or \"" + NoGuides + "\".");
                return;
            }

            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                Dlg.Say(api, "Already Checking", "A Steam Guides check is already running. Try again in a while.");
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
                        result = Check(targets, skipSince, progress.CancelToken, (done, name, left) =>
                        {
                            progress.CurrentProgressValue = done;
                            progress.Text = "Checking Steam Guides (" + done + " of " + targets.Count + ")" + left + ": " + name;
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

        private Result Check(List<Target> targets, DateTime? skipSince, CancellationToken cancel, Action<int, string, string> report)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var result = new Result();
            var state = Load();
            var done = 0;
            var failures = 0;

            // for the time estimate: how many will really be looked up (the recently checked are skipped)
            var toLook = targets.Select(t => t.AppId).Distinct().Count(id =>
            {
                DateTime seen;
                return !(skipSince != null && state.Checked.TryGetValue(id, out seen) && seen >= skipSince.Value);
            });
            var looked = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();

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
                DateTime last;
                if (skipSince != null && state.Checked.TryGetValue(group.Key, out last) && last >= skipSince.Value)
                {
                    result.Skipped++;
                    continue;
                }

                if (report != null)
                {
                    var each = looked == 0 ? (PauseMs + 500) / 1000.0 : clock.Elapsed.TotalSeconds / looked;
                    report(done, name, TimeLeft(each * (toLook - looked)));
                }

                looked++;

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
            Note(result.Changed.Count, "renamed");
            return result;
        }

        /// <summary>For Recent Activity.</summary>
        private static void Note(int links, string did)
        {
            if (links > 0)
            {
                ActivityLog.Add(ActivityLog.Metadata, "guides", null, "Steam Guides", links + (links == 1 ? " link " : " links ") + did);
            }
        }

        private static string TimeLeft(double seconds)
        {
            if (seconds < 60)
            {
                return ", less than a minute left";
            }

            var minutes = (int)Math.Ceiling(seconds / 60);
            return ", about " + (minutes < 60 ? minutes + " min" : (minutes / 60) + " h " + (minutes % 60) + " min") + " left";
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
                Dlg.Say(api, "Already Checking", "A Steam Guides check is already running. Try again in a while.");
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
            Window window = null;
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

            var add = new Button { Content = "Add Ticked", IsDefault = true, Tag = Look.Primary };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            add.Click += delegate { window.DialogResult = true; };
            var count = ListTools.CountText();
            ListTools.Track(boxes, count, add, "Add Ticked");
            var top = ListTools.TopBar("Close matches and games Steam only shows when signed in start unticked. Unticked games are offered again next time.", count, boxes);

            var panel = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);
            panel.Children.Add(Scrolling(list));

            window = Dlg.Shell(api, "Add Missing Steam Guides Links", "Tick the games to add a link to.", panel, null, cancel, add);
            window.Width = 800;
            window.Height = 620;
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
                    var link = new Link(LoadKept().Contains(pick.Id) ? HasEnglish : pick.LinkName, "https://steamcommunity.com/app/" + pick.AppId + "/guides");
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

            Note(result.Changed.Count, "added");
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

            var rows = entries.Select(entry =>
            {
                var current = entry;
                return new Removable
                {
                    Title = current.Name,
                    Note = "is not: " + current.SteamName,
                    Button = "Allow Again",
                    Remove = () =>
                    {
                        var state = Load();
                        state.Rejected.RemoveAll(r => r.Key == current.Key && r.AppId == current.AppId);
                        // also forget "no match" notes, so the library-wide run looks again
                        state.Unmatched.Clear();
                        Save(state);
                    }
                };
            }).ToList();
            ShowRemovable("Turned-Down Matches", "Steam titles you marked \"Not This Game\". Allow one again if it was a mistake.", rows);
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
            var box = Dlg.Field(new TextBox
            {
                Text = text,
                IsReadOnly = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            box.VerticalContentAlignment = VerticalAlignment.Top;
            var close = new Button { Content = "Close", IsCancel = true, IsDefault = true };
            var window = Dlg.Shell(api, "Steam Guides Report", null, box, null, close);
            window.Width = 700;
            window.Height = 520;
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
                Util.Damaged(StateFile, ex);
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
