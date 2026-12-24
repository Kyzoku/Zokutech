using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Each app can have one file that exists only while it is installed. At every Playnite start the Toolkit looks for it:
    /// found means installed, gone means not installed (with a notification), and an app that moved is offered a fix.
    /// </summary>
    internal partial class AppUpdates
    {
        private class InstalledState
        {
            public Dictionary<Guid, string> Files = new Dictionary<Guid, string>();
            public List<Guid> Gone = new List<Guid>(); // already reported as gone, so the notice comes once
        }

        private class MovedApp
        {
            public Guid Id;
            public string Name;
            public string OldFile;
            public string NewFile;
            public CheckBox Tick;
        }

        private class InstallEntry
        {
            public string Name;
            public string Location;
            public string Icon;
        }

        private class InstalledResult
        {
            public int Checked;
            public int Missing;
            public List<string> NewlyGone = new List<string>();
            public List<string> NewlyGoneGames = new List<string>();
            public List<Guid> GoneGameIds = new List<Guid>();
            public List<string> GoneGameFiles = new List<string>();
            public List<string> NewlyInstalled = new List<string>(); // store games marked installed again
            public List<Guid> NewlyInstalledIds = new List<Guid>();
            public Dictionary<Guid, string> Folders = new Dictionary<Guid, string>(); // install folders to fill in
            public SteamRecords Steam;
            public List<MovedApp> Moved = new List<MovedApp>();
        }

        /// <summary>Opens the Toolkit on the Apps screen; set by the plugin.</summary>
        public Action OpenApps;

        /// <summary>The filter the Apps screen starts on once (then back to All).</summary>
        public static int StartFilter;

        private static readonly object installedLock = new object();
        private int checkingInstalled;

        private string InstalledFilePath
        {
            get { return Path.Combine(Path.GetDirectoryName(stateFile), "app-installed.json"); }
        }

        private InstalledState LoadInstalled()
        {
            lock (installedLock)
            {
                try
                {
                    if (Present(InstalledFilePath))
                    {
                        return JsonConvert.DeserializeObject<InstalledState>(Util.ReadText(InstalledFilePath)) ?? new InstalledState();
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: couldn't read app-installed.json");
                }

                return new InstalledState();
            }
        }

        private volatile Dictionary<Guid, string> watched = new Dictionary<Guid, string>();
        private readonly Dictionary<Guid, int> corrections = new Dictionary<Guid, int>();

        /// <summary>When another add-on (or anything) flips an app's installed state against its file, puts it back.</summary>
        public void WatchInstalled()
        {
            watched = new Dictionary<Guid, string>(LoadInstalled().Files);
            api.Database.Games.ItemUpdated += (s, e) =>
            {
                try
                {
                    var files = watched;
                    var ids = new List<Guid>();
                    foreach (var update in e.UpdatedItems)
                    {
                        if (update.OldData != null && update.NewData != null && update.OldData.IsInstalled != update.NewData.IsInstalled
                            && files.ContainsKey(update.NewData.Id))
                        {
                            ids.Add(update.NewData.Id);
                        }
                    }

                    if (ids.Count > 0 && Application.Current != null)
                    {
                        Application.Current.Dispatcher.BeginInvoke(new Action(() => CorrectInstalled(ids)));
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: installed watch failed");
                }
            };
        }

        private void CorrectInstalled(List<Guid> ids)
        {
            var files = watched;
            var changed = new List<Game>();
            foreach (var id in ids)
            {
                string file;
                var game = api.Database.Games.Get(id);
                if (game == null || !files.TryGetValue(id, out file))
                {
                    continue;
                }

                var there = PathExists(file);
                if (game.IsInstalled == there)
                {
                    continue;
                }

                int count;
                corrections.TryGetValue(id, out count);
                if (count >= 5)
                {
                    continue; // something keeps changing it; stop fighting it this session
                }

                corrections[id] = count + 1;
                game.IsInstalled = there;
                changed.Add(game);
                Util.Log("Installed check: put " + game.Name + " back to " + (there ? "installed" : "not installed")
                    + " (something else had changed it)");
            }

            if (changed.Count > 0)
            {
                api.Database.Games.Update(changed);
            }
        }

        private void SaveInstalled(InstalledState state)
        {
            watched = new Dictionary<Guid, string>(state.Files);
            lock (installedLock)
            {
                Util.WriteText(InstalledFilePath, JsonConvert.SerializeObject(state, Formatting.Indented));
            }
        }

        /// <summary>Playnite is a 32-bit program, so Windows sends its System32 lookups to SysWOW64. This looks in the real System32 through Sysnative.</summary>
        internal static string Native(string path)
        {
            try
            {
                if (!Environment.Is64BitOperatingSystem || Environment.Is64BitProcess || string.IsNullOrEmpty(path))
                {
                    return path;
                }

                var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                var system = Path.Combine(windows, "System32") + "\\";
                if (!path.StartsWith(system, StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }

                var rest = path.Substring(system.Length);
                var kept = new[] { "catroot\\", "catroot2\\", "driverstore\\", "drivers\\etc\\", "logfiles\\", "spool\\" };
                if (kept.Any(k => rest.StartsWith(k, StringComparison.OrdinalIgnoreCase)))
                {
                    return path;
                }

                return Path.Combine(windows, "Sysnative", rest);
            }
            catch (Exception)
            {
                return path;
            }
        }

        /// <summary>True when the file or folder is there, looking where a 64-bit program would.</summary>
        internal static bool Present(string path)
        {
            try
            {
                var real = Native(path);
                return File.Exists(real) || Directory.Exists(real);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>True when the file or folder is there. A font missing from Windows\Fonts also counts if it is in the user's own Fonts folder.</summary>
        internal static bool PathExists(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }

                var full = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                if (Present(full) || Present(full))
                {
                    return true;
                }

                var windowsFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
                var folder = (Path.GetDirectoryName(full) ?? string.Empty).TrimEnd('\\');
                if (string.Equals(folder, windowsFonts, StringComparison.OrdinalIgnoreCase))
                {
                    var userFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft\\Windows\\Fonts");
                    return Present(Path.Combine(userFonts, Path.GetFileName(full)));
                }
            }
            catch (Exception)
            {
            }

            return false;
        }

        private string ExpandFor(Game game, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            try
            {
                text = api.ExpandGameVariables(game, text);
            }
            catch (Exception)
            {
            }

            return Environment.ExpandEnvironmentVariables(text).Trim().Trim('"');
        }

        /// <summary>The full path of a file play action, or null.</summary>
        private string ActionFile(Game game, GameAction action)
        {
            try
            {
                var path = ExpandFor(game, action.Path);
                if (string.IsNullOrWhiteSpace(path))
                {
                    return null;
                }

                if (!Path.IsPathRooted(path))
                {
                    var folder = ExpandFor(game, string.IsNullOrEmpty(action.WorkingDir) ? game.InstallDirectory : action.WorkingDir);
                    if (string.IsNullOrEmpty(folder))
                    {
                        return null;
                    }

                    path = Path.Combine(folder, path);
                }

                return Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>For a portable app whose root .exe is a wrapper, the real program in its Data folder; otherwise the file itself.</summary>
        private static string RealProgram(string file, ref string from)
        {
            try
            {
                var data = Path.Combine(Path.GetDirectoryName(file), "Data");
                if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Present(data))
                {
                    return file;
                }

                var same = Path.Combine(data, Path.GetFileName(file));
                if (Present(same))
                {
                    from += " (Data folder)";
                    return same;
                }

                var programs = Directory.GetFiles(data, "*.exe");
                if (programs.Length == 1)
                {
                    from += " (Data folder)";
                    return programs[0];
                }
            }
            catch (Exception)
            {
            }

            return file;
        }

        /// <summary>Programs in Windows' installed list (both 64- and 32-bit, all users and this user).</summary>
        private static List<InstallEntry> InstallEntries()
        {
            var list = new List<InstallEntry>();
            var places = new[]
            {
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.LocalMachine, RegistryView.Registry64),
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.LocalMachine, RegistryView.Registry32),
                new KeyValuePair<RegistryHive, RegistryView>(RegistryHive.CurrentUser, RegistryView.Registry64)
            };
            foreach (var place in places)
            {
                try
                {
                    using (var root = RegistryKey.OpenBaseKey(place.Key, place.Value))
                    using (var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (uninstall == null)
                        {
                            continue;
                        }

                        foreach (var name in uninstall.GetSubKeyNames())
                        {
                            using (var key = uninstall.OpenSubKey(name))
                            {
                                if (key == null)
                                {
                                    continue;
                                }

                                var display = key.GetValue("DisplayName") as string;
                                if (string.IsNullOrWhiteSpace(display))
                                {
                                    continue;
                                }

                                var icon = (key.GetValue("DisplayIcon") as string ?? string.Empty).Trim();
                                icon = Regex.Replace(icon, @",\s*-?\d+$", string.Empty).Trim('"');
                                list.Add(new InstallEntry
                                {
                                    Name = display,
                                    Location = (key.GetValue("InstallLocation") as string ?? string.Empty).Trim().Trim('"'),
                                    Icon = icon
                                });
                            }
                        }
                    }
                }
                catch (Exception)
                {
                }
            }

            return list;
        }

        /// <summary>Windows' name for a program matches the app: the same, or the same plus a version ("7-Zip 24.08 (x64)").</summary>
        private static bool SameProgram(string windowsName, string appName)
        {
            var a = Plain(windowsName);
            var b = Plain(appName);
            return b.Length >= 3 && (a == b || (a.StartsWith(b) && b.Length >= 4));
        }

        /// <summary>A file that shows the app is installed, and where the guess came from; null if there's no good guess.</summary>
        private string SuggestInstalledFile(Game game, List<InstallEntry> entries, out string from)
        {
            from = string.Empty;
            if (game.GameActions != null)
            {
                string missing = null;
                foreach (var action in game.GameActions.Where(a => a.Type == GameActionType.File && a.IsPlayAction))
                {
                    var file = PlayFile(game, action);
                    if (file != null && Present(file))
                    {
                        from = "Play action";
                        return RealProgram(file, ref from);
                    }

                    if (file != null && missing == null)
                    {
                        missing = file;
                    }
                }

                if (missing != null)
                {
                    from = "Play action (missing now)";
                    return missing;
                }
            }

            foreach (var entry in entries.Where(e => SameProgram(e.Name, game.Name)))
            {
                if (entry.Icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Present(entry.Icon))
                {
                    from = "Windows install list";
                    return entry.Icon;
                }

                if (entry.Location.Length > 0 && Present(entry.Location))
                {
                    from = "Windows install list (folder)";
                    return entry.Location;
                }
            }

            var folder = ExpandFor(game, game.InstallDirectory);
            if (!string.IsNullOrEmpty(folder) && Present(folder))
            {
                from = "Install folder";
                return folder;
            }

            return null;
        }

        /// <summary>Where a missing file went, if Windows' installed list or a similarly named folder next to the old one has it.</summary>
        private string FindMoved(Game game, string oldPath, List<InstallEntry> entries)
        {
            try
            {
                var old = Environment.ExpandEnvironmentVariables(oldPath.Trim().Trim('"'));
                var isFolder = !Path.HasExtension(old);
                var oldFolder = isFolder ? old.TrimEnd('\\') : Path.GetDirectoryName(old);
                var fileName = Path.GetFileName(old);
                if (oldFolder == null || oldFolder.IndexOf("\\Fonts", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return null;
                }

                if (IsApp(game) && Plain(game.Name) == "playnite")
                {
                    // the one place that is certain: this Playnite is running
                    var here = api.Paths.ApplicationPath.TrimEnd('\\');
                    var above = Path.GetDirectoryName(here);
                    var start = above == null ? null : Path.Combine(above, "Playnite.exe"); // the starter beside a Data folder
                    var own = start != null && Present(start) ? start : Path.Combine(here, "Playnite.DesktopApp.exe");
                    return isFolder ? Path.GetDirectoryName(own) : Present(own) ? own : null;
                }

                // a portable app's real program is in Data\, so its own folder is one up
                var appFolder = string.Equals(Path.GetFileName(oldFolder), "Data", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetDirectoryName(oldFolder) : oldFolder;
                var inData = !string.Equals(appFolder, oldFolder, StringComparison.OrdinalIgnoreCase);

                var places = new List<string>();
                foreach (var entry in entries.Where(e => SameProgram(e.Name, game.Name)))
                {
                    if (entry.Location.Length > 0)
                    {
                        places.Add(entry.Location.TrimEnd('\\'));
                    }

                    if (entry.Icon.Length > 0 && Path.IsPathRooted(entry.Icon))
                    {
                        places.Add(Path.GetDirectoryName(entry.Icon));
                    }
                }

                // "Sample Player 1" renamed to "Sample Player 2" in the same parent folder
                var parent = appFolder == null ? null : Path.GetDirectoryName(appFolder);
                var stem = Regex.Replace(Plain(Path.GetFileName(appFolder)), @"\d+$", string.Empty);
                if (IsApp(game) && parent != null && stem.Length >= 4 && Present(parent)) // only apps: for games a similar folder name is too loose a match
                {
                    places.AddRange(Directory.GetDirectories(parent).Where(d => Plain(Path.GetFileName(d)).StartsWith(stem)));
                }

                foreach (var place in places.Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (string.Equals(place, appFolder, StringComparison.OrdinalIgnoreCase) || !Present(place))
                    {
                        continue;
                    }

                    if (isFolder)
                    {
                        return place;
                    }

                    var tries = inData
                        ? new[] { Path.Combine(place, "Data", fileName), Path.Combine(place, fileName) }
                        : new[] { Path.Combine(place, fileName), Path.Combine(place, "Data", fileName) };
                    var hit = tries.FirstOrDefault(Present);
                    if (hit != null)
                    {
                        return hit;
                    }
                }

                // switched to a Microsoft Store style package (PowerShell, Oh My Posh): Windows keeps a command with the same name
                var command = isFolder || !IsApp(game) || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? null
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", fileName);
                if (command != null && Present(command))
                {
                    return command;
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't look for a moved app");
            }

            return null;
        }

        /// <summary>Runs a change on Playnite's own thread.</summary>
        private static void OnUi(Action action)
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                app.Dispatcher.Invoke(action);
            }
        }

        /// <summary>A play action's file, or null for one Windows finds by itself ("explorer.exe" and the like).</summary>
        private string PlayFile(Game game, GameAction action)
        {
            var raw = ExpandFor(game, action.Path);
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            var file = ActionFile(game, action);
            if (file == null || Path.IsPathRooted(raw) || raw.IndexOf('\\') >= 0 || Present(file))
            {
                return file;
            }

            // a bare name missing from the game's folder: if Windows has it, it's a system tool, so nothing to check
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return Present(Path.Combine(windows, raw)) || Present(Path.Combine(windows, "System32", raw)) ? null : file;
        }

        /// <summary>What to look for when no installed file was chosen: the play action's file, else the install folder. Null when there's nothing safe to check.</summary>
        private string DerivedFile(Game game)
        {
            if (game.GameActions != null)
            {
                if (game.GameActions.Any(a => a.Type == GameActionType.Emulator))
                {
                    return RomFile(game); // an emulated game is checked by its ROM; null (left alone) when it has none
                }

                foreach (var action in game.GameActions.Where(a => a.Type == GameActionType.File && a.IsPlayAction))
                {
                    var file = PlayFile(game, action);
                    if (file != null)
                    {
                        return file;
                    }
                }
            }

            var rom = RomFile(game);
            if (rom != null)
            {
                return rom;
            }

            var folder = ExpandFor(game, game.InstallDirectory);
            return string.IsNullOrEmpty(folder) || !Path.IsPathRooted(folder) ? null : folder;
        }

        /// <summary>The game's ROM (Installation tab): the first one that exists, else the first one listed. Null when there are none.</summary>
        internal string RomFile(Game game)
        {
            if (game.Roms == null || game.Roms.Count == 0)
            {
                return null;
            }

            string first = null;
            foreach (var rom in game.Roms)
            {
                var path = ExpandFor(game, rom.Path);
                if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path))
                {
                    continue;
                }

                if (first == null)
                {
                    first = path;
                }

                if (PathExists(path))
                {
                    return path;
                }
            }

            return first;
        }

        /// <summary>Looks at every app, and every game no store add-on manages, and sets Playnite's installed state to match.</summary>
        private InstalledResult CheckInstalled()
        {
            var result = new InstalledResult();
            var state = LoadInstalled();
            List<InstallEntry> entries = null;
            var setInstalled = new Dictionary<Guid, bool>();
            foreach (var game in api.Database.Games.ToList())
            {
                var app = IsApp(game);
                string file;
                var chosen = state.Files.TryGetValue(game.Id, out file);
                if (!chosen)
                {
                    if (!app && game.PluginId != Guid.Empty)
                    {
                        // Steam, GOG and the rest: by Steam's records or the install folder
                        CheckStoreFolder(game, state, result, setInstalled);
                        continue;
                    }

                    file = DerivedFile(game);
                    if (file == null)
                    {
                        continue;
                    }
                }

                var pair = new KeyValuePair<Guid, string>(game.Id, file);
                result.Checked++;
                if (PathExists(pair.Value))
                {
                    state.Gone.Remove(game.Id);
                    if (!game.IsInstalled)
                    {
                        setInstalled[game.Id] = true;
                    }

                    continue;
                }

                if (!DriveThere(pair.Value))
                {
                    continue; // the drive isn't there (unplugged or offline), so nothing can be said about this one
                }

                if (entries == null && app)
                {
                    entries = InstallEntries();
                }

                var moved = app ? FindMoved(game, pair.Value, entries) : null;
                if (moved != null)
                {
                    result.Moved.Add(new MovedApp { Id = game.Id, Name = game.Name, OldFile = pair.Value, NewFile = moved });
                    continue;
                }

                result.Missing++;
                if (game.IsInstalled)
                {
                    // only a change from installed to not installed is news; already-uninstalled entries stay quiet
                    setInstalled[game.Id] = false;
                    (app ? result.NewlyGone : result.NewlyGoneGames).Add(game.Name);
                    if (!app)
                    {
                        result.GoneGameIds.Add(game.Id);
                        result.GoneGameFiles.Add(game.Name + ":  " + file);
                    }
                }

                if (!state.Gone.Contains(game.Id))
                {
                    state.Gone.Add(game.Id);
                }
            }

            SaveInstalled(state);
            if (setInstalled.Count > 0)
            {
                OnUi(() =>
                {
                    var changed = new List<Game>();
                    foreach (var pair in setInstalled)
                    {
                        var game = api.Database.Games.Get(pair.Key);
                        if (game != null)
                        {
                            game.IsInstalled = pair.Value;
                            string folder;
                            if (pair.Value && result.Folders.TryGetValue(game.Id, out folder))
                            {
                                game.InstallDirectory = folder;
                            }

                            changed.Add(game);
                            Util.Log("Installed check: " + game.Name + (pair.Value ? " is installed" : " is not installed"));
                        }
                    }

                    api.Database.Games.Update(changed);
                });
            }

            try
            {
                OnUi(() => SyncInstalledCategory(null));
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't update the Installed Games category");
            }

            Util.Log("Installed check: " + result.Checked + " entries, " + result.Missing + " missing, " + result.Moved.Count + " moved");
            return result;
        }

        /// <summary>At Playnite start, in the background; notifications say what changed.</summary>
        public void CheckInstalledInBackground()
        {
            if (Interlocked.CompareExchange(ref checkingInstalled, 1, 0) != 0)
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    var result = CheckInstalled();
                    AutoTasks.Ran(AutoTasks.Installed);
                    if (result.NewlyGone.Count > 0)
                    {
                        api.Notifications.Add(new NotificationMessage("toolkit-app-gone-" + DateTime.Now.Ticks,
                            "Playnite Toolkit: " + result.NewlyGone.Count + (result.NewlyGone.Count == 1 ? " app is" : " apps are")
                            + " no longer installed: " + string.Join(", ", result.NewlyGone.Take(5).ToArray())
                            + (result.NewlyGone.Count > 5 ? " and more" : string.Empty) + ". Click to open the Apps screen.",
                            NotificationType.Info, () =>
                            {
                                if (OpenApps != null)
                                {
                                    OpenApps();
                                }
                            }));
                    }

                    if (result.NewlyInstalled.Count > 0)
                    {
                        var back = result.NewlyInstalled;
                        var backIds = result.NewlyInstalledIds;
                        api.Notifications.Add(new NotificationMessage("toolkit-game-back-" + DateTime.Now.Ticks,
                            "Playnite Toolkit: marked " + back.Count + (back.Count == 1 ? " game" : " games") + " installed: "
                            + string.Join(", ", back.Take(5).ToArray()) + (back.Count > 5 ? " and more" : string.Empty) + ". Click to select "
                            + (back.Count == 1 ? "it." : "them."),
                            NotificationType.Info, () =>
                            {
                                try
                                {
                                    api.MainView.SelectGames(backIds);
                                }
                                catch (Exception ex)
                                {
                                    logger.Warn(ex, "Playnite Toolkit: couldn't select the installed games");
                                }
                            }));
                    }

                    if (result.NewlyGoneGames.Count > 0)
                    {
                        var names = result.NewlyGoneGames;
                        var ids = result.GoneGameIds;
                        var missing = result.GoneGameFiles;
                        api.Notifications.Add(new NotificationMessage("toolkit-game-gone-" + DateTime.Now.Ticks,
                            "Playnite Toolkit: " + names.Count + (names.Count == 1 ? " game is" : " games are")
                            + " no longer installed: " + string.Join(", ", names.Take(5).ToArray())
                            + (names.Count > 5 ? " and more" : string.Empty) + ". Click for details.",
                            NotificationType.Info, () =>
                            {
                                api.Dialogs.ShowMessage("No longer installed:\n\n"
                                    + string.Join("\n", missing.ToArray())
                                    + "\n\nIf one is wrong, right-click it, then Playnite Toolkit, then Set Installed File...", ToolkitPlugin.Title);
                                try
                                {
                                    api.MainView.SelectGames(ids);
                                }
                                catch (Exception ex)
                                {
                                    logger.Warn(ex, "Playnite Toolkit: couldn't select the uninstalled games");
                                }
                            }));
                    }

                    if (result.Moved.Count > 0)
                    {
                        var moved = result.Moved;
                        api.Notifications.Add(new NotificationMessage("toolkit-app-moved-" + DateTime.Now.Ticks,
                            "Playnite Toolkit: " + moved.Count + (moved.Count == 1 ? " app seems" : " apps seem") + " to have moved. Click to review.",
                            NotificationType.Info, () => ReviewMoved(moved)));
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: installed check failed");
                }
                finally
                {
                    Interlocked.Exchange(ref checkingInstalled, 0);
                }
            });
        }

        /// <summary>The gear menu's Check Installed Apps: what is gone or moved, then versions that look wrong.</summary>
        private void CheckInstalledApps()
        {
            CheckInstalledNow();
            CheckPortableVersions();
        }

        /// <summary>Marks apps and games whose files are gone as not installed.</summary>
        public void CheckInstalledNow()
        {
            var result = CheckInstalled();
            if (result.Moved.Count > 0)
            {
                ReviewMoved(result.Moved);
            }

            Toast.Show(api, "Checked " + result.Checked + " apps and games: "
                + (result.Checked - result.Missing - result.Moved.Count) + " installed, " + result.Missing + " not installed"
                + (result.Moved.Count > 0 ? ", " + result.Moved.Count + " moved" : string.Empty) + "."
                + Gone("\nMarked installed: ", result.NewlyInstalled)
                + Gone("\nNo longer installed: ", result.NewlyGone.Concat(result.NewlyGoneGames).ToList()));
        }

        private static string Gone(string label, List<string> names)
        {
            return names.Count == 0 ? string.Empty
                : label + string.Join(", ", names.Take(8).ToArray()) + (names.Count > 8 ? " and " + (names.Count - 8) + " more" : string.Empty) + ".";
        }

        /// <summary>Old and new places for apps that moved; the ticked ones get their play actions, install folder and installed file fixed.</summary>
        private void ReviewMoved(List<MovedApp> moved)
        {
            var still = moved.Where(m => api.Database.Games.Get(m.Id) != null).ToList();
            if (still.Count == 0)
            {
                return;
            }

            var ticks = new List<CheckBox>();
            var list = new StackPanel();
            foreach (var app in still)
            {
                app.Tick = new CheckBox { IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };
                var text = new StackPanel();
                var name = Note(app.Name);
                name.FontWeight = FontWeights.Bold;
                text.Children.Add(name);
                var oldLine = Note("Old:  " + app.OldFile);
                oldLine.Opacity = 0.7;
                text.Children.Add(oldLine);
                text.Children.Add(Note("New:  " + app.NewFile));
                app.Tick.Content = text;
                ticks.Add(app.Tick);
                list.Children.Add(app.Tick);
            }

            if (!Window("Apps and Games That Moved",
                "These installed files are gone, but the same file is in a new place. Ticked entries get their play actions, install folder and installed file pointed at the new place.",
                list, "Fix Ticked", null, null, false, ticks))
            {
                return;
            }

            var state = LoadInstalled();
            var changed = new List<Game>();
            foreach (var app in still.Where(a => a.Tick.IsChecked == true))
            {
                var game = api.Database.Games.Get(app.Id);
                if (game == null)
                {
                    continue;
                }

                string oldRoot, newRoot;
                Roots(app.OldFile, app.NewFile, out oldRoot, out newRoot);
                Func<string, string> swap = text =>
                {
                    if (string.IsNullOrEmpty(text) || oldRoot.Length == 0)
                    {
                        return text;
                    }

                    var i = text.IndexOf(oldRoot, StringComparison.OrdinalIgnoreCase);
                    return i < 0 ? text : text.Substring(0, i) + newRoot + text.Substring(i + oldRoot.Length);
                };
                if (game.GameActions != null)
                {
                    foreach (var action in game.GameActions.Where(a => a.Type == GameActionType.File))
                    {
                        action.Path = swap(action.Path);
                        action.WorkingDir = swap(action.WorkingDir);
                    }
                }

                game.InstallDirectory = swap(game.InstallDirectory);
                game.IsInstalled = true;
                if (IsApp(game) || game.PluginId == Guid.Empty)
                {
                    state.Files[game.Id] = app.NewFile; // a store game keeps its add-on's status, so it gets no chosen file
                }

                state.Gone.Remove(game.Id);
                changed.Add(game);
                Util.Log("Installed check: moved " + game.Name + " from " + oldRoot + " to " + newRoot);
            }

            SaveInstalled(state);
            if (changed.Count > 0)
            {
                api.Database.Games.Update(changed);
                Toast.Show(api, "Fixed " + changed.Count + (changed.Count == 1 ? " entry." : " entries."));
            }
        }

        /// <summary>The parts of two paths that differ, after dropping the folders and file name they share at the end.</summary>
        private static void Roots(string oldPath, string newPath, out string oldRoot, out string newRoot)
        {
            var a = oldPath.TrimEnd('\\').Split('\\').ToList();
            var b = newPath.TrimEnd('\\').Split('\\').ToList();
            while (a.Count > 1 && b.Count > 1 && string.Equals(a[a.Count - 1], b[b.Count - 1], StringComparison.OrdinalIgnoreCase))
            {
                a.RemoveAt(a.Count - 1);
                b.RemoveAt(b.Count - 1);
            }

            oldRoot = string.Join("\\", a.ToArray());
            newRoot = string.Join("\\", b.ToArray());
        }

        /// <summary>The window where the ticked apps get their installed file: a guess to confirm, or one you browse to.</summary>
        public void SetInstalledFiles(List<Game> games)
        {
            var state = LoadInstalled();
            var entries = InstallEntries();
            var ticks = new List<CheckBox>();
            var boxes = new Dictionary<Guid, TextBox>();
            var list = new StackPanel();

            var widths = new[] { 30.0, 220, 470, 190, 90 };
            Func<Grid> grid = () =>
            {
                var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                foreach (var w in widths)
                {
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
                }

                return g;
            };
            Action<Grid, int, UIElement> put = (g, column, element) =>
            {
                Grid.SetColumn(element, column);
                g.Children.Add(element);
            };
            var head = grid();
            var titles = new[] { "App", "File That Shows It's Installed", "Found From" };
            for (var i = 0; i < titles.Length; i++)
            {
                var title = Note(titles[i]);
                title.FontWeight = FontWeights.Bold;
                title.Opacity = 0.7;
                put(head, i + 1, title);
            }

            list.Children.Add(head);

            foreach (var game in games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            {
                string current;
                string from;
                if (state.Files.TryGetValue(game.Id, out current))
                {
                    from = "You chose";
                }
                else
                {
                    current = SuggestInstalledFile(game, entries, out from) ?? string.Empty;
                    if (current.Length == 0)
                    {
                        from = "No suggestion";
                    }
                }

                var row = grid();
                var tick = new CheckBox { IsChecked = current.Length > 0, VerticalAlignment = VerticalAlignment.Center };
                ticks.Add(tick);
                put(row, 0, tick);
                var name = Note(game.Name);
                name.VerticalAlignment = VerticalAlignment.Center;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.TextWrapping = TextWrapping.NoWrap;
                name.ToolTip = game.Name;
                put(row, 1, name);
                var box = new TextBox { Text = current, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
                box.TextChanged += delegate { tick.IsChecked = true; };
                boxes[game.Id] = box;
                put(row, 2, box);
                var source = Note(from);
                source.Opacity = 0.7;
                source.VerticalAlignment = VerticalAlignment.Center;
                put(row, 3, source);
                var browse = new Button { Content = "Browse...", Padding = new Thickness(8, 2, 8, 2) };
                browse.Click += delegate
                {
                    var picked = api.Dialogs.SelectFile("All files|*.*");
                    if (!string.IsNullOrEmpty(picked))
                    {
                        box.Text = picked;
                        source.Text = "You chose";
                    }
                };
                put(row, 4, browse);
                list.Children.Add(row);
            }

            var ids = games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.Id).ToList();
            Func<string> check = () =>
            {
                var missing = new List<string>();
                for (var i = 0; i < ids.Count; i++)
                {
                    var text = boxes[ids[i]].Text.Trim();
                    if (ticks[i].IsChecked == true && text.Length > 0 && !PathExists(text))
                    {
                        var game = api.Database.Games.Get(ids[i]);
                        missing.Add(game == null ? text : game.Name);
                    }
                }

                if (missing.Count == 0)
                {
                    return null;
                }

                var answer = api.Dialogs.ShowMessage("These files aren't there right now, so these apps will be marked not installed:\n\n"
                    + string.Join("\n", missing.ToArray()) + "\n\nSave anyway?", ToolkitPlugin.Title, MessageBoxButton.YesNo);
                return answer == MessageBoxResult.Yes ? null : "Nothing was saved yet. Fix the paths, or untick those apps.";
            };

            if (!Window("Set Installed File - " + games.Count + (games.Count == 1 ? " app" : " apps"),
                "Pick a file (or folder) that exists only while the app is installed. The Toolkit looks for it at every Playnite start. Only ticked apps are saved; an empty box removes the app's file.",
                list, "Save Ticked", null, null, true, ticks, check))
            {
                return;
            }

            var saved = 0;
            for (var i = 0; i < ids.Count; i++)
            {
                if (ticks[i].IsChecked != true)
                {
                    continue;
                }

                var text = boxes[ids[i]].Text.Trim().Trim('"');
                if (text.Length == 0)
                {
                    state.Files.Remove(ids[i]);
                }
                else
                {
                    state.Files[ids[i]] = text;
                }

                state.Gone.Remove(ids[i]);
                saved++;
            }

            SaveInstalled(state);
            Util.Log("Installed check: saved " + saved + " installed file(s)");
            var result = CheckInstalled();
            if (result.Moved.Count > 0)
            {
                ReviewMoved(result.Moved);
            }

            Toast.Show(api, "Saved " + saved + (saved == 1 ? " installed file." : " installed files."));
        }
    }
}
