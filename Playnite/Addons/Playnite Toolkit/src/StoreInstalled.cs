using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PlayniteToolkit
{
    /// <summary>What Steam's own records say about installed games: one small appmanifest file per game in each library folder.</summary>
    internal class SteamRecords
    {
        /// <summary>Installed games: app id, then install folder.</summary>
        public readonly Dictionary<string, string> Installed = new Dictionary<string, string>();

        /// <summary>Games with a record that doesn't say installed (still downloading, or unreadable): nothing can be said about these.</summary>
        public readonly HashSet<string> Unclear = new HashSet<string>();

        /// <summary>False when Steam or one of its library folders wasn't there, so a missing record proves nothing.</summary>
        public bool Complete;

        public static SteamRecords Read(string steamFolder)
        {
            var records = new SteamRecords();
            if (string.IsNullOrEmpty(steamFolder) || !Directory.Exists(steamFolder))
            {
                return records;
            }

            records.Complete = true;
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Clean(steamFolder) };
            var list = Path.Combine(Path.Combine(steamFolder, "steamapps"), "libraryfolders.vdf");
            try
            {
                foreach (Match match in Regex.Matches(ReadShared(list), "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase))
                {
                    folders.Add(Clean(match.Groups[1].Value.Replace("\\\\", "\\")));
                }
            }
            catch (Exception)
            {
                records.Complete = false;
            }

            foreach (var folder in folders)
            {
                records.ReadLibrary(Path.Combine(folder, "steamapps"));
            }

            return records;
        }

        private void ReadLibrary(string apps)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(apps, "appmanifest_*.acf");
            }
            catch (Exception)
            {
                Complete = false; // an unplugged drive, or a folder that can't be read
                return;
            }

            if (files.Length > 0 && !Directory.Exists(Path.Combine(apps, "common")))
            {
                Complete = false; // "common" can be a link to another drive that isn't there now
            }

            foreach (var file in files)
            {
                var id = Path.GetFileNameWithoutExtension(file).Substring("appmanifest_".Length);
                try
                {
                    var text = ReadShared(file);
                    int flags;
                    var folder = Value(text, "installdir");
                    if (!int.TryParse(Value(text, "StateFlags"), out flags) || (flags & 4) == 0 || string.IsNullOrEmpty(folder))
                    {
                        Unclear.Add(id); // 4 = fully installed; it stays set while an update waits
                        continue;
                    }

                    var full = Path.Combine(Path.Combine(apps, "common"), folder);
                    if (Directory.Exists(full))
                    {
                        Installed[id] = full;
                    }
                }
                catch (Exception)
                {
                    Unclear.Add(id);
                }
            }
        }

        private static string Value(string text, string key)
        {
            var match = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.Replace("\\\\", "\\") : null;
        }

        private static string Clean(string folder)
        {
            return folder.Replace('/', Path.DirectorySeparatorChar).TrimEnd('\\', '/');
        }

        /// <summary>Steam may have the file open.</summary>
        private static string ReadShared(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }
    }

    /// <summary>Whether an install folder still holds a game, for stores without records the Toolkit can read.</summary>
    internal static class GameFiles
    {
        private static readonly Regex notTheGame = new Regex(@"^(unins|vc_?redist|dxsetup|dxwebsetup|dotnet|ndp\d|oalinst|physx|crash|unitycrash|touchup|cleanup)|uninstall|redist",
            RegexOptions.IgnoreCase);

        /// <summary>True when a program is in the folder, up to four folders deep. Uninstallers and helper installers don't count.</summary>
        public static bool HasProgram(string folder)
        {
            // Windows keeps Store games in a protected folder that is removed when the game is
            if (folder.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return Directory.Exists(folder);
            }

            var level = new List<string> { folder };
            var looked = 0;
            for (var depth = 0; depth <= 4 && level.Count > 0; depth++)
            {
                var next = new List<string>();
                foreach (var place in level)
                {
                    if (++looked > 2000)
                    {
                        return false;
                    }

                    try
                    {
                        if (Directory.GetFiles(place, "*.exe").Any(f => !notTheGame.IsMatch(Path.GetFileName(f))))
                        {
                            return true;
                        }

                        next.AddRange(Directory.GetDirectories(place).Where(d => !notTheGame.IsMatch(Path.GetFileName(d))));
                    }
                    catch (Exception)
                    {
                    }
                }

                level = next;
            }

            return false;
        }

        /// <summary>True when the name is the wanted one, whatever icon or sign stands before or after it (the category may have an icon in front).</summary>
        public static bool SameName(string name, string wanted)
        {
            return string.Equals(Regex.Replace(name ?? string.Empty, @"^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$", string.Empty), wanted, StringComparison.OrdinalIgnoreCase);
        }
    }
}
