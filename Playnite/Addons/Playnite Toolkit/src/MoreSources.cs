using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace PlayniteToolkit
{
    /// <summary>Turns GOG's and RAWG's answers into games and pictures. No web access here.</summary>
    internal static class MoreParsing
    {
        private static IEnumerable<JToken> Items(JToken t)
        {
            var a = t as JArray;
            return a == null ? Enumerable.Empty<JToken>() : a;
        }

        private static void Add(List<RemoteImage> list, string url, string label)
        {
            if (string.IsNullOrEmpty(url))
            {
                return;
            }

            // GOG screenshots are stored in several sizes, named by a "formatter"
            list.Add(new RemoteImage
            {
                Full = url.Replace("{formatter}", "ggvgm_2x"),
                Thumb = url.Replace("{formatter}", "product_card_v2_mobile_slider_639"),
                Fallback = url.Replace("{formatter}", "ggvgm"),
                Label = label
            });
        }

        /// <summary>GOG's catalog search: every game comes with its own pictures.</summary>
        public static List<RemoteGame> GogGames(JToken json, ImageKind kind)
        {
            var result = new List<RemoteGame>();
            foreach (var product in Items(json is JObject ? json["products"] : null))
            {
                var id = Util.Str(product, "id");
                if (id == null)
                {
                    continue;
                }

                var images = new List<RemoteImage>();
                var cover = Util.Str(product, "coverVertical");
                var wide = Util.Str(product, "coverHorizontal");
                var logo = Util.Str(product, "logo");
                var background = Util.Str(product, "galaxyBackgroundImage");
                if (kind == ImageKind.Cover)
                {
                    Add(images, cover, "Box Art");
                }
                else if (kind == ImageKind.Icon)
                {
                    Add(images, wide, "Wide Cover");
                }
                else if (kind == ImageKind.Logo)
                {
                    Add(images, logo, "Logo");
                }
                else
                {
                    if (kind == ImageKind.Background)
                    {
                        Add(images, background, "Background");
                    }

                    foreach (var shot in Items(product["screenshots"]))
                    {
                        Add(images, shot.Type == JTokenType.String ? shot.ToString() : null, "Screenshot");
                    }

                    if (kind == ImageKind.Screenshot)
                    {
                        Add(images, background, "Background");
                    }
                }

                result.Add(new RemoteGame { Id = id, Name = Util.Str(product, "title") ?? id, Images = images });
            }

            return result;
        }

        /// <summary>RAWG's address for a smaller copy of a picture (the full ones are large).</summary>
        public static string RawgThumb(string url)
        {
            const string media = "https://media.rawg.io/media/";
            if (url != null && url.StartsWith(media) && !url.Contains("/resize/") && !url.Contains("/crop/"))
            {
                return media + "resize/640/-/" + url.Substring(media.Length);
            }

            return url;
        }

        /// <summary>RAWG's search: its main picture for each game is kept in Images.</summary>
        public static List<RemoteGame> RawgGames(JToken json)
        {
            var result = new List<RemoteGame>();
            foreach (var game in Items(json is JObject ? json["results"] : null))
            {
                var id = Util.Str(game, "id");
                if (id == null)
                {
                    continue;
                }

                var images = new List<RemoteImage>();
                var main = Util.Str(game, "background_image");
                if (main != null)
                {
                    images.Add(new RemoteImage { Full = main, Thumb = RawgThumb(main), Fallback = main, Label = "Main Picture" });
                }

                result.Add(new RemoteGame { Id = id, Name = Util.Str(game, "name") ?? id, Images = images });
            }

            return result;
        }

        public static List<RemoteImage> RawgScreenshots(JToken json)
        {
            var result = new List<RemoteImage>();
            foreach (var shot in Items(json is JObject ? json["results"] : null))
            {
                var url = Util.Str(shot, "image");
                if (url != null)
                {
                    result.Add(new RemoteImage { Full = url, Thumb = RawgThumb(url), Fallback = url, Label = "Screenshot" });
                }
            }

            return result;
        }
    }

    /// <summary>Reads a SQLite file with the copy of SQLite that comes with Windows 10 and 11 (winsqlite3.dll).</summary>
    internal sealed class SqliteReader : IDisposable
    {
        // Windows' copy is built as StdCall, unlike the usual sqlite3.dll; Cdecl here can crash 32-bit Playnite
        private const string Dll = "winsqlite3.dll";
        private IntPtr db;

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_close(IntPtr db);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_step(IntPtr statement);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_column_bytes(IntPtr statement, int column);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_column_count(IntPtr statement);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_finalize(IntPtr statement);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr sqlite3_errmsg(IntPtr db);

        private static byte[] Utf8(string text, bool ending)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            if (!ending)
            {
                return bytes;
            }

            var withEnd = new byte[bytes.Length + 1];
            Array.Copy(bytes, withEnd, bytes.Length);
            return withEnd;
        }

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_reset(IntPtr statement);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_bind_null(IntPtr statement, int index);

        public SqliteReader(string path) : this(path, false)
        {
        }

        /// <summary>Opens the file; with "write" a missing file is created and can be changed.</summary>
        public SqliteReader(string path, bool write)
        {
            try
            {
                var code = sqlite3_open_v2(Utf8(path, true), out db, write ? 6 : 1, IntPtr.Zero); // 1 = read only, 6 = read, write and create
                if (code != 0)
                {
                    throw new Exception("The LaunchBox database couldn't be opened (SQLite code " + code + ").");
                }
            }
            catch (DllNotFoundException)
            {
                throw new Exception("This Windows has no winsqlite3.dll, which the LaunchBox source needs.");
            }
        }

        /// <summary>Runs one statement that gives no rows (CREATE, UPDATE, BEGIN ...).</summary>
        public void Execute(string sql)
        {
            var statement = Prepare(sql);
            try
            {
                Run(statement);
            }
            finally
            {
                Finish(statement);
            }
        }

        public IntPtr Prepare(string sql)
        {
            IntPtr statement;
            if (sqlite3_prepare_v2(db, Utf8(sql, true), -1, out statement, IntPtr.Zero) != 0)
            {
                throw new Exception("SQLite: " + Marshal.PtrToStringAnsi(sqlite3_errmsg(db)));
            }

            return statement;
        }

        /// <summary>Runs a prepared statement once with these arguments (long, string or null).</summary>
        public void Run(IntPtr statement, params object[] args)
        {
            sqlite3_reset(statement);
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == null)
                {
                    sqlite3_bind_null(statement, i + 1);
                }
                else if (args[i] is long)
                {
                    sqlite3_bind_int64(statement, i + 1, (long)args[i]);
                }
                else
                {
                    var bytes = Utf8((string)args[i], false);
                    sqlite3_bind_text(statement, i + 1, bytes, bytes.Length, new IntPtr(-1));
                }
            }

            var code = sqlite3_step(statement);
            if (code != 100 && code != 101) // a row, or done
            {
                throw new Exception("SQLite: " + Marshal.PtrToStringAnsi(sqlite3_errmsg(db)));
            }
        }

        public void Finish(IntPtr statement)
        {
            sqlite3_finalize(statement);
        }

        /// <summary>Every row of the query as text; arguments are text (string) or numbers (long).</summary>
        public List<string[]> Query(string sql, params object[] args)
        {
            IntPtr statement;
            if (sqlite3_prepare_v2(db, Utf8(sql, true), -1, out statement, IntPtr.Zero) != 0)
            {
                throw new Exception("SQLite: " + Marshal.PtrToStringAnsi(sqlite3_errmsg(db)));
            }

            try
            {
                for (var i = 0; i < args.Length; i++)
                {
                    if (args[i] is long)
                    {
                        sqlite3_bind_int64(statement, i + 1, (long)args[i]);
                    }
                    else
                    {
                        var bytes = Utf8((string)args[i], false);
                        sqlite3_bind_text(statement, i + 1, bytes, bytes.Length, new IntPtr(-1)); // -1: SQLite keeps its own copy
                    }
                }

                var rows = new List<string[]>();
                var columns = sqlite3_column_count(statement);
                while (sqlite3_step(statement) == 100) // 100 = a row is ready
                {
                    var row = new string[columns];
                    for (var c = 0; c < columns; c++)
                    {
                        var pointer = sqlite3_column_text(statement, c);
                        if (pointer != IntPtr.Zero)
                        {
                            var length = sqlite3_column_bytes(statement, c);
                            var buffer = new byte[length];
                            Marshal.Copy(pointer, buffer, 0, length);
                            row[c] = Encoding.UTF8.GetString(buffer);
                        }
                    }

                    rows.Add(row);
                }

                return rows;
            }
            finally
            {
                sqlite3_finalize(statement);
            }
        }

        public void Dispose()
        {
            if (db != IntPtr.Zero)
            {
                sqlite3_close(db);
                db = IntPtr.Zero;
            }
        }
    }
}

