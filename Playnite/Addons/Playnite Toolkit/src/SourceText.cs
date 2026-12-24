using System;
using System.Text.RegularExpressions;

namespace PlayniteToolkit
{
    /// <summary>
    /// The source of an app as the picker shows it (a kind and a value) and as it is saved ("github:owner/repo").
    /// The saved form is the same as before the picker existed, so nothing has to be converted.
    /// </summary>
    internal static class SourceText
    {
        public const int None = -1; // no source, or one the picker doesn't know
        public const int Hub = 0;
        public const int Winget = 1;
        public const int Paf = 2;
        public const int Page = 3;
        public const int File = 4;
        public const int Choco = 5;
        public const int Steam = 6;
        public const int Self = 7;
        public const int Manual = 8;

        private static readonly string[] Prefixes = { "github:", "winget:", "paf:", "page:", "file:", "choco:", "steam:", "self", "manual" };

        public static readonly string[] Labels = { "GitHub", "Winget", "PortableApps.com", "Web Page", "Download Link", "Chocolatey", "Steam", "Updates Itself", "I Check It Myself" };

        /// <summary>What goes in the box beside each kind.</summary>
        public static readonly string[] Hints =
        {
            "The project's address, or owner/name.",
            "The package id, such as 7zip.7zip.",
            "The app's page on PortableApps.com. Needs 7-Zip to update.",
            "The page that shows the newest version.",
            "A download link that never changes. The version is read from the file.",
            "The package name on chocolatey.org.",
            "The app's Steam page, or its number.",
            "The version is read from the installed program.",
            "You get a reminder when a check is due."
        };

        public static bool HasValue(int kind)
        {
            return kind >= Hub && kind <= Steam;
        }

        /// <summary>The kind's name for the Source column.</summary>
        public static string Label(string source)
        {
            int kind;
            string value;
            string words;
            Split(source, out kind, out value, out words);
            return kind != None ? Labels[kind] : string.IsNullOrWhiteSpace(source) ? "Not Set" : source.Trim();
        }

        public static void Split(string source, out int kind, out string value, out string words)
        {
            kind = None;
            value = words = string.Empty;
            var text = (source ?? string.Empty).Trim();
            for (var i = 0; i < Prefixes.Length; i++)
            {
                if (HasValue(i) ? text.StartsWith(Prefixes[i], StringComparison.OrdinalIgnoreCase) : text.Equals(Prefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    kind = i;
                    value = HasValue(i) ? text.Substring(Prefixes[i].Length).Trim() : string.Empty;
                    break;
                }
            }

            var arrow = kind == Page ? value.IndexOf('>') : -1;
            if (arrow >= 0)
            {
                words = value.Substring(arrow + 1).Trim();
                value = value.Substring(0, arrow).Trim();
            }
        }

        /// <summary>The text to save. Pasted addresses are brought into the saved form.</summary>
        public static string Join(int kind, string value, string words)
        {
            if (kind == None)
            {
                return string.Empty;
            }

            if (!HasValue(kind))
            {
                return Prefixes[kind];
            }

            value = Clean(kind, value);
            words = (words ?? string.Empty).Trim();
            return Prefixes[kind] + value + (kind == Page && words.Length > 0 ? " > " + words : string.Empty);
        }

        private static string Clean(int kind, string value)
        {
            value = (value ?? string.Empty).Trim();
            if (value.StartsWith(Prefixes[kind], StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(Prefixes[kind].Length).Trim(); // typed the old way
            }

            if (kind == Hub)
            {
                var address = Regex.Match(value, @"^(?:https?://)?(?:www\.)?github\.com/([^/\s?#]+/[^/\s?#]+)", RegexOptions.IgnoreCase);
                value = Regex.Replace(address.Success ? address.Groups[1].Value : value.Trim('/'), @"\.git$", string.Empty, RegexOptions.IgnoreCase);
            }
            else if (kind == Paf)
            {
                value = PafFiles.Page(value) ?? value;
            }
            else if (kind == Steam)
            {
                var number = Regex.Match(value, @"/app/(\d+)");
                value = number.Success ? number.Groups[1].Value : value;
            }
            else if (kind == Choco)
            {
                value = Regex.Replace(value, @"^https?://(?:community\.)?chocolatey\.org/packages/([^/\s?#]+).*$", "$1", RegexOptions.IgnoreCase);
            }
            else if ((kind == Page || kind == File) && value.Length > 0 && !Regex.IsMatch(value, @"^[a-z][a-z0-9+.\-]*://", RegexOptions.IgnoreCase))
            {
                value = "https://" + value;
            }

            return value;
        }

        /// <summary>Why this can't work as a source, or null when it looks right.</summary>
        public static string Problem(int kind, string value)
        {
            if (!HasValue(kind))
            {
                return null;
            }

            value = Clean(kind, value);
            if (value.Length == 0)
            {
                return "The box beside " + Labels[kind] + " is empty.";
            }

            Uri uri;
            switch (kind)
            {
                case Hub:
                    return Regex.IsMatch(value, @"^[\w.\-]+/[\w.\-]+$") ? null : "A GitHub project looks like ShareX/ShareX.";
                case Winget:
                    return Regex.IsMatch(value, @"[\w\-]\.[\w\-]") || Regex.IsMatch(value, @"^[A-Z0-9]{12,14}$") ? null : "A Winget id looks like 7zip.7zip.";
                case Paf:
                    return PafFiles.Page(value) != null ? null : "A PortableApps.com page looks like internet/filezilla_portable.";
                case Page:
                case File:
                    return Uri.TryCreate(value, UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http") && uri.Host.IndexOf('.') > 0
                        ? null : "This needs a full web address, starting with https://.";
                case Choco:
                    return Regex.IsMatch(value, @"^[\w.\-]+$") ? null : "A Chocolatey package name has no spaces.";
                default:
                    return Regex.IsMatch(value, @"^\d+$") ? null : "Use the app's Steam page, or the number in its address.";
            }
        }
    }
}
