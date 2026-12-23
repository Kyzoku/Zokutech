using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;

namespace PlayniteToolkit
{
    /// <summary>
    /// Works out what a game link points to, from its address alone.
    /// Themes use these through {PluginConverter Plugin=PlayniteToolkit, Converter=...}.
    /// </summary>
    public static class LinkInfo
    {
        /// <summary>True for local files/folders: {InstallDir}\..., D:\..., \\server\..., %VAR%\..., file:///...</summary>
        public static bool IsLocal(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            var u = url.Trim();
            return u.StartsWith("{") ||
                   u.StartsWith("%") ||
                   u.StartsWith("\\\\") ||
                   u.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ||
                   Regex.IsMatch(u, @"^[A-Za-z]:[\\/]");
        }

        /// <summary>Folder, Pdf, Image, Video, Audio, Archive, Disc, Document, Spreadsheet, Text, Web page,
        /// Program, Ebook, File (other local file) or Web (not a local path).</summary>
        public static string Kind(string url)
        {
            if (!IsLocal(url))
            {
                return "Web";
            }

            var u = url.Trim();
            if (u.EndsWith("\\") || u.EndsWith("/"))
            {
                return "Folder";
            }

            var cut = Math.Max(u.LastIndexOf('\\'), u.LastIndexOf('/'));
            var last = cut >= 0 ? u.Substring(cut + 1) : u;
            var dot = last.LastIndexOf('.');
            if (dot <= 0 || dot == last.Length - 1)
            {
                return "Folder"; // no extension: almost always a folder
            }

            var ext = last.Substring(dot + 1).ToLowerInvariant();
            if (!Regex.IsMatch(ext, "^[a-z0-9]{1,5}$"))
            {
                return "Folder"; // e.g. "Mass Effect 2.Legendary Edition" style folder names
            }

            switch (ext)
            {
                case "pdf":
                    return "Pdf";
                case "jpg": case "jpeg": case "png": case "gif": case "bmp": case "webp": case "tif": case "tiff": case "svg":
                    return "Image";
                case "mp4": case "mkv": case "avi": case "mov": case "wmv": case "webm": case "flv": case "m4v":
                    return "Video";
                case "mp3": case "flac": case "wav": case "ogg": case "m4a": case "aac": case "wma": case "opus":
                    return "Audio";
                case "zip": case "rar": case "7z": case "tar": case "gz":
                    return "Archive";
                case "iso": case "bin": case "cue": case "img": case "mdf": case "chd":
                    return "Disc";
                case "doc": case "docx": case "odt": case "rtf":
                    return "Document";
                case "xls": case "xlsx": case "ods": case "csv":
                    return "Spreadsheet";
                case "txt": case "nfo": case "md": case "log": case "ini": case "cfg":
                    return "Text";
                case "htm": case "html": case "url": case "mht":
                    return "Web page";
                case "exe": case "bat": case "cmd": case "lnk": case "msi": case "ps1":
                    return "Program";
                case "epub": case "mobi": case "cbz": case "cbr": case "azw3": case "chm":
                    return "Ebook";
                default:
                    return "File";
            }
        }

        /// <summary>IcoFont character (the icon font Playnite ships) for the link's kind.</summary>
        public static string Glyph(string url)
        {
            switch (Kind(url))
            {
                case "Folder": return "\uec5b";      // ui-folder
                case "Pdf": return "\ueb1e";         // file-pdf
                case "Image": return "\ueb16";       // file-image
                case "Video": return "\ueb2c";       // file-video
                case "Audio": return "\ueb09";       // file-audio
                case "Archive": return "\ueb30";     // file-zip
                case "Disc": return "\ueb17";        // file-iso
                case "Document": return "\ueb2f";    // file-word
                case "Spreadsheet": return "\ueb27"; // file-spreadsheet
                case "Text": return "\ueb2a";        // file-text
                case "Web page": return "\ueb15";    // file-html5
                case "Program": return "\ueb11";     // file-exe
                case "Ebook": return "\uef0f";       // ebook
                case "File": return "\ueb12";        // file-file
                default: return "\uef71";            // link
            }
        }
    }

    /// <summary>Url -> "Files" for local files/folders, otherwise null. Used to sort links into the File Links row.</summary>
    public class LinkRowConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return LinkInfo.IsLocal(value as string) ? "Files" : null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>The selected game -> false when it has nothing Play can run (no play action and no store add-on to launch it).</summary>
    public class HasPlayActionConverter : IValueConverter
    {
        /// <summary>The game itself, also when the theme hands over Playnite's own wrapper around it.</summary>
        internal static Playnite.SDK.Models.Game GameOf(object value)
        {
            var game = value as Playnite.SDK.Models.Game;
            if (game == null && value != null)
            {
                var inner = value.GetType().GetProperty("Game");
                game = inner == null ? null : inner.GetValue(value, null) as Playnite.SDK.Models.Game;
            }

            return game;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            try
            {
                var game = GameOf(value);
                if (game == null)
                {
                    return true;
                }

                if (game.PluginId != Guid.Empty && game.IncludeLibraryPluginAction)
                {
                    return true;
                }

                if (game.GameActions != null)
                {
                    foreach (var action in game.GameActions)
                    {
                        if (action != null && action.IsPlayAction)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>Url -> kind name (Folder, Pdf, Image, ... , Web).</summary>
    public class LinkKindConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return LinkInfo.Kind(value as string);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>Url -> IcoFont character for that kind of file (use with FontFamily="{DynamicResource FontIcoFont}").</summary>
    public class LinkGlyphConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return LinkInfo.Glyph(value as string);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>The selected game -> true for an app (a category containing "Apps ("), so a theme can say Run instead of Play.</summary>
    public class IsAppConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            try
            {
                var game = HasPlayActionConverter.GameOf(value);
                return game != null && AppUpdates.IsApp(game);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
