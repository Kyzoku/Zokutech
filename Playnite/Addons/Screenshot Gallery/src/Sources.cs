using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Playnite.SDK.Models;

namespace ScreenshotGallery
{
    internal class SourceContext
    {
        public Game Game { get; set; }
        public GameOverride Override { get; set; }
        public GallerySettings Settings { get; set; }
        public CancellationToken Token { get; set; }

        /// <summary>Expands Playnite variables such as {PlayniteDir} in a path.</summary>
        public Func<Game, string, string> ExpandVariables { get; set; }

        /// <summary>Filled in by the Steam source when it finds an app id (also used by local folder templates).</summary>
        public string SteamAppId { get; set; }

        /// <summary>What each source did, for "Lookup details".</summary>
        public List<string> Log { get; private set; }

        public SourceContext()
        {
            Log = new List<string>();
        }

        public void Note(string line)
        {
            lock (Log)
            {
                Log.Add(line);
            }
        }

        public static string Names(IEnumerable<string> names)
        {
            var list = names.Where(n => !string.IsNullOrEmpty(n)).Take(5).Select(n => "\"" + n + "\"").ToList();
            return list.Count == 0 ? "nothing" : string.Join(", ", list);
        }

        /// <summary>The game's release year in Playnite, used to tell same-name games apart (null = unknown).</summary>
        public int? GameYear
        {
            get
            {
                if (Override != null && Override.IgnoreYear)
                {
                    return null;
                }

                return Game.ReleaseDate.HasValue && Game.ReleaseDate.Value.Year > 1900 ? Game.ReleaseDate.Value.Year : (int?)null;
            }
        }

        public string SearchName
        {
            get
            {
                if (Override != null && !string.IsNullOrWhiteSpace(Override.SearchName))
                {
                    return Override.SearchName.Trim();
                }

                return Game.Name;
            }
        }
    }

    internal interface IShotSource
    {
        string Key { get; }
        string Name { get; }
        Task<List<Shot>> GetAsync(SourceContext ctx);
    }

    internal static class KnownIds
    {
        public static readonly Guid SteamLibrary = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        public static readonly Guid GogLibrary = Guid.Parse("aebe8b7c-6dc3-4a66-af31-e7375c6b5e9e");
        public static readonly Guid GogOssLibrary = Guid.Parse("03689811-3f33-4dfb-a121-2ee168fb9a5c");

        /// <summary>Steam app id without touching the web: manual override, Steam library id, or a Steam/SteamDB link.</summary>
        public static string SteamAppIdOffline(Game game, GameOverride ov)
        {
            string from;
            return SteamAppIdOffline(game, ov, out from);
        }

        public static string SteamAppIdOffline(Game game, GameOverride ov, out string from)
        {
            from = null;
            if (ov != null && Net.IsAllDigits(ov.SteamAppId))
            {
                from = "manual ID";
                return ov.SteamAppId;
            }

            if (game.PluginId == SteamLibrary && Net.IsAllDigits(game.GameId))
            {
                from = "Steam library";
                return game.GameId;
            }

            if (game.Links != null)
            {
                foreach (var link in game.Links)
                {
                    if (link == null)
                    {
                        continue;
                    }

                    var id = Net.FirstMatch(link.Url, @"store\.steampowered\.com/app/(\d+)") ??
                             Net.FirstMatch(link.Url, @"steamcommunity\.com/app/(\d+)") ??
                             Net.FirstMatch(link.Url, @"steamdb\.info/app/(\d+)");
                    if (id != null)
                    {
                        from = "link \"" + link.Name + "\"";
                        return id;
                    }
                }
            }

            return null;
        }

        public static string GogIdOffline(Game game, GameOverride ov)
        {
            string from;
            return GogIdOffline(game, ov, out from);
        }

        public static string GogIdOffline(Game game, GameOverride ov, out string from)
        {
            from = null;
            if (ov != null && Net.IsAllDigits(ov.GogId))
            {
                from = "manual ID";
                return ov.GogId;
            }

            if ((game.PluginId == GogLibrary || game.PluginId == GogOssLibrary) && Net.IsAllDigits(game.GameId))
            {
                from = "GOG library";
                return game.GameId;
            }

            if (game.Links != null)
            {
                foreach (var link in game.Links)
                {
                    if (link == null)
                    {
                        continue;
                    }

                    var id = Net.FirstMatch(link.Url, @"gogdb\.org/product/(\d+)");
                    if (id != null)
                    {
                        from = "link \"" + link.Name + "\"";
                        return id;
                    }
                }
            }

            return null;
        }
    }

