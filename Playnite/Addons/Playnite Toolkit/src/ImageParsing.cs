using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace PlayniteToolkit
{
    internal enum ImageKind
    {
        Icon,
        Cover,
        Background,
        Logo, // only for building headers; games have no such picture
        Screenshot // only for building headers: a game screenshot to use as the background
    }

    /// <summary>One picture a site offers.</summary>
    internal class RemoteImage
    {
        public string Thumb;
        public string Full;
        public string Fallback; // tried if Full is missing, and for the thumbnail before Full
        public string Label;
        public int Width;  // 0 = not known yet
        public int Height;
    }

    /// <summary>One game a site found for a name.</summary>
    internal class RemoteGame
    {
        public string Id;
        public string Name;
        public bool Sure; // found by its ID or another known name, so the name needn't match
        public List<RemoteImage> Images; // only filled by sites that answer with them

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>Turns the sites' answers into games and pictures. No web access here.</summary>
    internal static class ImageParsing
    {
        private const string SteamCdn = "https://shared.akamai.steamstatic.com/store_item_assets/";
        private const string SteamOldCdn = "https://cdn.cloudflare.steamstatic.com/steam/apps/";
        private const string IgdbImages = "https://images.igdb.com/igdb/image/upload/";

        private static string Str(JToken t, string key)
        {
            var o = t as JObject;
            if (o == null)
            {
                return null;
            }

            var v = o[key];
            return v == null || v.Type == JTokenType.Null ? null : v.ToString();
        }

        private static IEnumerable<JToken> Array(JToken t)
        {
            var a = t as JArray;
            return a == null ? Enumerable.Empty<JToken>() : a;
        }

        public static string CleanName(string name)
        {
            return Util.LookupName(Regex.Replace(name ?? string.Empty, "[™®©]", string.Empty).Trim()).Trim();
        }

        // an ending that names an edition of a game, with whatever joins it to the name
        private static readonly Regex EditionEnding = new Regex(
            @"(\s*[:\-\u2013\u2014,]\s*|\s+)(\(\d{4}\)|((the\s+)?(definitive|complete|ultimate|deluxe|digital deluxe|gold|enhanced|special|anniversary|collector'?s|legendary|premium|standard|remastered|extended|goty|game of the year)(\s+(edition|version))?)|remaster|director'?s cut|goty|hd|ce)\s*$",
            RegexOptions.IgnoreCase);

        /// <summary>The name without edition endings: "Dark Deity: Complete Edition" gives "Dark Deity".</summary>
        public static string BaseName(string name)
        {
            var result = CleanName(name);
            while (true)
            {
                var match = EditionEnding.Match(result);
                if (!match.Success || match.Index == 0)
                {
                    return result;
                }

                result = result.Substring(0, match.Index).Trim();
            }
        }

        // ------------------------------------------------------------ Steam

        public static List<RemoteGame> SteamSearch(JToken json)
        {
            return Array(json is JObject ? json["items"] : null)
                .Where(i => Str(i, "type") == null || Str(i, "type") == "app")
                .Select(i => new RemoteGame { Id = Str(i, "id"), Name = Str(i, "name") })
                .Where(g => g.Id != null)
                .ToList();
        }

        /// <summary>The store's own file names for an app (GetItems); empty if it didn't list any.</summary>
        public static List<RemoteImage> SteamAssets(JToken json, string appId, ImageKind kind)
        {
            var result = new List<RemoteImage>();
            var response = json is JObject ? json["response"] : null;
            var item = Array(response is JObject ? response["store_items"] : null).FirstOrDefault();
            var assets = item is JObject ? item["assets"] : null;
            var format = Str(assets, "asset_url_format");
            if (format != null && format.Contains("${FILENAME}"))
            {
                // the store's pictures for each kind, best first, with the label each gets
                var keys = kind == ImageKind.Icon ? new[] { "header_2x", "header", "main_capsule" }
                    : kind == ImageKind.Cover ? new[] { "library_capsule_2x", "library_capsule", "hero_capsule" }
                    : new[] { "library_hero_2x", "library_hero" };
                foreach (var key in keys)
                {
                    var file = Str(assets, key);
                    if (!string.IsNullOrEmpty(file) && !file.Contains("/"))
                    {
                        var url = SteamCdn + format.Replace("${FILENAME}", file);
                        var label = key == "main_capsule" ? "Steam Capsule" : key == "hero_capsule" ? "Steam Tall Capsule" : "Steam" + (key.EndsWith("_2x") ? " (large)" : string.Empty);
                        result.Add(new RemoteImage { Thumb = url, Full = url, Label = label });
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// The library pictures SteamCMD lists for an app (api.steamcmd.net): newer games keep their logo here under a
        /// changing file name, so the old fixed address has none.
        /// </summary>
        public static List<RemoteImage> SteamLibrary(JToken json, string appId, ImageKind kind)
        {
            var result = new List<RemoteImage>();
            var key = kind == ImageKind.Logo ? "library_logo"
                : kind == ImageKind.Icon ? "library_header"
                : kind == ImageKind.Cover ? "library_capsule"
                : "library_hero";
            var data = json is JObject ? json["data"] : null;
            var app = data is JObject ? data[appId] : null;
            var common = app is JObject ? app["common"] : null;
            var full = common is JObject ? common["library_assets_full"] : null;
            var asset = full is JObject ? full[key] : null;
            if (!(asset is JObject))
            {
                return result;
            }

            foreach (var size in new[] { "image2x", "image" })
            {
                var byLanguage = asset[size] as JObject;
                if (byLanguage == null)
                {
                    continue;
                }

                var path = Str(byLanguage, "english") ?? byLanguage.Properties().Select(p => p.Value.ToString()).FirstOrDefault();
                if (!string.IsNullOrEmpty(path))
                {
                    var url = SteamCdn + "steam/apps/" + appId + "/" + path;
                    if (result.All(r => r.Full != url))
                    {
                        result.Add(new RemoteImage { Thumb = url, Full = url, Label = "Steam" + (size == "image2x" ? " (large)" : string.Empty) });
                    }
                }
            }

            return result;
        }

        /// <summary>Steam's logo placement for an app: "BottomLeft", "UpperCenter", "CenterCenter" ... or null.</summary>
        public static string SteamLogoPlace(JToken json, string appId)
        {
            var place = json is JObject ? json.SelectToken("data." + appId + ".common.library_assets.logo_position.pinned_position") : null;
            return place == null ? null : place.ToString();
        }

        /// <summary>The picture behind a Steam store page (appdetails): the plain one first, then the store's darkened copy.</summary>
        public static List<RemoteImage> SteamStoreBackgrounds(JToken json, string appId)
        {
            var result = new List<RemoteImage>();
            var entry = json is JObject ? json[appId] : null;
            var data = entry is JObject ? entry["data"] : null;
            foreach (var key in new[] { "background_raw", "background" })
            {
                var url = Str(data, key);
                if (!string.IsNullOrEmpty(url) && result.All(r => r.Full != url))
                {
                    result.Add(new RemoteImage { Thumb = url, Full = url, Label = key == "background_raw" ? "Store Page Background" : "Store Page Background (dimmed)" });
                }
            }

            return result;
        }

        /// <summary>The screenshots on a Steam store page (appdetails), largest first as listed.</summary>
        public static List<RemoteImage> SteamScreenshots(JToken json, string appId)
        {
            var result = new List<RemoteImage>();
            var entry = json is JObject ? json[appId] : null;
            var data = entry is JObject ? entry["data"] : null;
            foreach (var shot in Array(data is JObject ? data["screenshots"] : null))
            {
                var full = Str(shot, "path_full");
                if (!string.IsNullOrEmpty(full))
                {
                    result.Add(new RemoteImage { Thumb = Str(shot, "path_thumbnail") ?? full, Full = full, Label = "Screenshot" });
                }
            }

            return result;
        }

        /// <summary>The fixed addresses older Steam games use.</summary>
        public static List<RemoteImage> SteamClassic(string appId, ImageKind kind)
        {
            var file = kind == ImageKind.Icon ? "header.jpg" : kind == ImageKind.Cover ? "library_600x900_2x.jpg" : "library_hero.jpg";
            if (kind == ImageKind.Logo)
            {
                file = "logo.png";
            }

            var url = SteamOldCdn + appId + "/" + file;
            return new List<RemoteImage> { new RemoteImage { Thumb = url, Full = url, Label = "Steam" } };
        }

        // ------------------------------------------------------------ SteamGridDB

        public static List<RemoteGame> SgdbGames(JToken json)
        {
            var data = json is JObject ? json["data"] : null;
            var list = data is JObject ? new[] { data } : Array(data);
            return list.Select(g => new RemoteGame { Id = Str(g, "id"), Name = Str(g, "name") })
                .Where(g => g.Id != null)
                .ToList();
        }

        public const int SgdbPageSize = 40;

        /// <summary>One page (from 0) of a game's pictures; "style" is one of SgdbStyles' values, or null for all.</summary>
        public static string SgdbImagesUrl(string gameId, ImageKind kind, string style, int page)
        {
            var extra = (string.IsNullOrEmpty(style) ? string.Empty : "&styles=" + style) + (page > 0 ? "&page=" + page : string.Empty);
            if (kind == ImageKind.Logo)
            {
                return "https://www.steamgriddb.com/api/v2/logos/game/" + gameId + "?mimes=image/png&types=static&limit=" + SgdbPageSize + extra;
            }

            var what = kind == ImageKind.Background ? "heroes" : "grids";
            var sizes = kind == ImageKind.Icon ? "460x215,920x430" : kind == ImageKind.Cover ? "600x900" : "1920x620,3840x1240";
            return "https://www.steamgriddb.com/api/v2/" + what + "/game/" + gameId +
                   "?dimensions=" + sizes + "&mimes=image/png,image/jpeg&types=static&limit=" + SgdbPageSize + extra;
        }

        public static string SgdbImagesUrl(string gameId, ImageKind kind)
        {
            return SgdbImagesUrl(gameId, kind, null, 0);
        }

        /// <summary>SteamGridDB's styles for this kind of picture: shown name and the value the site wants (null = all).</summary>
        public static List<Tuple<string, string>> SgdbStyles(ImageKind kind)
        {
            var list = new List<Tuple<string, string>> { Tuple.Create("All Styles", (string)null) };
            if (kind == ImageKind.Logo)
            {
                list.Add(Tuple.Create("Official", "official"));
                list.Add(Tuple.Create("White", "white"));
                list.Add(Tuple.Create("Black", "black"));
                list.Add(Tuple.Create("Custom", "custom"));
            }
            else if (kind == ImageKind.Background)
            {
                list.Add(Tuple.Create("Alternate", "alternate"));
                list.Add(Tuple.Create("Blurred", "blurred"));
                list.Add(Tuple.Create("Material", "material"));
            }
            else
            {
                list.Add(Tuple.Create("No Logo", "no_logo"));
                list.Add(Tuple.Create("Alternate", "alternate"));
                list.Add(Tuple.Create("Blurred", "blurred"));
                list.Add(Tuple.Create("White Logo", "white_logo"));
                list.Add(Tuple.Create("Material", "material"));
            }

            return list;
        }

        public static List<RemoteImage> SgdbImages(JToken json)
        {
            return Array(json is JObject ? json["data"] : null)
                .Select(d => new RemoteImage
                {
                    Thumb = Str(d, "thumb") ?? Str(d, "url"),
                    Full = Str(d, "url"),
                    Width = Number(Str(d, "width")),
                    Height = Number(Str(d, "height")),
                    Label = Str(d["author"], "name") == null ? "SteamGridDB" : "by " + Str(d["author"], "name")
                })
                .Where(i => i.Full != null)
                .ToList();
        }

        private static int Number(string text)
        {
            int n;
            return int.TryParse(text, out n) ? n : 0;
        }

        // ------------------------------------------------------------ IGDB

        private const string IgdbFields = "fields name,first_release_date,cover.image_id,cover.width,cover.height," +
                                          "artworks.image_id,artworks.width,artworks.height,screenshots.image_id,screenshots.width,screenshots.height;";

        public static string IgdbQuery(string name)
        {
            return "search \"" + CleanName(name).Replace("\\", " ").Replace("\"", " ") + "\"; " + IgdbFields + " limit 15;";
        }

        /// <summary>Games known under this name in another region or language, for when the main search finds none.</summary>
        public static string IgdbAlternativeQuery(string name)
        {
            return IgdbFields + " where alternative_names.name ~ *\"" + CleanName(name).Replace("\\", " ").Replace("\"", " ") + "\"*; limit 15;";
        }

        private static RemoteImage IgdbImage(JToken t, string thumbSize, string label)
        {
            var id = Str(t, "image_id");
            return id == null ? null : new RemoteImage
            {
                Thumb = IgdbImages + thumbSize + "/" + id + ".jpg",
                Full = IgdbImages + "t_original/" + id + ".jpg",
                Fallback = IgdbImages + "t_1080p/" + id + ".jpg",
                Label = label,
                Width = Number(Str(t, "width")),
                Height = Number(Str(t, "height"))
            };
        }

        /// <summary>Covers come from the cover; icons and backgrounds are cropped from artwork and screenshots.</summary>
        public static List<RemoteGame> IgdbGames(JToken json, ImageKind kind)
        {
            var games = new List<RemoteGame>();
            foreach (var g in Array(json))
            {
                var images = new List<RemoteImage>();
                if (kind == ImageKind.Cover)
                {
                    images.Add(IgdbImage(g["cover"], "t_cover_big", "Cover"));
                }

                images.AddRange(Array(g["artworks"]).Select(a => IgdbImage(a, "t_screenshot_med", "Artwork")));
                if (kind != ImageKind.Cover)
                {
                    images.AddRange(Array(g["screenshots"]).Select(a => IgdbImage(a, "t_screenshot_med", "Screenshot")));
                }

                var year = string.Empty;
                long seconds;
                if (long.TryParse(Str(g, "first_release_date"), out seconds))
                {
                    year = " (" + new DateTime(1970, 1, 1).AddSeconds(seconds).Year + ")";
                }

                games.Add(new RemoteGame { Id = Str(g, "id"), Name = Str(g, "name") + year, Images = images.Where(i => i != null).Take(30).ToList() });
            }

            return games;
        }

        /// <summary>Puts the game whose name is the searched one first.</summary>
        public static List<RemoteGame> BestFirst(List<RemoteGame> games, string name)
        {
            var wanted = Plain(name);
            return games.OrderBy(g => Plain(Regex.Replace(g.Name ?? string.Empty, @" \(\d{4}\)$", string.Empty)) == wanted ? 0 : 1).ToList();
        }

        /// <summary>
        /// The game that has the searched name, give or take an edition or a small spelling difference; null if none does.
        /// Some stores answer with unrelated games when they don't have the one searched for.
        /// </summary>
        public static RemoteGame Matching(IEnumerable<RemoteGame> games, string name)
        {
            var wanted = WithoutNote(CleanName(name));
            RemoteGame best = null;
            var top = 0.0;
            foreach (var game in games)
            {
                var score = game.Sure ? 3 : TitleMatch.Score(wanted, WithoutNote(game.Name));
                if (score > top)
                {
                    top = score;
                    best = game;
                }
            }

            return best;
        }

        /// <summary>A name without the year or platform behind it: "Portal (2007)" gives "Portal".</summary>
        private static string WithoutNote(string name)
        {
            return Regex.Replace(name ?? string.Empty, @"\s*\([^)]*\)\s*$", string.Empty);
        }

        private static string Plain(string s)
        {
            return Regex.Replace((s ?? string.Empty).ToLowerInvariant(), "[^a-z0-9]", string.Empty);
        }
    }
}
