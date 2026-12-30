using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace PlayniteToolkit
{
    /// <summary>
    /// The small programs made with KSL Starter Maker (Kryzalin's Simple Launcher). One sits above a Data folder and works
    /// out by itself what to open, so unlike the older wrappers it needs no change when a file in Data gets another ending.
    /// </summary>
    internal static class Starters
    {
        private const string Mark = "SimpleLauncher.Starter"; // written in each one by Starter Maker, whatever its name and icon
        private static readonly string[] Scripts = { ".bat", ".cmd", ".ps1" };
        private static readonly string[] Kinds = { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".bat", ".cmd", ".ps1" };
        private static readonly string[] Menus = { "KSL.exe", "SimpleLauncher.exe", "asuite_x64.exe", "asuite.exe" };

        public static bool Is(string file)
        {
            try
            {
                return !string.IsNullOrEmpty(file) && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(file) &&
                       string.Equals((FileVersionInfo.GetVersionInfo(file).InternalName ?? string.Empty).Trim(), Mark, StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false; // can't be read, so it is treated like any other program
            }
        }

        /// <summary>
        /// What a starter opens, or null. The same order as Finder.Find in the launcher's Starter.cs; change both together.
        /// </summary>
        public static string Opens(string starter)
        {
            var root = Path.GetDirectoryName(starter);
            var name = Path.GetFileNameWithoutExtension(starter);
            var data = Path.Combine(root, "Data");
            return Named(root, name, Scripts) ?? Menu(Path.Combine(data, "Launcher")) ?? Named(data, name, Kinds) ?? Named(data, "Setup", Kinds) ?? Only(data);
        }

        private static string Named(string folder, string name, string[] kinds)
        {
            return kinds.Select(k => Path.Combine(folder, name + k)).FirstOrDefault(File.Exists);
        }

        private static string Menu(string folder)
        {
            var mine = Path.Combine(folder, "KSL.exe");
            if (File.Exists(mine) && (File.Exists(Path.Combine(folder, "KSL.xml")) || File.Exists(Path.Combine(folder, "SimpleLauncher.xml"))))
            {
                return mine;
            }

            var before = Path.Combine(folder, "SimpleLauncher.exe");
            if (File.Exists(before) && File.Exists(Path.Combine(folder, "SimpleLauncher.xml")))
            {
                return before;
            }

            return Named(folder, "asuite_x64", new[] { ".exe" }) ?? Named(folder, "asuite", new[] { ".exe" }) ?? (File.Exists(mine) ? mine : null);
        }

        private static string Only(string data)
        {
            var all = Openable(data);
            return all.Count == 1 ? all[0] : null;
        }

        private static List<string> Openable(string data)
        {
            return !Directory.Exists(data) ? new List<string>() : Directory.GetFiles(data).Where(f => Kinds.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        }

        /// <summary>The program a starter opens; null when that is a menu, a script or an installer.</summary>
        public static string Program(string starter)
        {
            var opens = Opens(starter);
            return opens == null || IsMenu(opens) || !opens.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? null : opens;
        }

        private static bool IsMenu(string file)
        {
            return string.Equals(Path.GetFileName(Path.GetDirectoryName(file)), "Launcher", StringComparison.OrdinalIgnoreCase) && Menus.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>True when a starter opens this program now and still would after it was renamed.</summary>
        public static bool Follows(string starter, string program, string name)
        {
            var opens = Opens(starter);
            var data = Path.Combine(Path.GetDirectoryName(starter), "Data");
            if (opens == null || !Same(opens, program) || !Same(Path.GetDirectoryName(program), data))
            {
                return false;
            }

            var others = Openable(data).Where(f => !Same(f, program)).ToList();
            var bare = Path.GetFileNameWithoutExtension(name);
            foreach (var wanted in new[] { Path.GetFileNameWithoutExtension(starter), "Setup" })
            {
                if (string.Equals(bare, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return true; // an .exe goes before the other kinds
                }

                if (others.Any(f => string.Equals(Path.GetFileNameWithoutExtension(f), wanted, StringComparison.OrdinalIgnoreCase)))
                {
                    return false; // it would open that one instead
                }
            }

            return others.Count == 0;
        }

        /// <summary>True when every one of these is a starter, and there is at least one.</summary>
        public static bool All(ICollection<string> programs)
        {
            return programs.Count > 0 && programs.All(Is);
        }

        /// <summary>The app folder's launcher menu ("Launcher\"), when it has one: never part of the app, so updates leave it alone.</summary>
        public static bool InMenu(string folder, string rel)
        {
            return rel.StartsWith("Launcher\\", StringComparison.OrdinalIgnoreCase) && Menus.Any(m => File.Exists(Path.Combine(folder, "Launcher", m)));
        }

        private static bool Same(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
    }
}
