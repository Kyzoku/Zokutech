using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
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
        Igdb
    }

    /// <summary>Asks Steam, SteamGridDB and IGDB for pictures, and keeps the keys they need.</summary>
    internal class ImageSources
    {
        private const string Title = "Playnite Toolkit - Image Sources";
        private static readonly Guid SteamLibrary = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private const string GalleryData = "ca730337-b1a3-497a-b836-49d27b2c880e";

        private static readonly HttpClient client = NewClient();

        private class Keys
        {
            public string SteamGridDb { get; set; }
            public string TwitchId { get; set; }
            public string TwitchSecret { get; set; }
        }

        private readonly IPlayniteAPI api;
        private readonly string file;
        private string igdbToken;

        public ImageSources(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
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

        private const string SetupXaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""20"" Width=""460"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Steam needs no key."" Margin=""0,0,0,12""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""SteamGridDB API key (steamgriddb.com - Preferences - API)""/>
    <PasswordBox x:Name=""boxSgdb"" Margin=""0,4,0,12""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" TextWrapping=""Wrap"" Text=""IGDB: leave both empty to use the Twitch client ID and secret saved in Screenshot Gallery.""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Twitch client ID"" Margin=""0,8,0,0""/>
    <PasswordBox x:Name=""boxId"" Margin=""0,4,0,8""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Twitch client secret""/>
    <PasswordBox x:Name=""boxSecret"" Margin=""0,4,0,8""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Opacity=""0.7"" TextWrapping=""Wrap"" Text=""A box left empty keeps what is already saved. Keys are encrypted for this Windows account.""/>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,14,0,0"">
        <Button x:Name=""btnOk"" Content=""Save"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
</StackPanel>";

        public void Setup()
        {
            var content = Util.ShowXamlDialog(api, Title, SetupXaml, null);
            if (content == null)
            {
                return;
            }

            var keys = Load();
            keys.SteamGridDb = Changed(content, "boxSgdb", keys.SteamGridDb);
            keys.TwitchId = Changed(content, "boxId", keys.TwitchId);
            keys.TwitchSecret = Changed(content, "boxSecret", keys.TwitchSecret);
            Util.WriteText(file, JsonConvert.SerializeObject(keys, Formatting.Indented));
            igdbToken = null;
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

            return site == ImageSite.Steam || Twitch() != null;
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
                    found.Insert(0, new RemoteGame { Id = steamId, Name = clean });
                }
            }
            else if (site == ImageSite.SteamGridDb)
            {
                var key = Open(Load().SteamGridDb);
                var exact = steamId == null
                    ? new List<RemoteGame>()
                    : ImageParsing.SgdbGames(await Get("https://www.steamgriddb.com/api/v2/games/steam/" + steamId, key));
                var others = ImageParsing.SgdbGames(await Get("https://www.steamgriddb.com/api/v2/search/autocomplete/" + term, key));
                found = exact.Concat(ImageParsing.BestFirst(others, clean).Where(o => exact.All(e => e.Id != o.Id))).ToList();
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
            }

            return found;
        }

        public async Task<List<RemoteImage>> Images(ImageSite site, RemoteGame found, ImageKind kind)
        {
            if (site == ImageSite.Igdb)
            {
                return found.Images;
            }

            if (site == ImageSite.SteamGridDb)
            {
                return ImageParsing.SgdbImages(await Get(ImageParsing.SgdbImagesUrl(found.Id, kind), Open(Load().SteamGridDb)));
            }

            if (kind == ImageKind.Screenshot)
            {
                var details = await Get("https://store.steampowered.com/api/appdetails?appids=" + long.Parse(found.Id) + "&l=english", null);
                return ImageParsing.SteamScreenshots(details, found.Id);
            }

            var input = "{\"ids\":[{\"appid\":" + long.Parse(found.Id) + "}],\"context\":{\"language\":\"english\",\"country_code\":\"US\"}," +
                        "\"data_request\":{\"include_assets\":true}}";
            if (kind == ImageKind.Logo)
            {
                return ImageParsing.SteamClassic(found.Id, kind); // the store list has no logos
            }

            var images = new List<RemoteImage>();
            try
            {
                var json = await Get("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(input), null);
                images = ImageParsing.SteamAssets(json, found.Id, kind);
            }
            catch (Exception ex)
            {
                LogManager.GetLogger().Warn(ex, "Playnite Toolkit: Steam asset list failed, using the old addresses");
            }

            return images.Count > 0 ? images : ImageParsing.SteamClassic(found.Id, kind);
        }
    }
}
