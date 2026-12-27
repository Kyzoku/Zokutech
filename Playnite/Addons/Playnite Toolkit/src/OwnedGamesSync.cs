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
    internal partial class OwnedGamesSync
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
        private static DateTime? lastExpiry;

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
            public DateTime? TokenExpires { get; set; }
            public DateTime? ExpiryWarned { get; set; }
            public DateTime? ChangedAt { get; set; }
            public List<string> Added { get; set; }
            public List<string> Removed { get; set; }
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
                if (lastExpiry.HasValue)
                {
                    status.TokenExpires = lastExpiry;
                }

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
                status.Unmatched = Unmatched().Count;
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

        public void UpdateNow()
        {
            var settings = Ready();
            if (settings == null)
            {
                Dlg.Say(api, "Not Set Up", "Set up the owned games upload first.");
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
                Dlg.Say(api, "Upload Failed", Friendly(error));
                return;
            }

            api.Notifications.Remove("toolkit-owned-games");
            Toast.Show(api, message);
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
                var failedBefore = false;
                try
                {
                    var before = Load<OwnedStatus>(StatusFile);
                    failedBefore = before != null && before.Error != null;
                    using (ActivityLog.Auto())
                    {
                        Sync(settings, games, true, closing.Token, null);
                    }

                    api.Notifications.Remove("toolkit-owned-games");
                    WarnIfExpiring();
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: owned games upload failed");
                    if (!failedBefore) // one notification, not one per retry
                    {
                        api.Notifications.Add(new NotificationMessage("toolkit-owned-games",
                            "Playnite Toolkit: owned games upload failed. " + Friendly(ex), NotificationType.Error));
                    }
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
                Task.Run(() =>
                {
                    using (ActivityLog.Auto())
                    {
                        Sync(settings, games, false, CancellationToken.None, null);
                    }
                }).Wait(5000);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: owned games upload on exit failed");
            }
        }

        private void WarnIfExpiring()
        {
            var status = Load<OwnedStatus>(StatusFile);
            var warning = ExpiryWarning(status);
            if (warning == null || (status.ExpiryWarned.HasValue && status.ExpiryWarned.Value.Date == DateTime.Today))
            {
                return;
            }

            status.ExpiryWarned = DateTime.Now;
            Save(StatusFile, status);
            api.Notifications.Add(new NotificationMessage("toolkit-owned-token",
                "Playnite Toolkit: GitHub " + warning.ToLowerInvariant() + " Paste a new one under Owned Games > Set Up.", NotificationType.Info));
        }

        /// <summary>When GitHub says the token runs out (it sends this with every answer for tokens that expire).</summary>
        private static DateTime? Expiry(HttpResponseMessage response)
        {
            IEnumerable<string> values;
            if (!response.Headers.TryGetValues("github-authentication-token-expiration", out values))
            {
                return null;
            }

            var text = (values.FirstOrDefault() ?? "").Replace(" UTC", " +00:00");
            DateTimeOffset when;
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when)
                ? when.LocalDateTime : (DateTime?)null;
        }

        private static string Friendly(Exception ex)
        {
            var inner = ex.GetBaseException();
            if (inner is HttpRequestException || inner is WebException)
            {
                return "Couldn't reach the server. Check your network.";
            }

            if (inner is OperationCanceledException)
            {
                return "The server took too long to answer.";
            }

            return inner.Message;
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

        private static string Protect(string token)
        {
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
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
                ActivityLog.Settled("upload", "Owned Games");
                return message;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                RecordStatus(games.Count, Friendly(ex));
                ActivityLog.Problem(ActivityLog.Backups, "upload", null, "Owned Games", "Upload failed: " + Friendly(ex));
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
                var choices = Choices();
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

                    Choice choice;
                    if (choices.TryGetValue(Key(game.Name), out choice))
                    {
                        if (choice.AppId > 0)
                        {
                            rows.Add(Row(choice.SteamName, "Steam", choice.AppId.ToString(CultureInfo.InvariantCulture)));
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
                RecordChanges(games);
                if (uploaded)
                {
                    ActivityLog.Add(ActivityLog.Backups, "upload", null, "Owned Games", "Uploaded, " + games.Count.ToString("N0") + " games");
                }

                return (uploaded ? "List uploaded: " : "List already up to date: ") + games.Count + " games, " +
                    unmatched.Count + " without a Steam match." +
                    (stopped ? "\nSteam stopped answering, so the remaining lookups will be tried next time." : "");
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        /// <summary>Remembers which games joined or left the list since the last upload.</summary>
        private void RecordChanges(List<Entry> games)
        {
            try
            {
                var file = Path.Combine(dataDir, "last-names.json");
                var names = games.Select(g => g.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
                var before = Load<List<string>>(file);
                if (before != null)
                {
                    var added = names.Except(before, StringComparer.OrdinalIgnoreCase).ToList();
                    var removed = before.Except(names, StringComparer.OrdinalIgnoreCase).ToList();
                    if (added.Count > 0 || removed.Count > 0)
                    {
                        var status = Load<OwnedStatus>(StatusFile) ?? new OwnedStatus();
                        status.Added = added;
                        status.Removed = removed;
                        status.ChangedAt = DateTime.Now;
                        Save(StatusFile, status);
                    }
                }

                Save(file, names);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't note what changed in the owned games list");
            }
        }

        /// <summary>Looks up only names not already in the cache. Returns false if Steam stopped answering.</summary>
        private bool LookUp(List<Entry> games, Dictionary<string, SteamMatch> cache, CancellationToken cancel, Action<int, string> report)
        {
            var done = 0;
            var unsaved = 0;
            var choices = Choices();
            try
            {
                foreach (var game in games)
                {
                    cancel.ThrowIfCancellationRequested();
                    done++;
                    var key = Key(game.Name);
                    SteamMatch old;
                    if (key.Length == 0 || game.LinkedApps.Count > 0 || choices.ContainsKey(key) ||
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
                lastExpiry = Expiry(response) ?? lastExpiry;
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
            IEnumerable<string> left;
            if (code == 429 || (code == 403 && response.Headers.TryGetValues("x-ratelimit-remaining", out left) && left.FirstOrDefault() == "0"))
            {
                throw new Exception("GitHub's rate limit was reached. It will work again within an hour.");
            }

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