    // ------------------------------------------------------------------ Steam

    internal class SteamSource : IShotSource
    {
        public string Key { get { return "steam"; } }
        public string Name { get { return "Steam"; } }

        public async Task<List<Shot>> GetAsync(SourceContext ctx)
        {
            var result = new List<Shot>();
            string from;
            var appId = KnownIds.SteamAppIdOffline(ctx.Game, ctx.Override, out from);

            if (appId == null && ctx.Settings.SteamNameSearch)
            {
                appId = await SearchAsync(ctx, ctx.SearchName).ConfigureAwait(false);
                from = "store search";
            }

            if (appId == null)
            {
                if (!ctx.Settings.SteamNameSearch)
                {
                    ctx.Note("Steam: no Steam ID (not a Steam game, no Steam link, and name search is off)");
                }

                return result;
            }

            ctx.SteamAppId = appId;

            var json = await Net.GetJsonAsync(
                "https://store.steampowered.com/api/appdetails?l=english&appids=" + appId, ctx.Token).ConfigureAwait(false);
            if (json == null)
            {
                ctx.Note("Steam: app " + appId + " (" + from + "): the store returned nothing");
                return result;
            }

            var entry = json[appId];
            if (entry == null || entry["success"] == null || !entry["success"].Value<bool>())
            {
                ctx.Note("Steam: app " + appId + " (" + from + ") isn't on the store page (removed, region-locked or a wrong ID)");
                return result;
            }

            var data = entry["data"];
            if (from == "store search" && data != null && data["release_date"] != null)
            {
                var steamYear = Net.YearFrom(Net.Str(data["release_date"], "date"));
                if (!Net.YearsAgree(ctx.GameYear, steamYear))
                {
                    ctx.Note("Steam: store search matched app " + appId + " \"" + Net.Str(data, "name") + "\" (" + steamYear +
                             "), but this game is from " + ctx.GameYear + " - skipped as a different game");
                    return result;
                }
            }

            var shots = data == null ? null : data["screenshots"] as JArray;
            if (shots == null)
            {
                ctx.Note("Steam: app " + appId + " (" + from + ") has no screenshots");
                return result;
            }

            foreach (var s in shots)
            {
                var full = Net.Str(s, "path_full");
                if (!string.IsNullOrEmpty(full))
                {
                    result.Add(new Shot(Name, full, Net.Str(s, "path_thumbnail")));
                }
            }

            ctx.Note("Steam: app " + appId + " (" + from + "): " + result.Count + " screenshots");
            return result;
        }

        private static async Task<string> SearchAsync(SourceContext ctx, string name)
        {
            var ct = ctx.Token;
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var json = await Net.GetJsonAsync(
                "https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Net.Encode(name), ct).ConfigureAwait(false);
            var items = json == null ? null : json["items"] as JArray;
            if (items == null || items.Count == 0)
            {
                ctx.Note("Steam: store search for \"" + name + "\" found nothing");
                return null;
            }

            foreach (var item in items)
            {
                var type = Net.Str(item, "type");
                if (type != null && type != "app")
                {
                    continue;
                }

                if (Net.NamesMatch(Net.Str(item, "name"), name))
                {
                    return Net.Str(item, "id");
                }
            }

            ctx.Note("Steam: store search for \"" + name + "\" had no exact match (found " +
                     SourceContext.Names(items.Select(i => Net.Str(i, "name"))) + ")");
            return null;
        }
    }

    // ------------------------------------------------------------------ GOG

    internal class GogSource : IShotSource
    {
        public string Key { get { return "gog"; } }
        public string Name { get { return "GOG"; } }

