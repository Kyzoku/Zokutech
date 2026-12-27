using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    internal enum ImageSite
    {
        Steam,
        SteamGridDb,
        Igdb,
        Gog,
        Rawg,
        LaunchBox,
        Others, // GOG, IGDB, RAWG and LaunchBox together, one after the other
        SteamPlus // Steam's background and its screenshots, one after the other
    }

    /// <summary>Asks Steam, SteamGridDB, IGDB, GOG, RAWG and LaunchBox for pictures, and keeps the keys they need.</summary>
    internal class ImageSources
    {
        private const string Title = "Playnite Toolkit - Image Sources";
        private static readonly Guid SteamLibrary = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly Guid GogLibrary = Guid.Parse("aebe8b7c-6dc3-4a66-af31-e7375c6b5e9e");
        private const string GalleryData = "ca730337-b1a3-497a-b836-49d27b2c880e";

        private static readonly HttpClient client = NewClient();

        private class Keys
        {
            public string SteamGridDb { get; set; }
            public string TwitchId { get; set; }
            public string TwitchSecret { get; set; }
            public string Rawg { get; set; }
        }

        private readonly IPlayniteAPI api;
        private readonly string file;
        private readonly string dataPath;
        private string igdbToken;

        public ImageSources(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
            this.dataPath = dataPath;
            file = Path.Combine(dataPath, "image-sources.json");
        }

        private static HttpClient NewClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            var c = new HttpClient(handler);
            c.Timeout = TimeSpan.FromSeconds(30);
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) PlayniteToolkit");
            return c;
        }

        // ------------------------------------------------------------ keys

        private static string KeyRow(string label, string box)
        {
            return "<DockPanel Margin=\"0,9,0,0\"><TextBlock Foreground=\"{DynamicResource TextBrush}\" Text=\"" + label + "\" Width=\"120\" VerticalAlignment=\"Center\"/><PasswordBox x:Name=\"" + box + "\"/></DockPanel>";
        }

        private static string KeyTile(string title, string note, string rows, bool last)
        {
            return Dlg.TileOpen + (last ? string.Empty : " Margin=\"0,0,0,12\"") + "><StackPanel><WrapPanel><TextBlock Foreground=\"{DynamicResource TextBrush}\" FontWeight=\"Bold\" Text=\"" + title +
                "\" Margin=\"0,0,8,0\"/><TextBlock Foreground=\"@MUTED@\" FontSize=\"12\" VerticalAlignment=\"Bottom\" Text=\"" + note + "\"/></WrapPanel>" + rows + "</StackPanel></Border>";
        }

        internal static string SetupXaml()
        {
            return @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <StackPanel.Resources>
        <Style TargetType=""PasswordBox"">
            <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
            <Setter Property=""CaretBrush"" Value=""{DynamicResource TextBrush}""/>
            <Setter Property=""Padding"" Value=""8,5""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""PasswordBox"">
                        <Border x:Name=""bd"" CornerRadius=""8"" Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" MinHeight=""30"">
                            <ScrollViewer x:Name=""PART_ContentHost"" Margin=""{TemplateBinding Padding}"" VerticalAlignment=""Center""/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                                <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""@ACCENT@""/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </StackPanel.Resources>
" + KeyTile("SteamGridDB", "steamgriddb.com, Preferences, API", KeyRow("API Key", "boxSgdb"), false)
  + KeyTile("RAWG", "rawg.io/apidocs. Backgrounds and screenshots only.", KeyRow("API Key", "boxRawg"), false)
  + KeyTile("IGDB (Twitch)", "Leave both empty to use Screenshot Gallery's.", KeyRow("Client ID", "boxId") + KeyRow("Client Secret", "boxSecret"), true)
  + "</StackPanel>";
        }

        public void Setup()
        {
            var saved = Load();
            var safe = Ui.Muted("Encrypted for this Windows account.");
            safe.VerticalAlignment = VerticalAlignment.Center;
            var content = Dlg.FromXaml(api, "Image Sources", "Steam, GOG and LaunchBox need no key. An empty box keeps the saved key.", SetupXaml(), "Save", 580, true, safe, root =>
            {
                Action<string, string> hint = (box, value) => SavedHint.Add((PasswordBox)root.FindName(box),
                    string.IsNullOrEmpty(value) ? SavedHint.NotSet
                        : Open(value) == null ? "Saved on another PC or account - paste it again"
                        : SavedHint.Saved);
                hint("boxSgdb", saved.SteamGridDb);
                hint("boxRawg", saved.Rawg);
                hint("boxId", saved.TwitchId);
                hint("boxSecret", saved.TwitchSecret);
            });
            if (content == null)
            {
                return;
            }

            var keys = Load();
            keys.SteamGridDb = Changed(content, "boxSgdb", keys.SteamGridDb);
            keys.Rawg = Changed(content, "boxRawg", keys.Rawg);
            keys.TwitchId = Changed(content, "boxId", keys.TwitchId);
            keys.TwitchSecret = Changed(content, "boxSecret", keys.TwitchSecret);
            Util.WriteText(file, JsonConvert.SerializeObject(keys, Formatting.Indented));
            igdbToken = null;
        }

        /// <summary>Setup for one site: only the key ones have anything to set up.</summary>
        public void Setup(ImageSite site)
        {
            if (site == ImageSite.LaunchBox)
            {
                Dlg.Say(api, "No LaunchBox Database", "Download it first: Open Toolkit, Settings, LaunchBox Database.");
                return;
            }

            Setup();
        }

        public static string SiteName(ImageSite site)
        {
            switch (site)
            {
                case ImageSite.SteamGridDb: return "SteamGridDB";
                case ImageSite.Igdb: return "IGDB";
                case ImageSite.Gog: return "GOG";
                case ImageSite.Rawg: return "RAWG";
                case ImageSite.LaunchBox: return "LaunchBox";
                case ImageSite.Others: return "Other Sources";
                case ImageSite.SteamPlus: return "Steam";
                default: return "Steam";
            }
        }

        private string LaunchBoxFile()
        {
            return LaunchBox.Find(dataPath, api.Paths.ExtensionsDataPath);
        }

        private static string Changed(System.Windows.FrameworkElement content, string box, string old)
        {
            var text = ((PasswordBox)content.FindName(box)).Password.Trim();
            return text.Length == 0
                ? old
                : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));
        }

        private Keys Load()
        {
            try
            {
                return File.Exists(file) ? JsonConvert.DeserializeObject<Keys>(Util.ReadText(file)) ?? new Keys() : new Keys();
            }
            catch (Exception)
            {
                return new Keys();
            }
        }

        private static string Open(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception)
            {
                return null; // copied from another PC or Windows account
            }
        }

        /// <summary>Tries a saved key with one small request. Returns "Works", or what went wrong.</summary>
        public async Task<string> Test(ImageSite site)
        {
            try
            {
                if (!IsReady(site))
                {
                    return "Not Set";
                }

                if (site == ImageSite.SteamGridDb)
                {
                    await Get("https://www.steamgriddb.com/api/v2/search/autocomplete/portal", Open(Load().SteamGridDb));
                }
                else if (site == ImageSite.Rawg)
                {
                    await Get("https://api.rawg.io/api/games?page_size=1&key=" + Uri.EscapeDataString(Open(Load().Rawg)), null);
                }
                else
                {
                    var pair = Twitch();
                    var auth = await Send(new HttpRequestMessage(HttpMethod.Post, "https://id.twitch.tv/oauth2/token?client_id=" +
                        Uri.EscapeDataString(pair[0]) + "&client_secret=" + Uri.EscapeDataString(pair[1]) + "&grant_type=client_credentials"));
                    var request = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games");
                    request.Content = new StringContent("fields name; limit 1;", Encoding.UTF8, "text/plain");
                    request.Headers.TryAddWithoutValidation("Client-ID", pair[0]);
                    request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Util.Str(auth, "access_token"));
                    await Send(request);
                }

                return "Works";
            }
            catch (Exception ex)
            {
                Util.Log("Key test (" + SiteName(site) + "): " + ex.GetBaseException().GetType().Name);
                return ex.Message.Contains("refused") || ex.Message.Contains("HTTP 400") ? "Key Refused" : "No Answer";
            }
        }

        /// <summary>The Twitch pair: ours, else the one Screenshot Gallery has.</summary>
        private string[] Twitch()
        {
            var keys = Load();
            var id = Open(keys.TwitchId);
            var secret = Open(keys.TwitchSecret);
            if (id != null && secret != null)
            {
                return new[] { id, secret };
            }

            var gallery = Path.Combine(api.Paths.ExtensionsDataPath, GalleryData, "config.json");
            if (File.Exists(gallery))
            {
                var json = JObject.Parse(Util.ReadText(gallery));
                id = Util.Str(json, "IgdbClientId");
                secret = Util.Str(json, "IgdbClientSecret");
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(secret))
                {
                    return new[] { id.Trim(), secret.Trim() };
                }
            }

            return null;
        }

        public bool IsReady(ImageSite site)
        {
            if (site == ImageSite.SteamGridDb)
            {
                return Open(Load().SteamGridDb) != null;
            }

            if (site == ImageSite.Rawg)
            {
                return Open(Load().Rawg) != null;
            }

            if (site == ImageSite.LaunchBox)
            {
                return LaunchBoxFile() != null;
            }

            return site == ImageSite.Steam || site == ImageSite.Gog || site == ImageSite.Others || site == ImageSite.SteamPlus || Twitch() != null;
        }

        /// <summary>The Toolkit's data folder.</summary>
        public string Folder
        {
            get { return dataPath; }
        }

        /// <summary>Set while the cover builder picks a background: SteamGridDB covers tagged "no logo" are listed first.</summary>
        public bool TextlessFirst { get; set; }

        /// <summary>The parts of a window that lists several searches: site, kind of picture and heading. "skipped" gets the sites that need a key or database that is missing.</summary>
        public List<Tuple<ImageSite, ImageKind, string>> Sections(ImageSite group, ImageKind kind, List<ImageSite> skipped)
        {
            var list = new List<Tuple<ImageSite, ImageKind, string>>();
            if (group == ImageSite.SteamPlus)
            {
                list.Add(Tuple.Create(ImageSite.Steam, kind, "Steam"));
                if (kind == ImageKind.Background)
                {
                    list.Add(Tuple.Create(ImageSite.Steam, ImageKind.Screenshot, "Steam Screenshots"));
                }

                return list;
            }

            foreach (var site in OtherSites(kind, skipped))
            {
                list.Add(Tuple.Create(site, kind, SiteName(site)));
            }

            return list;
        }

        /// <summary>The sites "Other Sources" searches for this kind of picture, in order; "skipped" gets the ones that need a key or database that is missing.</summary>
        public List<ImageSite> OtherSites(ImageKind kind, List<ImageSite> skipped)
        {
            var list = new List<ImageSite>();
            foreach (var site in new[] { ImageSite.Gog, ImageSite.Igdb, ImageSite.Rawg, ImageSite.LaunchBox })
            {
                if (site == ImageSite.Rawg && kind != ImageKind.Background && kind != ImageKind.Screenshot)
                {
                    continue; // RAWG only has backgrounds and screenshots
                }

                (IsReady(site) ? list : skipped).Add(site);
            }

            return list;
        }

        // ------------------------------------------------------------ web

        private static async Task<JToken> Send(HttpRequestMessage request)
        {
            using (request)
            using (var response = await client.SendAsync(request))
            {
                var code = (int)response.StatusCode;
                if (code == 404)
                {
                    return null;
                }

                if (code == 401 || code == 403)
                {
                    throw new Exception(request.RequestUri.Host + " refused the key. Check Image sources setup.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new Exception(request.RequestUri.Host + " answered HTTP " + code + ". Try again in a moment.");
                }

                return JToken.Parse(await response.Content.ReadAsStringAsync());
            }
        }

        private static Task<JToken> Get(string url, string bearer)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (bearer != null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
            }

            return Send(request);
        }

        /// <summary>The bytes of a picture, or null if the address has none.</summary>
        public static async Task<byte[]> Download(string url)
        {
            try
            {
                using (var response = await client.GetAsync(url))
                {
                    return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>True if this GOG result is the game's own entry in the GOG library.</summary>
        internal static bool IsOwnGog(Game game, RemoteGame match)
        {
            return game.PluginId == GogLibrary && match.Id == game.GameId;
        }

        internal static string SteamId(Game game)
        {
            if (game.PluginId == SteamLibrary)
            {
                return game.GameId;
            }

            var links = game.Links == null ? Enumerable.Empty<Link>() : game.Links.Where(l => l != null && l.Url != null);
            return links.Select(l => System.Text.RegularExpressions.Regex.Match(l.Url, @"(?:store\.steampowered\.com|steamcommunity\.com|steamdb\.info)/app/(\d+)"))
                .Where(m => m.Success).Select(m => m.Groups[1].Value).FirstOrDefault();
        }

        /// <summary>Games the site knows under this name; the game's own Steam ID comes first when "name" is its name.</summary>
        public async Task<List<RemoteGame>> Search(ImageSite site, Game game, string name, ImageKind kind)
        {
            var steamId = name == game.Name ? SteamId(game) : null;
            var clean = ImageParsing.CleanName(name);
            var term = Uri.EscapeDataString(clean);
            var found = new List<RemoteGame>();

            if (site == ImageSite.Steam)
            {
                var json = await Get("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + term, null);
                found = ImageParsing.BestFirst(ImageParsing.SteamSearch(json), clean);
                if (steamId != null)
                {
                    found.RemoveAll(g => g.Id == steamId);
                    found.Insert(0, new RemoteGame { Id = steamId, Name = clean, Sure = true });
                }
            }
            else if (site == ImageSite.SteamGridDb)
            {
                var key = Open(Load().SteamGridDb);
                var exact = steamId == null
                    ? new List<RemoteGame>()
                    : ImageParsing.SgdbGames(await Get("https://www.steamgriddb.com/api/v2/games/steam/" + steamId, key));
                var others = ImageParsing.SgdbGames(await Get("https://www.steamgriddb.com/api/v2/search/autocomplete/" + term, key));
                if (steamId == null && name == game.Name)
                {
                    exact = await SgdbByStore(game, key);
                }

                exact.ForEach(g => g.Sure = true);
                found = exact.Concat(ImageParsing.BestFirst(others, clean).Where(o => exact.All(e => e.Id != o.Id))).ToList();
            }
            else if (site == ImageSite.Gog)
            {
                var json = await Get("https://catalog.gog.com/v1/catalog?limit=20&productType=in:game,pack&query=like:" + term, null);
                found = ImageParsing.BestFirst(MoreParsing.GogGames(json, kind), clean);
                if (name == game.Name && game.PluginId == GogLibrary)
                {
                    var own = found.FirstOrDefault(g => g.Id == game.GameId); // the game's own GOG ID is the surest match
                    if (own != null)
                    {
                        own.Sure = true;
                        found.Remove(own);
                        found.Insert(0, own);
                    }
                }
            }
            else if (site == ImageSite.Rawg)
            {
                var json = await Get("https://api.rawg.io/api/games?page_size=10&key=" + Uri.EscapeDataString(Open(Load().Rawg)) + "&search=" + term, null);
                found = ImageParsing.BestFirst(MoreParsing.RawgGames(json), clean);
            }
            else if (site == ImageSite.LaunchBox)
            {
                var path = LaunchBoxFile();
                found = await Task.Run(() => LaunchBox.Search(path, clean));
                var shorter = ImageParsing.BaseName(clean);
                if (found.Count == 0 && shorter != clean)
                {
                    found = await Task.Run(() => LaunchBox.Search(path, shorter));
                }
            }
            else
            {
                var pair = Twitch();
                if (igdbToken == null)
                {
                    var auth = await Send(new HttpRequestMessage(HttpMethod.Post, "https://id.twitch.tv/oauth2/token?client_id=" +
                        Uri.EscapeDataString(pair[0]) + "&client_secret=" + Uri.EscapeDataString(pair[1]) + "&grant_type=client_credentials"));
                    igdbToken = Util.Str(auth, "access_token");
                }

                var request = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games");
                request.Content = new StringContent(ImageParsing.IgdbQuery(clean), Encoding.UTF8, "text/plain");
                request.Headers.TryAddWithoutValidation("Client-ID", pair[0]);
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + igdbToken);
                found = ImageParsing.BestFirst(ImageParsing.IgdbGames(await Send(request), kind), clean);
                if (found.Count == 0)
                {
                    // a name used in another region or language
                    var again = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/games");
                    again.Content = new StringContent(ImageParsing.IgdbAlternativeQuery(clean), Encoding.UTF8, "text/plain");
                    again.Headers.TryAddWithoutValidation("Client-ID", pair[0]);
                    again.Headers.TryAddWithoutValidation("Authorization", "Bearer " + igdbToken);
                    found = ImageParsing.IgdbGames(await Send(again), kind);
                    found.ForEach(g => g.Sure = true);
                }
            }

            return found;
        }

        /// <summary>SteamGridDB's name for the store a game comes from, or null. It has none for GOG.</summary>
        internal static string SgdbStore(Guid library)
        {
            switch (BuiltinExtensions.GetExtensionFromId(library))
            {
                case BuiltinExtension.EpicLibrary: return "egs";
                case BuiltinExtension.OriginLibrary: return "origin";
                case BuiltinExtension.UplayLibrary: return "uplay";
                case BuiltinExtension.BattleNetLibrary: return "bnet";
                default: return null;
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<RemoteGame>> byStore =
            new System.Collections.Concurrent.ConcurrentDictionary<string, List<RemoteGame>>();

        /// <summary>The game SteamGridDB has under the store's own ID. Never fails: the search by name comes after it.</summary>
        private static async Task<List<RemoteGame>> SgdbByStore(Game game, string key)
        {
            var none = new List<RemoteGame>();
            var store = SgdbStore(game.PluginId);
            if (store == null || string.IsNullOrEmpty(game.GameId))
            {
                return none;
            }

            var id = store + "/" + Uri.EscapeDataString(game.GameId);
            List<RemoteGame> known;
            if (byStore.TryGetValue(id, out known))
            {
                return known.ToList(); // backgrounds, covers and logos all ask for the same game
            }

            try
            {
                var found = ImageParsing.SgdbGames(await Get("https://www.steamgriddb.com/api/v2/games/" + id, key));
                Util.Log("SteamGridDB by store ID: " + id + " (" + game.Name + ") = " + (found.Count == 0 ? "not known" : found[0].Name));
                byStore[id] = found;
                return found.ToList();
            }
            catch (Exception ex)
            {
                Util.Log("SteamGridDB by store ID: " + id + " (" + game.Name + ") failed: " + ex.Message);
                return none;
            }
        }

        public async Task<List<RemoteImage>> Images(ImageSite site, RemoteGame found, ImageKind kind)
        {
            if (site == ImageSite.Igdb || site == ImageSite.Gog)
            {
                return found.Images;
            }

            if (site == ImageSite.LaunchBox)
            {
                var path = LaunchBoxFile();
                return await Task.Run(() => LaunchBox.GetImages(path, found.Id, kind));
            }

            if (site == ImageSite.Rawg)
            {
                // RAWG only has game backgrounds and screenshots
                var list = new List<RemoteImage>();
                if (kind == ImageKind.Background || kind == ImageKind.Screenshot)
                {
                    list.AddRange(found.Images);
                    var shots = await Get("https://api.rawg.io/api/games/" + Uri.EscapeDataString(found.Id) + "/screenshots?page_size=40&key=" +
                                          Uri.EscapeDataString(Open(Load().Rawg)), null);
                    list.AddRange(MoreParsing.RawgScreenshots(shots).Where(s => list.All(l => l.Full != s.Full)));
                }

                return list;
            }

            if (site == ImageSite.SteamGridDb)
            {
                var all = await SgdbPage(found, kind, null, 0);
                if (TextlessFirst && kind == ImageKind.Cover)
                {
                    var textless = await SgdbPage(found, kind, "no_logo", 0);
                    foreach (var image in textless)
                    {
                        image.Label = "No Logo  " + image.Label;
                    }

                    textless.AddRange(all.Where(i => textless.All(t => t.Full != i.Full)));
                    return textless;
                }

                return all;
            }

            var appId = long.Parse(found.Id).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (kind == ImageKind.Screenshot)
            {
                var details = await Get("https://store.steampowered.com/api/appdetails?appids=" + appId + "&l=english", null);
                return ImageParsing.SteamScreenshots(details, found.Id);
            }

            var images = new List<RemoteImage>();
            if (kind != ImageKind.Logo)
            {
                // the store's own list (the store has no logos)
                var input = "{\"ids\":[{\"appid\":" + appId + "}],\"context\":{\"language\":\"english\",\"country_code\":\"US\"}," +
                            "\"data_request\":{\"include_assets\":true}}";
                try
                {
                    var json = await Get("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(input), null);
                    images = ImageParsing.SteamAssets(json, found.Id, kind);
                }
                catch (Exception ex)
                {
                    LogManager.GetLogger().Warn(ex, "Playnite Toolkit: Steam asset list failed, trying the library list");
                }
            }

            // the library's list: the only place newer games' logos are named
            if (kind == ImageKind.Logo || images.Count == 0)
            {
                try
                {
                    var library = await Get("https://api.steamcmd.net/v1/info/" + appId, null);
                    images.AddRange(ImageParsing.SteamLibrary(library, appId, kind).Where(i => images.All(o => o.Full != i.Full)).ToList());
                }
                catch (Exception ex)
                {
                    LogManager.GetLogger().Warn(ex, "Playnite Toolkit: Steam library list failed, using the old addresses");
                }
            }

            if (kind == ImageKind.Background || kind == ImageKind.Icon)
            {
                // the picture behind the store page: often without any writing on it (wider than a header, so it also serves as one)
                try
                {
                    var details = await Get("https://store.steampowered.com/api/appdetails?appids=" + appId + "&l=english", null);
                    images.AddRange(ImageParsing.SteamStoreBackgrounds(details, appId).Where(i => images.All(o => o.Full != i.Full)).ToList());
                }
                catch (Exception ex)
                {
                    LogManager.GetLogger().Warn(ex, "Playnite Toolkit: Steam store background failed");
                }
            }

            // older games: the fixed addresses (a wrong one just shows no thumbnail)
            return images.Count > 0 ? images : ImageParsing.SteamClassic(found.Id, kind);
        }

        /// <summary>One page (from 0) of a SteamGridDB game's pictures, in one style (null = all).</summary>
        public async Task<List<RemoteImage>> SgdbPage(RemoteGame found, ImageKind kind, string style, int page)
        {
            var key = Open(Load().SteamGridDb);
            return ImageParsing.SgdbImages(await Get(ImageParsing.SgdbImagesUrl(found.Id, kind, style, page), key));
        }
    }
}
