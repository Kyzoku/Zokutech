using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    /// <summary>
    /// Playnite's Install button for entries no store add-on manages (replaces the Install Button add-on). A ROM is copied from
    /// the NAS; anything else runs the entry's unticked "Install" action: an .exe or .msi, an .iso, or a folder with the installer.
    /// </summary>
    internal class ToolkitInstall : InstallController
    {
        private readonly AppUpdates updates;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();

        public ToolkitInstall(Game game, AppUpdates updates) : base(game)
        {
            Name = "Install with Playnite Toolkit";
            this.updates = updates;
        }

        public override void Install(InstallActionArgs args)
        {
            updates.InstallGame(Game.Id, stop.Token, folder =>
            {
                if (stop.IsCancellationRequested && folder == null)
                {
                    return; // stopped from Playnite, which has already dropped this one
                }

                if (folder == null)
                {
                    InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                }
                else
                {
                    InvokeOnInstalled(new GameInstalledEventArgs(new GameInstallationData { InstallDirectory = folder }));
                }
            });
        }

        public override void Dispose()
        {
            stop.Cancel(); // also after a finished install, where it changes nothing
        }
    }

    internal partial class AppUpdates
    {
        private static readonly string[] Runs = { ".exe", ".msi", ".bat", ".cmd", ".msix", ".msixbundle", ".appx", ".appxbundle" };

        /// <summary>finished gets the install folder, or null when nothing was installed. Called on Playnite's thread.</summary>
        internal void InstallGame(Guid id, CancellationToken stop, Action<string> finished)
        {
            var game = api.Database.Games.Get(id);
            if (PlaceOf(game) != null)
            {
                CopyRoms(new List<Game> { game }, stop, local =>
                {
                    var now = api.Database.Games.Get(id);
                    // the entry keeps its folder as it is written there
                    finished(local == null ? null : string.IsNullOrEmpty(now.InstallDirectory) ? Path.GetDirectoryName(local) : now.InstallDirectory);
                });
                return;
            }

            var action = InstallStep(game);
            if (action == null && HasRom(game))
            {
                finished(null);
                Dlg.Say(api, "Not Set Up Yet", "This entry doesn't say where its ROM is on the NAS.\n\nIn the Toolkit: Games, More, Set Up Emulated Games.");
                return;
            }

            if (action == null)
            {
                if (Dlg.Ask(api, "No Installer Set", game.Name + " has no unticked play action named Install.\n\nChoose its installer now?", "Cancel", "Choose File...") != 1)
                {
                    finished(null);
                    return;
                }

                var picked = PickFile("Choose the Installer of " + game.Name, "Installers|*.exe;*.msi;*.iso|All Files|*.*", null);
                if (picked == null)
                {
                    finished(null);
                    return;
                }

                action = new GameAction { Name = "Install", Type = GameActionType.File, Path = picked, IsPlayAction = false };
                var actions = game.GameActions == null ? new ObservableCollection<GameAction>() : new ObservableCollection<GameAction>(game.GameActions);
                actions.Add(action);
                game.GameActions = actions;
                api.Database.Games.Update(game);
            }

            var file = ActionFile(game, action);
            var arguments = ExpandFor(game, action.Arguments);
            var name = game.Name;
            Task.Run(() =>
            {
                string problem = null;
                var ran = false;
                try
                {
                    Util.Log("Install: " + name + ": " + file);
                    ran = RunSetup(name, file, arguments, stop);
                }
                catch (InvalidOperationException ex)
                {
                    problem = ex.InnerException is Win32Exception ? null : ex.Message; // No in Windows' own question needs no message
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: couldn't run an installer");
                    problem = ex.Message;
                }

                OnUi(() =>
                {
                    if (stop.IsCancellationRequested)
                    {
                        return;
                    }

                    var folder = ran ? AfterSetup(id) : null;
                    Util.Log("Install: " + name + (folder == null ? " wasn't installed" + (problem == null ? string.Empty : ": " + problem) : " is in " + folder));
                    finished(folder);
                    if (problem != null)
                    {
                        Dlg.Say(api, name + " Wasn't Installed", problem);
                    }
                });
            });
        }

        /// <summary>The unticked action named Install; without one, the only unticked action whose file is called setup or install.</summary>
        private GameAction InstallStep(Game game)
        {
            var all = game.GameActions == null ? new List<GameAction>() : game.GameActions.Where(a => a.Type == GameActionType.File && !a.IsPlayAction && !string.IsNullOrWhiteSpace(a.Path)).ToList();
            var named = all.FirstOrDefault(a => string.Equals((a.Name ?? string.Empty).Trim(), "Install", StringComparison.OrdinalIgnoreCase));
            if (named != null)
            {
                return named;
            }

            var likely = all.Where(a =>
            {
                var file = (ActionFile(game, a) ?? string.Empty).Split('\\').Last();
                return file.StartsWith("setup", StringComparison.OrdinalIgnoreCase) || file.StartsWith("install", StringComparison.OrdinalIgnoreCase);
            }).ToList();
            return likely.Count == 1 ? likely[0] : null;
        }

        /// <summary>Runs it and waits until it closes. False when the user chose nothing. In the background.</summary>
        private bool RunSetup(string name, string file, string arguments, CancellationToken stop)
        {
            if (file == null || !Present(file))
            {
                throw new FileNotFoundException("The installer wasn't found: " + (file ?? "no path"));
            }

            if (string.Equals(Path.GetExtension(file), ".iso", StringComparison.OrdinalIgnoreCase) && File.Exists(file))
            {
                var drive = Mount(file);
                try
                {
                    var setup = SetupIn(name, drive);
                    if (setup == null)
                    {
                        return false;
                    }

                    return OpenAndWait(setup, drive, arguments, stop, true);
                }
                finally
                {
                    PowerShell("Dismount-DiskImage -ImagePath " + Quoted(file) + " | Out-Null");
                }
            }

            if (Directory.Exists(file))
            {
                file = SetupIn(name, file);
                if (file == null)
                {
                    return false;
                }
            }

            if (!Runs.Contains(Path.GetExtension(file).ToLowerInvariant()))
            {
                throw new InvalidOperationException("The Toolkit can't run this kind of file: " + Path.GetFileName(file));
            }

            // also waits for what it hands over to: a wrapper or starter closes at once while the real installer is still open
            return OpenAndWait(file, Path.GetDirectoryName(file), arguments, stop, true); // as administrator, as the Install Button add-on did
        }

        /// <summary>setup.exe in this folder, else its only .exe, else the one the user picks (null when none).</summary>
        private string SetupIn(string name, string folder)
        {
            var programs = Directory.GetFiles(folder, "*.exe");
            var setup = programs.FirstOrDefault(p => string.Equals(Path.GetFileName(p), "setup.exe", StringComparison.OrdinalIgnoreCase));
            if (setup != null || programs.Length == 1)
            {
                return setup ?? programs[0];
            }

            string picked = null;
            OnUi(() => picked = PickFile("Choose the Installer of " + name, "Installers|*.exe;*.msi|All Files|*.*", folder));
            return picked;
        }

        private static string Quoted(string text)
        {
            // PowerShell takes curly quotes for straight ones, so those are doubled too
            return "'" + System.Text.RegularExpressions.Regex.Replace(text, "['\u2018\u2019\u201A\u201B]", "$0$0") + "'";
        }

        private static string Mount(string iso)
        {
            var letter = PowerShell("(Mount-DiskImage -ImagePath " + Quoted(iso) + " -PassThru | Get-Volume).DriveLetter").Trim();
            if (letter.Length != 1)
            {
                PowerShell("Dismount-DiskImage -ImagePath " + Quoted(iso) + " | Out-Null");
                throw new IOException("Windows couldn't open this disc image: " + iso);
            }

            return letter + ":\\";
        }

        private static string PowerShell(string command)
        {
            // Playnite is a 32-bit program; the disc commands belong to the 64-bit PowerShell
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var program = Path.Combine(windows, "Sysnative\\WindowsPowerShell\\v1.0\\powershell.exe");
            program = File.Exists(program) ? program : "powershell.exe";
            var coded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue'; " + command));
            var start = new ProcessStartInfo(program, "-NoProfile -NonInteractive -EncodedCommand " + coded) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return output;
            }
        }

        private static string PickFile(string title, string filter, string folder)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            {
                dialog.InitialDirectory = folder;
            }

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        /// <summary>After the installer closed: the install folder. Asks for the program only when the entry's own one isn't there. Null when the user has none.</summary>
        private string AfterSetup(Guid id)
        {
            var game = api.Database.Games.Get(id);
            if (game == null)
            {
                return null;
            }

            string known;
            var state = LoadInstalled();
            var chosen = state.Files.TryGetValue(id, out known);
            if (!chosen)
            {
                known = null;
                if (game.GameActions != null)
                {
                    known = game.GameActions.Where(a => a.Type == GameActionType.File && a.IsPlayAction).Select(a => PlayFile(game, a)).FirstOrDefault(f => f != null);
                }
            }

            if (known != null && PathExists(known))
            {
                return string.IsNullOrEmpty(game.InstallDirectory) ? (Directory.Exists(known) ? known : Path.GetDirectoryName(known)) : game.InstallDirectory;
            }

            // then the entry's install folder, before asking
            var place = ExpandFor(game, game.InstallDirectory);
            place = string.IsNullOrEmpty(place) || !Path.IsPathRooted(place) ? null : RomFiles.Trimmed(place);
            var program = place == null ? null : ProgramIn(place, game.Name, known == null ? null : Path.GetFileName(known));
            var found = program != null;
            var start = place;
            while (!string.IsNullOrEmpty(start) && !Directory.Exists(start))
            {
                start = Path.GetDirectoryName(start);
            }

            program = program ?? PickFile("Choose the Program That Starts " + game.Name, "Programs|*.exe|All Files|*.*", start);
            if (program == null)
            {
                return null;
            }

            if (chosen)
            {
                state.Files[id] = program; // Set Installed File pointed at the old place
                SaveInstalled(state);
            }

            var actions = game.GameActions == null ? new ObservableCollection<GameAction>() : new ObservableCollection<GameAction>(game.GameActions);
            var play = actions.FirstOrDefault(a => a.Type == GameActionType.File && a.IsPlayAction);
            if (play == null)
            {
                play = new GameAction { Name = "Play", Type = GameActionType.File, IsPlayAction = true };
                actions.Insert(0, play);
            }

            // a program inside the install folder leaves the folder as it is
            var inside = place != null && RomFiles.Under(place, program);
            play.Path = "{InstallDir}\\" + (inside ? program.Substring(place.Length).TrimStart('\\') : Path.GetFileName(program));
            play.WorkingDir = "{InstallDir}";
            game.GameActions = actions;
            game.InstallDirectory = inside ? game.InstallDirectory : Path.GetDirectoryName(program);
            api.Database.Games.Update(game);
            Util.Log("Install: " + game.Name + " starts with " + program + (found ? " (found in its install folder)" : " (chosen)"));
            if (found)
            {
                Toast.Show(api, game.Name + " is installed. It starts with " + Path.GetFileName(program) + ".");
            }

            return game.InstallDirectory;
        }

        /// <summary>The program in an install folder, or null when it isn't clear: the wanted name, the only one, else the only one named like the game.</summary>
        internal static string ProgramIn(string folder, string game, string wanted)
        {
            try
            {
                if (!Directory.Exists(folder))
                {
                    return null;
                }

                var all = Directory.GetFiles(folder, "*.exe").ToList();
                var below = Directory.GetDirectories(folder).SelectMany(d =>
                {
                    try
                    {
                        return Directory.GetFiles(d, "*.exe");
                    }
                    catch (Exception)
                    {
                        return new string[0];
                    }
                }).ToList();
                var same = wanted == null ? null : all.Concat(below).FirstOrDefault(f => string.Equals(Path.GetFileName(f), wanted, StringComparison.OrdinalIgnoreCase));
                if (same != null)
                {
                    return same;
                }

                foreach (var place in new[] { all, below })
                {
                    var real = place.Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(f),
                        @"^unins|uninst|^setup|^install|redist|^dxsetup|^dotnet|^oalinst|crash|report|^update|updater|^config|^settings", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
                    if (real.Count == 0)
                    {
                        continue;
                    }

                    var named = real.Where(f => NameFit(Path.GetFileNameWithoutExtension(f), game) > 0).ToList();
                    return named.Count == 1 ? named[0] : real.Count == 1 && ReferenceEquals(place, all) ? real[0] : null;
                }
            }
            catch (Exception)
            {
                // a folder that can't be read: the user is asked
            }

            return null;
        }
    }
}
