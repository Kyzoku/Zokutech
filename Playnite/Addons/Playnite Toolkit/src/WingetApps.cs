using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Installed Winget apps: closing them before an update, and asking the program itself whether it is updated.</summary>
    internal partial class AppUpdates
    {
        /// <summary>True when Winget installs updates of this entry here, so the app has to be closed first.</summary>
        private static bool InstallsHere(State state, Game game)
        {
            return game.IsInstalled && !state.ByUniGetUI;
        }

        /// <summary>
        /// The folder an installed app's program runs from. Null when it isn't known, when other programs are in it too
        /// (Program Files itself, Windows), or when Playnite is in it.
        /// </summary>
        private string AppFolder(Game game)
        {
            try
            {
                var program = ProgramOf(game);
                var folder = program == null ? null : Path.GetDirectoryName(Path.GetFullPath(program));
                return folder == null || IsSharedFolder(folder, SharedFolders()) || PortableFiles.Inside(api.Paths.ApplicationPath, folder) ? null : folder;
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't find the folder of " + game.Name + ": " + ex.Message);
                return null;
            }
        }

        private static List<string> SharedFolders()
        {
            var shared = new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)", "CommonProgramW6432", "CommonProgramFiles", "CommonProgramFiles(x86)", "ProgramData", "APPDATA", "LOCALAPPDATA", "USERPROFILE" }
                .Select(Environment.GetEnvironmentVariable).Where(p => !string.IsNullOrEmpty(p)).ToList();
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(local))
            {
                shared.Add(Path.Combine(local, "Programs"));
                shared.Add(Path.Combine(local, "Microsoft", "WindowsApps"));
                shared.Add(Path.Combine(local, "Microsoft", "WinGet", "Links"));
            }

            return shared;
        }

        /// <summary>True for a drive, a folder that apps share, any folder above one, and everything in Windows' own.</summary>
        internal static bool IsSharedFolder(string folder, IEnumerable<string> shared)
        {
            var windows = Environment.GetEnvironmentVariable("SystemRoot");
            return Path.GetDirectoryName(folder) == null || shared.Any(s => PortableFiles.Inside(s, folder)) ||
                   (!string.IsNullOrEmpty(windows) && PortableFiles.Inside(folder, windows));
        }

        /// <summary>What runs from a folder and was started by the user; services are left to the installer.</summary>
        private static List<Process> RunningMine(string root)
        {
            int mine;
            using (var me = Process.GetCurrentProcess())
            {
                mine = me.SessionId;
            }

            var found = new List<Process>();
            foreach (var process in RunningFrom(root))
            {
                var ours = false;
                try
                {
                    ours = process.SessionId == mine;
                }
                catch (Exception)
                {
                    // it just ended
                }

                if (ours)
                {
                    found.Add(process);
                }
                else
                {
                    process.Dispose();
                }
            }

            return found;
        }

        /// <summary>The program's version as the entry writes it, or null.</summary>
        private static string Real(ProgramVersion program, Found found)
        {
            return program == null ? null : WriteLike(program.Raw, found.OldVersion, found.NewVersion);
        }

        /// <summary>
        /// True when the program still has the version from before the update. Winget only repeats what an installer wrote
        /// in Windows' list, and one that couldn't replace a running program writes the new version there all the same.
        /// </summary>
        internal static bool IsOldVersion(string real, string oldVersion, string newVersion)
        {
            return Numbers(real).Count > 1 && CompareNumbers(Bare(real), Bare(newVersion)) < 0 && CompareNumbers(Bare(real), Bare(oldVersion)) == 0;
        }

        /// <summary>For a program file that is the same as before: true when its version is a real, older one and not some number of its own.</summary>
        internal static bool IsOlderVersion(string real, string oldVersion, string newVersion)
        {
            var has = Numbers(real);
            var wants = Numbers(newVersion);
            return IsOldVersion(real, oldVersion, newVersion) ||
                   (has.Count > 1 && has.Count == wants.Count && has[0] == wants[0] && CompareNumbers(Bare(real), Bare(newVersion)) < 0);
        }

        /// <summary>The old version when Winget says an app is updated but its program isn't; null when all is well or it can't be told.</summary>
        private string StillOld(Game game, App app, Found found)
        {
            if (game == null || !game.IsInstalled || WingetPackages(app.Source).Count != 1)
            {
                return null; // of several packages, the program shows only one
            }

            var real = Real(ReadProgram(game, found.OldVersion, found.NewVersion), found);
            return real != null && IsOldVersion(real, found.OldVersion, found.NewVersion) ? real : null;
        }
    }
}