namespace PlayniteToolkit
{
    /// <summary>Looks games and pictures up in the LaunchBox Games Database file (LBGDB.sqlite) made by the LaunchBox Metadata add-on.</summary>
    internal static class LaunchBox
    {
        public const string FileName = "LBGDB.sqlite";
        private const string Images = "https://images.launchbox-app.com/";

        /// <summary>The database: ours if we keep one, else the first one any add-on keeps in its data folder.</summary>
        public static string Find(string ownFolder, string extensionsData)
        {
            var own = Path.Combine(ownFolder, FileName);
            if (File.Exists(own))
            {
                return own;
            }

            try
            {
                foreach (var folder in Directory.GetDirectories(extensionsData))
                {
                    var path = Path.Combine(folder, FileName);
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
            }
            catch (Exception)
            {
            }

            return null;
        }

        /// <summary>Games whose name (or an alias) holds the searched words, PC games first; the name shows the platform.</summary>
        public static List<RemoteGame> Search(string path, string name)
        {
            // every run of other characters can be anything: "Half-Life 2: Episode One" finds "Half Life 2 Episode One"
            var words = Regex.Replace(name ?? string.Empty, @"[^\p{L}\p{N}]+", "%").Trim('%');
            var found = new List<RemoteGame>();
            if (words.Length == 0)
            {
                return found;
            }

            using (var db = new SqliteReader(path))
            {
                var pattern = "%" + words + "%";
                var rows = db.Query("SELECT DatabaseID, Name, Platform FROM Games WHERE Name LIKE ?1 OR Aliases LIKE ?1 " +
                                    "ORDER BY (Platform = 'Windows') DESC, length(Name) LIMIT 60", pattern);
                var platforms = new Dictionary<string, string>();
                foreach (var row in rows)
                {
                    found.Add(new RemoteGame { Id = row[0], Name = row[1] ?? row[0] });
                    platforms[row[0]] = row[2];
                }

                found = ImageParsing.BestFirst(found, name);
                foreach (var game in found)
                {
                    string platform;
                    if (platforms.TryGetValue(game.Id, out platform) && !string.IsNullOrEmpty(platform))
                    {
                        game.Name = game.Name + "  (" + platform + ")";
                    }
                }
            }

            return found;
        }

        // the database's picture types for each kind of picture, best first
        private static string[] Types(ImageKind kind)
        {
            switch (kind)
            {
                case ImageKind.Cover:
                    return new[] { "Box - Front", "Box - Front - Reconstructed", "Fanart - Box - Front", "Poster" };
                case ImageKind.Icon:
                    return new[] { "Banner", "Icon", "Square" };
                case ImageKind.Logo:
                    return new[] { "Clear Logo" };
                case ImageKind.Screenshot:
                    return new[] { "Screenshot - Gameplay", "Screenshot - Game Title", "Fanart - Background", "Screenshot - Game Select" };
                default:
                    return new[] { "Fanart - Background", "Screenshot - Gameplay", "Screenshot - Game Title" };
            }
        }

        private static int RegionOrder(string region)
        {
            switch (region)
            {
                case "World": return 0;
                case "North America": return 1;
                case "United States": return 2;
                case "Europe": return 3;
                case null: return 4;
                default: return 5;
            }
        }

        public static List<RemoteImage> GetImages(string path, string id, ImageKind kind)
        {
            var types = Types(kind);
            List<string[]> rows;
            using (var db = new SqliteReader(path))
            {
                rows = db.Query("SELECT FileName, Type, Region FROM GameImages WHERE DatabaseID = ?1", long.Parse(id));
            }

            return rows
                .Where(r => r[0] != null && Array.IndexOf(types, r[1]) >= 0)
                .OrderBy(r => Array.IndexOf(types, r[1]))
                .ThenBy(r => RegionOrder(r[2]))
                .Take(80)
                .Select(r => new RemoteImage
                {
                    Full = Images + r[0],
                    Thumb = Images + r[0],
                    Label = r[1] + (string.IsNullOrEmpty(r[2]) ? string.Empty : " - " + r[2])
                })
                .ToList();
        }
    }
}
