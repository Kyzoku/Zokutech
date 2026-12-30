using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Updates of installed apps from GitHub: the new installer is backed up (HubInstallers.cs), then opened the way the
    /// entry's Install action does. The user clicks through it; nothing is ever installed silently here.
    /// </summary>
    internal partial class AppUpdates
    {
        private static readonly int[] SectionOrder = { 0, 3, 1, 2 };

        /// <summary>True when an update of this app can be installed by opening its backed-up installer.</summary>
        private bool OpensInstaller(State state, Game game, string source)
        {
            return game.IsInstalled && !state.NoInstaller.Contains(game.Id) && InstallerFolder(game, source) != null;
        }

        // ------------------------------------------------------------ the installer inside a zip

        /// <summary>
        /// The one installer in a zip, or null: when there is none, when there are several, and when other files belong to it
        /// (then the zip has to stay whole). Named: the zip's own name says that it is an installer.
        /// </summary>
        internal static string InstallerIn(IEnumerable<string> names, bool named, out bool sure)
        {
            var files = names.Where(n => !n.EndsWith("/") && !n.EndsWith("\\")).ToList();
            var programs = files.Where(n => Regex.IsMatch(n, @"\.(exe|msi)$", RegexOptions.IgnoreCase)).ToList();
            sure = false;
            if (programs.Count != 1 || files.Count > 8 || Regex.IsMatch(Path.GetFileName(programs[0]), "uninst", RegexOptions.IgnoreCase) ||
                files.Any(n => n != programs[0] && NeedsInstaller(Path.GetFileName(n))))
            {
                return null;
            }

            sure = named || programs[0].EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(Path.GetFileName(programs[0]), "setup|install", RegexOptions.IgnoreCase);
            return programs[0];
        }

        /// <summary>Takes the installer out of a downloaded zip. Null for any other file, and for a zip with the app itself.</summary>
        internal static string TakeInstaller(string file, string temp)
        {
            if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            using (var zip = ZipFile.OpenRead(file))
            {
                bool sure;
                var name = InstallerIn(zip.Entries.Select(e => e.FullName), Regex.IsMatch(Path.GetFileName(file), "setup|install", RegexOptions.IgnoreCase), out sure);
                if (name == null)
                {
                    return null;
                }

                var folder = Path.Combine(temp, "inside");
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, "Setup" + Path.GetExtension(name).ToLowerInvariant());
                zip.Entries.First(e => e.FullName == name).ExtractToFile(target, true);
                return sure || LooksLikeInstaller(target) ? target : null;
            }
        }

        // ------------------------------------------------------------ files that belong together

        /// <summary>True for a file beside an installer that is a part of it, such as setup.ini, data1.cab or Setup.kry.</summary>
        internal static bool NeedsInstaller(string name)
        {
            var kind = Path.GetExtension(name).ToLowerInvariant();
            return new[] { ".cab", ".inx", ".isn", ".iss", ".hdr", ".kry", ".arc", ".bin", ".dll", ".msp", ".mst" }.Contains(kind) ||
                   Regex.IsMatch(name, @"^setup\.(ini|dat|dta|xml|json|config)$", RegexOptions.IgnoreCase);
        }

        /// <summary>Stops before an installer is replaced that only works together with files beside it.</summary>
        private static void RefuseSet(string installer)
        {
            var part = Directory.GetFiles(Path.GetDirectoryName(installer)).Select(Path.GetFileName).FirstOrDefault(NeedsInstaller);
            if (part != null)
            {
                throw new InvalidOperationException("its " + Path.GetFileName(installer) + " belongs with other files (" + part + "), so it isn't replaced");
            }
        }

        // ------------------------------------------------------------ the entry's Install action

        /// <summary>True for a path that is an installer in this backup folder or its Data folder; never deeper, and never Extras.</summary>
        internal static bool IsBackupInstaller(string folder, string file)
        {
            if (string.IsNullOrEmpty(file) || !InstallerTypes.Contains(Path.GetExtension(file).ToLowerInvariant()))
            {
                return false;
            }

            var place = Path.GetDirectoryName(file);
            return string.Equals(place, folder, StringComparison.OrdinalIgnoreCase) || string.Equals(place, Path.Combine(folder, "Data"), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The unticked play action that opens the installer in the backup folder, or null.</summary>
        private GameAction InstallAction(Game game, string folder, out string file)
        {
            file = null;
            if (game.GameActions == null)
            {
                return null;
            }

            foreach (var action in game.GameActions.Where(a => a.Type == GameActionType.File && !a.IsPlayAction))
            {
                var path = ActionFile(game, action);
                if (IsBackupInstaller(folder, path))
                {
                    file = path;
                    return action;
                }
            }

            return null;
        }

        /// <summary>The user's own Setup.exe in front of the installer in Data, or null.</summary>
        internal static string WrapperOf(string folder, string installer)
        {
            var wrapper = Path.Combine(folder, "Setup.exe");
            return installer != null && string.Equals(Path.GetDirectoryName(installer), Path.Combine(folder, "Data"), StringComparison.OrdinalIgnoreCase) &&
                   File.Exists(wrapper) && (new FileInfo(wrapper).Length < 1024 * 1024 || Starters.Is(wrapper)) ? wrapper : null;
        }

        /// <summary>Points the Install action at the new installer when the file it opened is gone. A wrapper keeps its action.</summary>
        private void FixInstallAction(Game game, string folder, string installer)
        {
            string file;
            var action = InstallAction(game, folder, out file);
            if (action == null || File.Exists(file))
            {
                return;
            }

            OnUi(() =>
            {
                var now = api.Database.Games.Get(game.Id);
                string before;
                var mine = now == null ? null : InstallAction(now, folder, out before);
                if (mine != null)
                {
                    Util.Log("Install action of " + now.Name + ": " + mine.Path + " -> " + installer);
                    mine.Path = installer;
                    api.Database.Games.Update(now);
                }
            });
        }

        /// <summary>What the update opens, for the app's window. Note: where that comes from.</summary>
        private string WhatOpens(Game game, string folder, string installer, out string note)
        {
            string file;
            var action = InstallAction(game, folder, out file);
            var wrapper = WrapperOf(folder, installer);
            if (action != null && wrapper != null && string.Equals(file, wrapper, StringComparison.OrdinalIgnoreCase))
            {
                note = "Your " + (Starters.Is(wrapper) ? "starter" : "wrapper") + ", which opens the installer in Data.";
                return "Setup.exe";
            }

            note = action == null ? "The entry has no Install action, so the installer is opened itself." : "From the entry's Install action.";
            var opens = action != null && File.Exists(file) ? file : installer;
            return opens == null ? "The new installer" : opens.Substring(folder.Length).TrimStart('\\');
        }

        // ------------------------------------------------------------ the update

        private static string Print(string file)
        {
            var info = file == null ? null : new FileInfo(file);
            return info == null || !info.Exists ? null : info.Length + " " + info.LastWriteTimeUtc.Ticks;
        }

        /// <summary>True when every number the program shows is also at the start of the release's: 26.06 and 26.06-v0.77.0.</summary>
        internal static bool Begins(string release, string program)
        {
            var has = Numbers(program);
            return has.Count > 0 && Numbers(release).Take(has.Count).SequenceEqual(has);
        }

        private StepResult InstallWindows(UpdateRow row, CancellationToken cancel, Action<string> say)
        {
            var game = row.Game;
            var state = Load();
            string source;
            state.Sources.TryGetValue(game.Id, out source);
            var folder = InstallerFolder(game, source);
            if (folder == null)
            {
                return StepResult.Bad("It has no folder for its installer any more");
            }

            say("Getting the installer...");
            var had = 0;
            Action<long, long> step = (done, size) =>
            {
                var percent = size > 0 ? (int)(done * 100 / size) : 0;
                if (percent != had)
                {
                    had = percent;
                    say("Getting the installer... " + percent + "%");
                }
            };
            bool unclear, fresh;
            var problem = BackUpHub(game, OnlyWrapper(folder), cancel, step, out unclear, out fresh);
            var installer = problem == null ? Load().Installers[game.Id].Path : null;
            if (installer != null && installer.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                problem = BackUpHub(game, true, cancel, step, out unclear, out fresh); // saved whole by an older Toolkit
                installer = problem == null ? Load().Installers[game.Id].Path : null;
            }

            if (problem != null)
            {
                return StepResult.Bad("Not updated: " + problem);
            }

            if (installer.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return StepResult.Bad("Backed up, but the zip has no installer the Toolkit is sure of. Open it yourself, then mark it");
            }

            if (fresh)
            {
                SavedInstaller got;
                NoteInstaller(game, Load().Installers.TryGetValue(game.Id, out got) ? got.Version : null, null, true);
            }

            var program = ReadProgram(game, row.Found.OldVersion, row.Found.NewVersion);
            if (program != null && CompareNumbers(Bare(WriteLike(program.Raw, row.Found.OldVersion, row.Found.NewVersion)), Bare(row.Found.NewVersion)) >= 0)
            {
                return MarkUpdated(row); // it is already there
            }

            if (!MayOpen(game, installer))
            {
                return StepResult.Bad("Installer backed up, not opened");
            }

            // ---- what to open: the Install action, unless its wrapper would look for a file that isn't there any more
            string file;
            var action = InstallAction(game, folder, out file);
            var wrapper = WrapperOf(folder, installer);
            var byWrapper = action != null && wrapper != null && string.Equals(file, wrapper, StringComparison.OrdinalIgnoreCase);
            var saved = Load().Installers[game.Id];
            if (byWrapper && saved.Was != null && Starters.Is(wrapper))
            {
                var latest = Load(); // a starter finds the installer by itself, whatever kind it is now
                latest.Installers[game.Id].Was = null;
                Save(latest);
            }
            else if (byWrapper && saved.Was != null)
            {
                if (Dlg.Ask(api, game.Name + " Has a New Kind of Installer", "Your wrapper was made for Data\\" + saved.Was + ", but the new installer is Data\\" + Path.GetFileName(installer) + ". It opens directly this time.\n" +
                        "Your wrapper isn't changed. It needs the new name before your Install button works again.", "Cancel", "Open Installer") != 1)
                {
                    return StepResult.Bad("Installer backed up, not opened");
                }

                byWrapper = false;
                var latest = Load();
                latest.Installers[game.Id].Was = null; // told once
                Save(latest);
            }

            var open = byWrapper ? wrapper : installer;
            var before = program == null ? null : Print(program.File);
            say("Waiting for you to finish its installer...");
            if (!OpenAndWait(open, folder, action != null && string.Equals(file, open, StringComparison.OrdinalIgnoreCase) ? ExpandFor(game, action.Arguments) : null, cancel))
            {
                return StepResult.Bad("Installer still open when you stopped. Mark it once it is done");
            }

            // ---- did it work?
            while (true)
            {
                program = ReadProgram(game, row.Found.OldVersion, row.Found.NewVersion);
                var real = program == null ? null : WriteLike(program.Raw, row.Found.OldVersion, row.Found.NewVersion);
                if (real != null && CompareNumbers(Bare(real), Bare(row.Found.NewVersion)) >= 0)
                {
                    return MarkUpdated(row);
                }

                if (program != null && Print(program.File) != before && Begins(row.Found.NewVersion, real))
                {
                    FromUi(() =>
                    {
                        WriteVersion(row.Found); // the release has more numbers than its program shows
                        return true;
                    });
                    return StepResult.Good("Updated to " + row.Found.NewVersion);
                }

                var answer = Dlg.Ask(api, "Did " + game.Name + " Update?", (real == null ? "The Toolkit can't read a version from its program." : "Its program still says " + real + ".") +
                    "\nFinish the installer first if it is still open, then choose Check Again.", "Not Updated", "Mark as " + row.Found.NewVersion, "Check Again");
                if (answer == 1)
                {
                    FromUi(() =>
                    {
                        WriteVersion(row.Found);
                        return true;
                    });
                    return StepResult.Good("Marked as " + row.Found.NewVersion);
                }

                if (answer != 2)
                {
                    return StepResult.Bad("Installer backed up, not updated");
                }
            }
        }

        /// <summary>Asks before the first installer of an app that nobody signed; after a yes only when that changes.</summary>
        private bool MayOpen(Game game, string installer)
        {
            var state = Load();
            if (IsSigned(installer))
            {
                if (state.Unsigned.RemoveAll(i => i == game.Id) > 0)
                {
                    Save(state);
                }

                return true;
            }

            if (state.Unsigned.Contains(game.Id))
            {
                return true;
            }

            if (Dlg.Ask(api, game.Name + "'s Installer Isn't Signed", "Windows can't tell who made it, which is common for free apps on GitHub. Only open it if you trust the project.\n" +
                    "You are asked once for this app.", "Open It Anyway", "Cancel") != 0)
            {
                return false;
            }

            state = Load();
            state.Unsigned.Add(game.Id);
            Save(state);
            return true;
        }

        /// <summary>
        /// Opens an installer and waits for it, also when it hands over to another program: a wrapper that starts the file in
        /// Data, or Windows Installer. False when the user stopped waiting; the installer stays open then.
        /// </summary>
        private static bool OpenAndWait(string open, string folder, string arguments, CancellationToken cancel, bool admin = false)
        {
            var before = new HashSet<int>(WindowsInstallers());
            var start = open.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("msiexec.exe", "/i \"" + open + "\"" + (string.IsNullOrEmpty(arguments) ? string.Empty : " " + arguments))
                : new ProcessStartInfo(open) { Arguments = arguments ?? string.Empty };
            start.UseShellExecute = true;
            start.WorkingDirectory = Path.GetDirectoryName(open);
            if (admin && open.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                start.Verb = "runas";
            }

            try
            {
                using (var process = Process.Start(start))
                {
                    while (process != null && !process.WaitForExit(500))
                    {
                        if (cancel.IsCancellationRequested)
                        {
                            return false;
                        }
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                {
                    throw new InvalidOperationException("you said no when Windows asked for permission", ex);
                }

                throw;
            }

            var quiet = 0;
            while (quiet < 4) // two seconds with nothing left open: some start the next one a moment later
            {
                if (cancel.IsCancellationRequested)
                {
                    return false;
                }

                var busy = WindowsInstallers().Any(id => !before.Contains(id)) || RunningFiles().Any(f => IsBackupInstaller(folder, f)); // not a launcher further down, which may stay open
                quiet = busy ? 0 : quiet + 1;
                Thread.Sleep(500);
            }

            return true;
        }

        /// <summary>The Windows Installer windows of this user; its service runs elsewhere and stays for minutes.</summary>
        private static List<int> WindowsInstallers()
        {
            int mine;
            using (var me = Process.GetCurrentProcess())
            {
                mine = me.SessionId;
            }

            var found = new List<int>();
            foreach (var process in Process.GetProcessesByName("msiexec"))
            {
                using (process)
                {
                    try
                    {
                        if (process.SessionId == mine)
                        {
                            found.Add(process.Id);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // it just closed
                    }
                }
            }

            return found;
        }

        // ------------------------------------------------------------ the download that has the app's name

        /// <summary>How well a release file's name fits the app: 2 starts with it, 1 has it somewhere, 0 doesn't.</summary>
        internal static int NameFit(string file, params string[] names)
        {
            Func<string, string> plain = text => Regex.Replace((text ?? string.Empty).ToLowerInvariant(), @"[^\p{L}\d]", string.Empty);
            var name = plain(Path.GetFileNameWithoutExtension(file));
            return names.Select(plain).Where(n => n.Length > 2).Select(n => name.StartsWith(n, StringComparison.Ordinal) ? 2 : name.Contains(n) ? 1 : 0).DefaultIfEmpty(0).Max();
        }
    }
}
