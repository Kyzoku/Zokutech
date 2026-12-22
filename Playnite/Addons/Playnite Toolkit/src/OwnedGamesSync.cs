using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>
    /// Keeps a list of owned games (other than Steam/Offline) on GitHub for the SteamGifts userscript.
    /// CSV columns: Name,Source,GameId. A game matched to Steam gets an extra row "name,Steam,appid".
    /// Only runs on the Playnite where it was set up: the token is encrypted for this Windows user
    /// and tied to this Playnite's configuration folder.
    /// </summary>
    internal class OwnedGamesSync
    {
        private const string ListUrl = "https://api.github.com/repos/Kyzoku/Zokutech/contents/Userscripts/SteamGifts/Owned%20Games.csv";
        private const string Branch = "main";
        private const string NoSource = "(no source)";
        private const int RetryUnmatchedDays = 30;
        private const int LookupDelayMs = 1500;

        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly HttpClient http = CreateClient();

        private readonly IPlayniteAPI api;
        private readonly string dataDir;
        private readonly object gate = new object();
        private readonly CancellationTokenSource closing = new CancellationTokenSource();

        private class Settings
        {
            public string Token;          // DPAPI-encrypted, base64
            public string PlaynitePath;
            public List<string> SkipSources = new List<string> { "Steam", "Offline" };
        }

        private class Entry
        {
            public string Name;
            public string Source;
            public string GameId;
            public List<int> LinkedApps = new List<int>();
        }

        private class SteamMatch
        {
            public int AppId;             // 0 = not found
            public string SteamName;
            public DateTime Checked;
        }

        public OwnedGamesSync(IPlayniteAPI api, string pluginDataDir)
        {
            this.api = api;
            dataDir = Path.Combine(pluginDataDir, "owned-games");
        }

        private string SettingsFile { get { return Path.Combine(dataDir, "settings.json"); } }
        private string CacheFile { get { return Path.Combine(dataDir, "steam-matches.json"); } }
        private string UnmatchedFile { get { return Path.Combine(dataDir, "unmatched.txt"); } }
        private string StatusFile { get { return Path.Combine(dataDir, "status.json"); } }

        /// <summary>Asked before each automatic run; false while the Settings switch is off.</summary>
        public Func<bool> Enabled;

        /// <summary>How the last uploads went, for the Home page and Settings.</summary>
        public class OwnedStatus
        {
            public DateTime? LastOk { get; set; }
            public DateTime? LastTry { get; set; }
            public int Games { get; set; }
            public string Error { get; set; }
            public bool SetUp { get; set; }
            public int Unmatched { get; set; }
        }

        private void RecordStatus(int games, string error)
        {
            try
            {
                var status = Load<OwnedStatus>(StatusFile) ?? new OwnedStatus();
                status.LastTry = DateTime.Now;
                status.Games = games;
                if (error == null)
                {
                    status.LastOk = DateTime.Now;
                }

                status.Error = error;
                Save(StatusFile, status);
            }
            catch (Exception)
            {
            }
        }

        public OwnedStatus Status()
        {
            OwnedStatus status = null;
            try
            {
                status = Load<OwnedStatus>(StatusFile);
            }
            catch (Exception)
            {
            }

            status = status ?? new OwnedStatus();
            status.SetUp = Ready() != null;
            try
            {
                status.Unmatched = 0;
                if (File.Exists(UnmatchedFile))
                {
                    foreach (var line in File.ReadAllLines(UnmatchedFile))
                    {
                        if (line.Trim().Length > 0)
                        {
                            status.Unmatched++;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }

            return status;
        }

        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PlayniteToolkit");
            return client;
        }

        // ================================================================ menu actions

        public void Setup()
        {
            var settings = Load<Settings>(SettingsFile) ?? new Settings();
            var sources = api.Database.Sources.Select(s => s.Name).OrderBy(n => n).ToList();
            sources.Add(NoSource);

            PasswordBox box = null;
            StackPanel list = null;
            var xaml = @"<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"" Width=""420"">
              <TextBlock TextWrapping=""Wrap"" Foreground=""{DynamicResource TextBrush}""
                Text=""GitHub token (fine-grained, Zokutech repository only, Contents: Read and write). Leave empty to keep the saved one.""/>
              <PasswordBox x:Name=""token"" Margin=""0,6,0,12""/>
              <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Include games from these sources:""/>
              <ScrollViewer MaxHeight=""260"" VerticalScrollBarVisibility=""Auto"" Margin=""0,6,0,12"">
                <StackPanel x:Name=""sources""/>
              </ScrollViewer>
              <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"">
                <Button x:Name=""btnOk"" Content=""Save and update now"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
                <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
              </StackPanel>
            </StackPanel>";

            var result = Util.ShowXamlDialog(api, ToolkitPlugin.Title, xaml, root =>
            {
                box = (PasswordBox)root.FindName("token");
                SavedHint.Add(box, !string.IsNullOrEmpty(settings.Token) && IsThisPlaynite(settings) ? SavedHint.Saved : SavedHint.NotSet);
                list = (StackPanel)root.FindName("sources");
                foreach (var name in sources)
                {
                    var check = new CheckBox { Content = name.Replace("_", "__"), Tag = name, Margin = new Thickness(0, 2, 0, 2), IsChecked = !Contains(settings.SkipSources, name) };
                    check.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                    list.Children.Add(check);
                }
            });
            if (result == null)
            {
                return;
            }

            var token = box.Password.Trim();
            if (token.Length > 0)
            {
                settings.Token = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
            }
            else if (!IsThisPlaynite(settings))
            {
                api.Dialogs.ShowMessage("Paste a GitHub token to turn the upload on for this Playnite.", ToolkitPlugin.Title);
                return;
            }

            settings.PlaynitePath = api.Paths.ConfigurationPath;
            settings.SkipSources = list.Children.Cast<CheckBox>().Where(c => c.IsChecked != true).Select(c => (string)c.Tag).ToList();
            Save(SettingsFile, settings);
            UpdateNow();
        }

        public void UpdateNow()
        {
            var settings = Ready();
            if (settings == null)
            {
                api.Dialogs.ShowMessage("Set up the owned games upload first.", ToolkitPlugin.Title);
                return;
            }

            var games = Snapshot(settings);
            string message = null;
            Exception error = null;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                try
                {
                    progress.ProgressMaxValue = games.Count;
                    message = Sync(settings, games, true, progress.CancelToken, (done, name) =>
                    {
                        progress.CurrentProgressValue = done;
                        progress.Text = "Looking up on Steam: " + name;
                    });
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            }, new GlobalProgressOptions("Updating owned games list...", true) { IsIndeterminate = false });

            if (error != null)
            {
                throw error;
            }

            Toast.Show(api, message);
        }

        public void ShowUnmatched()
        {
            if (!File.Exists(UnmatchedFile))
            {
                api.Dialogs.ShowMessage("No report yet. Run \"Update Owned Games List Now\" first.", ToolkitPlugin.Title);
                return;
            }

            // our own window: Playnite's message box grows off the screen with a long list
            var panel = new System.Windows.Controls.DockPanel { Margin = new System.Windows.Thickness(16) };
            var note = new System.Windows.Controls.TextBlock
            {
                Text = "Games with no exact Steam match (their Playnite name is still in the list).\n" +
                    "To fix one, add its Steam store page to the game's Links, then update again.",
                TextWrapping = System.Windows.TextWrapping.Wrap,
                Margin = new System.Windows.Thickness(0, 0, 0, 10)
            };
            note.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextBrush");
            System.Windows.Controls.DockPanel.SetDock(note, System.Windows.Controls.Dock.Top);
            panel.Children.Add(note);

            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var close = new System.Windows.Controls.Button
            {
                Content = "Close",
                IsCancel = true,
                Padding = new System.Windows.Thickness(15, 5, 15, 5),
                Margin = new System.Windows.Thickness(0, 12, 0, 0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            };
            close.Click += delegate { window.Close(); };
            System.Windows.Controls.DockPanel.SetDock(close, System.Windows.Controls.Dock.Bottom);
            panel.Children.Add(close);

            // fills the middle and scrolls; the text can be selected and copied
            panel.Children.Add(new System.Windows.Controls.TextBox
            {
                Text = Util.ReadText(UnmatchedFile),
                IsReadOnly = true,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto
            });

            window.Title = ToolkitPlugin.Title;
            window.Content = panel;
            window.Width = 600;
            window.Height = 600;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner;
            window.ShowDialog();
        }

        // ================================================================ automatic runs

        /// <summary>Called on Playnite start and after library updates.</summary>
        public void SyncInBackground()
        {
            if (Enabled != null && !Enabled())
            {
                return;
            }

            var settings = Ready();
            if (settings == null)
            {
                return;
            }

            var games = Snapshot(settings);
            Task.Run(() =>
            {
                try
                {
                    Sync(settings, games, true, closing.Token, null);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: owned games upload failed");
                    api.Notifications.Add(new NotificationMessage("toolkit-owned-games",
                        "Playnite Toolkit: owned games upload failed. " + ex.Message, NotificationType.Error));
                }
            });
        }

        /// <summary>On shutdown: no Steam lookups, just upload what is already known.</summary>
        public void SyncOnExit()
        {
            closing.Cancel();
            if (Enabled != null && !Enabled())
            {
                return;
            }

            var settings = Ready();
            if (settings == null)
            {
                return;
            }

            var games = Snapshot(settings);
            try
            {
                Task.Run(() => Sync(settings, games, false, CancellationToken.None, null)).Wait(8000);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: owned games upload on exit failed");
            }
        }

        // ================================================================ work

        private Settings Ready()
        {
            try
            {
                var s = Load<Settings>(SettingsFile);
                return s != null && IsThisPlaynite(s) ? s : null;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read owned games settings");
                return null;
            }
        }

        private bool IsThisPlaynite(Settings s)
        {
            return !string.IsNullOrEmpty(s.Token) &&
                string.Equals(s.PlaynitePath, api.Paths.ConfigurationPath, StringComparison.OrdinalIgnoreCase) &&
                Decrypt(s.Token) != null;
        }

        private static string Decrypt(string value)
        {
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception)
            {
                return null; // copied from another PC or Windows account
            }
        }

        private static bool Contains(List<string> list, string value)
        {
            return list.Any(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase));
        }

        private List<Entry> Snapshot(Settings settings)
        {
            var entries = new List<Entry>();
            foreach (var game in api.Database.Games.ToList())
            {
                var source = game.Source == null ? NoSource : game.Source.Name;
                if (Contains(settings.SkipSources, source) || string.IsNullOrWhiteSpace(game.Name))
                {
                    continue;
                }

                var entry = new Entry { Name = game.Name.Trim(), Source = game.Source == null ? "" : source, GameId = game.GameId ?? "" };
                if (game.Links != null)
                {
                    foreach (var link in game.Links.ToList())
                    {
                        var m = Regex.Match(link.Url ?? "", @"(?:store\.steampowered\.com|steamcommunity\.com)/app/(\d+)", RegexOptions.IgnoreCase);
                        int id;
                        if (m.Success && int.TryParse(m.Groups[1].Value, out id))
                        {
                            entry.LinkedApps.Add(id);
                        }
                    }
                }

                entries.Add(entry);
            }

            return entries;
        }

        private string Sync(Settings settings, List<Entry> games, bool lookUp, CancellationToken cancel, Action<int, string> report)
        {
            try
            {
                var message = SyncCore(settings, games, lookUp, cancel, report);
                RecordStatus(games.Count, null);
                return message;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                RecordStatus(games.Count, ex.Message);
                throw;
            }
        }

        private string SyncCore(Settings settings, List<Entry> games, bool lookUp, CancellationToken cancel, Action<int, string> report)
        {
            // one run at a time; a later run waits and then uploads only if something changed
            while (!Monitor.TryEnter(gate, 200))
            {
                cancel.ThrowIfCancellationRequested();
            }

            try
            {
                var cache = Load<Dictionary<string, SteamMatch>>(CacheFile) ?? new Dictionary<string, SteamMatch>();
                var stopped = false;
                if (lookUp)
                {
                    stopped = !LookUp(games, cache, cancel, report);
                }

                var rows = new SortedSet<string>(StringComparer.Ordinal);
                var unmatched = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var game in games)
                {
                    rows.Add(Row(game.Name, game.Source, game.GameId));
                    if (game.LinkedApps.Count > 0)
                    {
                        foreach (var id in game.LinkedApps)
                        {
                            rows.Add(Row(game.Name, "Steam", id.ToString(CultureInfo.InvariantCulture)));
                        }

                        continue;
                    }

                    SteamMatch match;
                    if (cache.TryGetValue(Key(game.Name), out match) && match.AppId > 0)
                    {
                        rows.Add(Row(match.SteamName, "Steam", match.AppId.ToString(CultureInfo.InvariantCulture)));
                    }
                    else
                    {
                        unmatched.Add(game.Name);
                    }
                }

                Directory.CreateDirectory(dataDir);
                Util.WriteText(UnmatchedFile, string.Join(Environment.NewLine, unmatched.ToArray()));

                if (games.Count == 0)
                {
                    return "No games found for the chosen sources, so nothing was uploaded.";
                }

                var uploaded = Upload(Decrypt(settings.Token), "Name,Source,GameId\n" + string.Join("\n", rows.ToArray()) + "\n", games.Count);
                return (uploaded ? "List uploaded: " : "List already up to date: ") + games.Count + " games, " +
                    unmatched.Count + " without a Steam match." +
                    (stopped ? "\nSteam stopped answering, so the remaining lookups will be tried next time." : "");
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        /// <summary>Looks up only names not already in the cache. Returns false if Steam stopped answering.</summary>
        private bool LookUp(List<Entry> games, Dictionary<string, SteamMatch> cache, CancellationToken cancel, Action<int, string> report)
        {
            var done = 0;
            var unsaved = 0;
            try
            {
                foreach (var game in games)
                {
                    cancel.ThrowIfCancellationRequested();
                    done++;
                    var key = Key(game.Name);
                    SteamMatch old;
                    if (key.Length == 0 || game.LinkedApps.Count > 0 ||
                        (cache.TryGetValue(key, out old) && (old.AppId > 0 || (DateTime.UtcNow - old.Checked).TotalDays < RetryUnmatchedDays)))
                    {
                        continue;
                    }

                    if (report != null)
                    {
                        report(done, game.Name);
                    }

                    try
                    {
                        cache[key] = Search(game.Name, key);
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "Playnite Toolkit: Steam lookup failed for " + game.Name);
                        return false;
                    }

                    if (++unsaved >= 20)
                    {
                        Save(CacheFile, cache);
                        unsaved = 0;
                    }

                    cancel.WaitHandle.WaitOne(LookupDelayMs);
                }
            }
            catch (OperationCanceledException)
            {
                if (closing.IsCancellationRequested)
                {
                    throw;
                }
                // "Cancel" in the progress window: upload what we have
            }
            finally
            {
                if (unsaved > 0)
                {
                    Save(CacheFile, cache);
                }
            }

            return true;
        }

        private static SteamMatch Search(string name, string key)
        {
            var term = Regex.Replace(Regex.Replace(name, "[™®©℠]", ""), @"[:\-–—_]+", " ");
            var url = "https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(term);
            using (var response = http.GetAsync(url).Result)
            {
                response.EnsureSuccessStatusCode();
                var json = JObject.Parse(response.Content.ReadAsStringAsync().Result);
                foreach (var item in Util.Items(json["items"]))
                {
                    var steamName = Util.Str(item, "name");
                    int id;
                    if (Util.Str(item, "type") == "app" && int.TryParse(Util.Str(item, "id"), out id) && Key(steamName) == key)
                    {
                        return new SteamMatch { AppId = id, SteamName = steamName, Checked = DateTime.UtcNow };
                    }
                }
            }

            return new SteamMatch { Checked = DateTime.UtcNow };
        }

        /// <summary>
        /// Comparison key: ignores case, accents, punctuation, ™®, the word "the", and II vs 2.
        /// Anything else (e.g. "Remastered") must match, so a different game is never marked as owned.
        /// </summary>
        private static string Key(string name)
        {
            var text = Regex.Replace(Util.LookupName(name), "[™®©℠]", "").Normalize(NormalizationForm.FormKD).ToLowerInvariant().Replace("&", " and ");
            text = Regex.Replace(text, @"\p{Mn}", "").Replace("'", "").Replace("’", "");
            var roman = new[] { "ii", "iii", "iv", "vi", "vii", "viii", "ix", "xi", "xii", "xiii", "xiv", "xv" };
            var number = new[] { "2", "3", "4", "6", "7", "8", "9", "11", "12", "13", "14", "15" };
            var key = new StringBuilder();
            foreach (System.Text.RegularExpressions.Match word in Regex.Matches(text, @"[\p{L}\p{N}]+"))
            {
                if (word.Value == "the")
                {
                    continue;
                }

                var i = Array.IndexOf(roman, word.Value);
                key.Append(i < 0 ? word.Value : number[i]);
            }

            return key.ToString();
        }

        private static string Row(params string[] cells)
        {
            return string.Join(",", cells.Select(c =>
            {
                c = Regex.Replace(c ?? "", @"[\r\n]+", " ");
                return c.IndexOfAny(new[] { ',', ';', '"' }) < 0 ? c : "\"" + c.Replace("\"", "\"\"") + "\"";
            }).ToArray());
        }

        /// <summary>Creates or replaces the file through GitHub's contents API; false if it was already identical.</summary>
        private static bool Upload(string token, string text, int count)
        {
            string sha = null;
            using (var response = Send(HttpMethod.Get, ListUrl + "?ref=" + Branch, token, null))
            {
                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    Check(response);
                    var json = JObject.Parse(response.Content.ReadAsStringAsync().Result);
                    sha = Util.Str(json, "sha");
                    var encoded = (Util.Str(json, "content") ?? "").Replace("\n", "");
                    // files over 1 MB come back without content; they are then simply uploaded again
                    if (encoded.Length > 0 && Encoding.UTF8.GetString(Convert.FromBase64String(encoded)) == text)
                    {
                        return false;
                    }
                }
            }

            var body = new JObject();
            body["message"] = "Update owned games (" + count + ")";
            body["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            body["branch"] = Branch;
            if (sha != null)
            {
                body["sha"] = sha;
            }

            using (var response = Send(HttpMethod.Put, ListUrl, token, body.ToString()))
            {
                Check(response);
            }

            return true;
        }

        private static HttpResponseMessage Send(HttpMethod method, string url, string token, string body)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            if (body != null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }

            return http.SendAsync(request).Result;
        }

        private static void Check(HttpResponseMessage response)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var code = (int)response.StatusCode;
            var hint = code == 401 ? " The token is wrong or has expired."
                : code == 403 || code == 404 ? " Check that the token covers the Zokutech repository with Contents: Read and write."
                : "";
            throw new Exception("GitHub returned " + code + "." + hint);
        }

        private static T Load<T>(string path) where T : class
        {
            // Replace (not append to) default lists when reading
            var options = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };
            return File.Exists(path) ? JsonConvert.DeserializeObject<T>(Util.ReadText(path), options) : null;
        }

        private void Save(string path, object value)
        {
            Directory.CreateDirectory(dataDir);
            Util.WriteText(path, JsonConvert.SerializeObject(value, Formatting.Indented));
        }
    }
}