        public async Task<List<Shot>> GetAsync(SourceContext ctx)
        {
            var result = new List<Shot>();
            string from;
            var id = KnownIds.GogIdOffline(ctx.Game, ctx.Override, out from);
            if (id == null)
            {
                id = await SearchAsync(ctx, ctx.SearchName).ConfigureAwait(false);
                from = "catalog search";
            }

            if (id == null)
            {
                return result;
            }

            var json = await Net.GetJsonAsync("https://api.gog.com/products/" + id + "?expand=screenshots", ctx.Token).ConfigureAwait(false);
            var shots = json == null ? null : json["screenshots"] as JArray;
            if (shots == null)
            {
                ctx.Note("GOG: product " + id + " (" + from + ") has no screenshots or wasn't found");
                return result;
            }

            foreach (var s in shots)
            {
                string full = null;
                string thumb = null;
                var formatted = s["formatted_images"] as JArray;
                if (formatted != null)
                {
                    foreach (var f in formatted)
                    {
                        var fname = Net.Str(f, "formatter_name");
                        if (fname == "ggvgl_2x" || (fname == "ggvgl" && full == null))
                        {
                            full = Net.Str(f, "image_url");
                        }
                        else if (fname == "ggvgm")
                        {
                            thumb = Net.Str(f, "image_url");
                        }
                    }
                }

                var template = Net.Str(s, "formatter_template_url");
                if (full == null && !string.IsNullOrEmpty(template))
                {
                    full = template.Replace("{formatter}", "ggvgl_2x");
                }

                if (thumb == null && !string.IsNullOrEmpty(template))
                {
                    thumb = template.Replace("{formatter}", "ggvgm");
                }

                if (!string.IsNullOrEmpty(full))
                {
                    if (full.StartsWith("//"))
                    {
                        full = "https:" + full;
                    }

                    if (thumb != null && thumb.StartsWith("//"))
                    {
                        thumb = "https:" + thumb;
                    }

                    result.Add(new Shot(Name, full, thumb));
                }
            }

            ctx.Note("GOG: product " + id + " (" + from + "): " + result.Count + " screenshots");
            return result;
        }

        private static async Task<string> SearchAsync(SourceContext ctx, string name)
        {
            var ct = ctx.Token;
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var url = "https://catalog.gog.com/v1/catalog?limit=20&locale=en-US&order=desc:score&page=1&productType=in:game,pack&query=like:" +
                      Net.Encode(name);
            var json = await Net.GetJsonAsync(url, ct).ConfigureAwait(false);
            var products = json == null ? null : json["products"] as JArray;
            if (products == null || products.Count == 0)
            {
                ctx.Note("GOG: catalog search for \"" + name + "\" found nothing (probably not sold on GOG)");
                return null;
            }

            string wrongYear = null;
            foreach (var p in products)
            {
                if (Net.NamesMatch(Net.Str(p, "title"), name))
                {
                    var y = Net.YearFrom(Net.Str(p, "releaseDate"));
                    if (Net.YearsAgree(ctx.GameYear, y))
                    {
                        return Net.Str(p, "id");
                    }

                    wrongYear = "\"" + Net.Str(p, "title") + "\" (" + y + ")";
                }
            }

            if (wrongYear != null)
            {
                ctx.Note("GOG: found " + wrongYear + ", but this game is from " + ctx.GameYear + " - skipped as a different game");
                return null;
            }

            ctx.Note("GOG: catalog search for \"" + name + "\" had no exact match (found " +
                     SourceContext.Names(products.Select(p => Net.Str(p, "title"))) + ")");
            return null;
        }
    }

    // ------------------------------------------------------------------ IGDB (needs a free Twitch developer app)

    internal class IgdbSource : IShotSource
    {
        private static string token;
        private static DateTime tokenExpires = DateTime.MinValue;
        private static string tokenFor;

        public string Key { get { return "igdb"; } }
        public string Name { get { return "IGDB"; } }

