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
        public string Fallback; // tried if Full is missing
        public string Label;
    }

    /// <summary>One game a site found for a name.</summary>
    internal class RemoteGame
    {
        public string Id;
        public string Name;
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
            return Regex.Replace(name ?? string.Empty, "[™®©]", string.Empty).Trim();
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
                var keys = kind == ImageKind.Icon ? new[] { "header_2x", "header" }
                    : kind == ImageKind.Cover ? new[] { "library_capsule_2x", "library_capsule" }
                    : new[] { "library_hero_2x", "library_hero" };
                foreach (var key in keys)
                {
                    var file = Str(assets, key);
                    if (!string.IsNullOrEmpty(file))
                    {
                        var url = SteamCdn + format.Replace("${FILENAME}", file);
                        result.Add(new RemoteImage { Thumb = url, Full = url, Label = "Steam" + (key.EndsWith("_2x") ? " (large)" : string.Empty) });
                    }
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

        public static string SgdbImagesUrl(string gameId, ImageKind kind)
        {
            if (kind == ImageKind.Logo)
            {
                return "https://www.steamgriddb.com/api/v2/logos/game/" + gameId + "?mimes=image/png&types=static&limit=40";
            }

            var what = kind == ImageKind.Background ? "heroes" : "grids";
            var sizes = kind == ImageKind.Icon ? "460x215,920x430" : kind == ImageKind.Cover ? "600x900" : "1920x620,3840x1240";
            return "https://www.steamgriddb.com/api/v2/" + what + "/game/" + gameId +
                   "?dimensions=" + sizes + "&mimes=image/png,image/jpeg&types=static&limit=40";
        }

        public static List<RemoteImage> SgdbImages(JToken json)
        {
            return Array(json is JObject ? json["data"] : null)
                .Select(d => new RemoteImage
                {
                    Thumb = Str(d, "thumb") ?? Str(d, "url"),
                    Full = Str(d, "url"),
                    Label = Str(d, "width") + " x " + Str(d, "height") +
                            (Str(d["author"], "name") == null ? string.Empty : "  by " + Str(d["author"], "name"))
                })
                .Where(i => i.Full != null)
                .ToList();
        }

        // ------------------------------------------------------------ IGDB

        public static string IgdbQuery(string name)
        {
            return "search \"" + CleanName(name).Replace("\\", " ").Replace("\"", " ") +
                   "\"; fields name,first_release_date,cover.image_id,artworks.image_id,screenshots.image_id; limit 15;";
        }

        private static RemoteImage IgdbImage(JToken t, string thumbSize, string label)
        {
            var id = Str(t, "image_id");
            return id == null ? null : new RemoteImage
            {
                Thumb = IgdbImages + thumbSize + "/" + id + ".jpg",
                Full = IgdbImages + "t_original/" + id + ".jpg",
                Fallback = IgdbImages + "t_1080p/" + id + ".jpg",
                Label = label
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

        private static string Plain(string s)
        {
            return Regex.Replace((s ?? string.Empty).ToLowerInvariant(), "[^a-z0-9]", string.Empty);
        }
    }
}