        public async Task<List<Shot>> GetAsync(SourceContext ctx)
        {
            var result = new List<Shot>();
            var s = ctx.Settings;
            if (string.IsNullOrWhiteSpace(s.IgdbClientId) || string.IsNullOrWhiteSpace(s.IgdbClientSecret))
            {
                ctx.Note("IGDB: skipped (no Twitch client ID or secret in settings)");
                return result;
            }

            var tok = await GetTokenAsync(s.IgdbClientId.Trim(), s.IgdbClientSecret.Trim(), ctx.Token).ConfigureAwait(false);
            if (tok == null)
            {
                ctx.Note("IGDB: Twitch refused the client ID/secret (check them in settings, no spaces)");
                return result;
            }

            var name = ctx.SearchName ?? string.Empty;
            var body = "search \"" + name.Replace("\\", " ").Replace("\"", " ") + "\"; fields name,first_release_date,screenshots.image_id; limit 25;";
            var headers = new Dictionary<string, string>();
            headers.Add("Client-ID", s.IgdbClientId.Trim());
            headers.Add("Authorization", "Bearer " + tok);

            var json = await Net.PostJsonAsync("https://api.igdb.com/v4/games", body, "text/plain", headers, ctx.Token).ConfigureAwait(false);
            var games = json as JArray;
            if (games == null)
            {
                ctx.Note("IGDB: the search for \"" + name + "\" was refused (the client ID may not match the secret)");
                return result;
            }

            JToken match = null;
            string wrongYear = null;
            foreach (var g in games)
            {
                if (Net.NamesMatch(Net.Str(g, "name"), name) && g["screenshots"] is JArray)
                {
                    var y = IgdbYear(g);
                    if (!Net.YearsAgree(ctx.GameYear, y))
                    {
                        wrongYear = "\"" + Net.Str(g, "name") + "\" (" + y + ")";
                        continue;
                    }

                    match = g;
                    break;
                }
            }

            if (match == null && wrongYear != null)
            {
                ctx.Note("IGDB: found " + wrongYear + ", but this game is from " + ctx.GameYear + " - skipped as a different game");
                return result;
            }

            if (match == null)
            {
                ctx.Note("IGDB: no exact match with screenshots for \"" + name + "\" (found " +
                         SourceContext.Names(games.Select(g => Net.Str(g, "name"))) + ")");
                return result;
            }

            foreach (var sc in (JArray)match["screenshots"])
            {
                var imageId = Net.Str(sc, "image_id");
                if (!string.IsNullOrEmpty(imageId))
                {
                    result.Add(new Shot(Name,
                        "https://images.igdb.com/igdb/image/upload/t_1080p/" + imageId + ".jpg",
                        "https://images.igdb.com/igdb/image/upload/t_screenshot_med/" + imageId + ".jpg"));
                }
            }

            ctx.Note("IGDB: \"" + Net.Str(match, "name") + "\": " + result.Count + " screenshots");
            return result;
        }

        private static int? IgdbYear(JToken g)
        {
            long secs;
            var raw = Net.Str(g, "first_release_date");
            if (raw == null || !long.TryParse(raw, out secs))
            {
                return null;
            }

            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secs).Year;
        }

        private static async Task<string> GetTokenAsync(string clientId, string secret, CancellationToken ct)
        {
            var key = clientId + "|" + secret;
            if (token != null && tokenFor == key && DateTime.UtcNow < tokenExpires)
            {
                return token;
            }

            var url = "https://id.twitch.tv/oauth2/token?client_id=" + Net.Encode(clientId) +
                      "&client_secret=" + Net.Encode(secret) + "&grant_type=client_credentials";
            var json = await Net.PostJsonAsync(url, string.Empty, "application/x-www-form-urlencoded", null, ct).ConfigureAwait(false);
            var t = Net.Str(json, "access_token");
            if (t == null)
            {
                return null;
            }

            int seconds;
            if (!int.TryParse(Net.Str(json, "expires_in"), out seconds))
            {
                seconds = 3600;
            }
            token = t;
            tokenFor = key;
            tokenExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, seconds - 300));
            return token;
        }
    }

    // ------------------------------------------------------------------ RAWG (needs a free API key)

    internal class RawgSource : IShotSource
    {
        public string Key { get { return "rawg"; } }
        public string Name { get { return "RAWG"; } }

        public async Task<List<Shot>> GetAsync(SourceContext ctx)
        {
            var result = new List<Shot>();
            var key = ctx.Settings.RawgApiKey;
            if (string.IsNullOrWhiteSpace(key))
            {
                ctx.Note("RAWG: skipped (no API key in settings)");
                return result;
            }

            key = Net.Encode(key.Trim());
            var name = ctx.SearchName;
            var search = await Net.GetJsonAsync("https://api.rawg.io/api/games?page_size=10&key=" + key +
                                                "&search=" + Net.Encode(name), ctx.Token).ConfigureAwait(false);
            var results = search == null ? null : search["results"] as JArray;
            if (results == null)
            {
                ctx.Note("RAWG: the search was refused (check the API key)");
                return result;
            }

            string slug = null;
            string wrongYear = null;
            foreach (var r in results)
            {
                if (Net.NamesMatch(Net.Str(r, "name"), name))
                {
                    var y = Net.YearFrom(Net.Str(r, "released"));
                    if (!Net.YearsAgree(ctx.GameYear, y))
                    {
                        wrongYear = "\"" + Net.Str(r, "name") + "\" (" + y + ")";
                        continue;
                    }

                    slug = Net.Str(r, "slug") ?? Net.Str(r, "id");
                    break;
                }
            }

            if (slug == null && wrongYear != null)
            {
                ctx.Note("RAWG: found " + wrongYear + ", but this game is from " + ctx.GameYear + " - skipped as a different game");
                return result;
            }

            if (slug == null)
            {
                ctx.Note("RAWG: no exact match for \"" + name + "\" (found " +
                         SourceContext.Names(results.Select(r => Net.Str(r, "name"))) + ")");
                return result;
            }

            var shotsJson = await Net.GetJsonAsync("https://api.rawg.io/api/games/" + Net.Encode(slug) +
                                                   "/screenshots?page_size=40&key=" + key, ctx.Token).ConfigureAwait(false);
            var shots = shotsJson == null ? null : shotsJson["results"] as JArray;
            if (shots == null)
            {
                return result;
            }

            foreach (var s in shots)
            {
                var full = Net.Str(s, "image");
                if (string.IsNullOrEmpty(full))
                {
                    continue;
                }

                var thumb = full.Contains("/media/") ? full.Replace("/media/", "/media/resize/640/-/") : full;
                result.Add(new Shot(Name, full, thumb));
            }

            ctx.Note("RAWG: \"" + slug + "\": " + result.Count + " screenshots");
            return result;
        }
    }

    // ------------------------------------------------------------------ Local folders

    internal class LocalSource : IShotSource
    {
        private static readonly string[] extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };

        public string Key { get { return "local"; } }
        public string Name { get { return "Local folder"; } }

        public Task<List<Shot>> GetAsync(SourceContext ctx)
        {
            var result = new List<Shot>();
            var templates = ctx.Settings.LocalFolders;
            if (string.IsNullOrWhiteSpace(templates))
            {
                ctx.Note("Local folders: none set up in settings");
                return Task.FromResult(result);
            }

            var steamId = ctx.SteamAppId ?? KnownIds.SteamAppIdOffline(ctx.Game, ctx.Override);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in templates.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                {
                    continue;
                }

                var installDir = ctx.Game.InstallDirectory;
                if (!string.IsNullOrEmpty(installDir) && ctx.ExpandVariables != null)
                {
                    try
                    {
                        installDir = ctx.ExpandVariables(ctx.Game, installDir);
                    }
                    catch
                    {
                    }
                }

                var folder = Expand(line, ctx.Game, installDir, ctx.SearchName, steamId);
                if (folder == null)
                {
                    ctx.Note("Local folders: skipped \"" + line + "\" (this game has no value for one of its {variables})");
                    continue;
                }

                try
                {
                    if (!Directory.Exists(folder))
                    {
                        ctx.Note("Local folders: " + folder + " doesn't exist");
                        continue;
                    }

                    var before = result.Count;

                    var option = ctx.Settings.LocalSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                    var files = Directory.GetFiles(folder, "*", option)
                        .Where(x => extensions.Contains(Path.GetExtension(x).ToLowerInvariant()))
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
                    foreach (var file in files)
                    {
                        if (seen.Add(file))
                        {
                            result.Add(new Shot(Name, file, file));
                        }
                    }

                    ctx.Note("Local folders: " + folder + ": " + (result.Count - before) + " images");
                }
                catch (Exception ex)
                {
                    ctx.Note("Local folders: couldn't read " + folder + " (" + ex.Message + ")");
                }
            }

            return Task.FromResult(result);
        }

        private static string Expand(string template, Game game, string installDir, string name, string steamId)
        {
            var safeName = name ?? string.Empty;
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                safeName = safeName.Replace(c.ToString(), string.Empty);
            }

            safeName = safeName.Trim();

            var vars = new Dictionary<string, string>
            {
                { "{Name}", safeName },
                { "{InstallDir}", installDir },
                { "{SteamAppId}", steamId },
                { "{GameId}", game.Id.ToString() }
            };

            var s = template;
            foreach (var v in vars)
            {
                if (s.IndexOf(v.Key, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(v.Value))
                {
                    return null;
                }

                s = ReplaceIgnoreCase(s, v.Key, v.Value);
            }

            s = Environment.ExpandEnvironmentVariables(s);
            return s;
        }

        private static string ReplaceIgnoreCase(string s, string find, string with)
        {
            var i = s.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            while (i >= 0)
            {
                s = s.Substring(0, i) + with + s.Substring(i + find.Length);
                i = s.IndexOf(find, i + with.Length, StringComparison.OrdinalIgnoreCase);
            }

            return s;
        }
    }
}
