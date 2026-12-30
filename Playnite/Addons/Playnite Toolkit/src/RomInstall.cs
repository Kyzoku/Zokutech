using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Installing and uninstalling ROMs. An entry is one of these when its ROM is in a local folder that Set Up Emulated Games
    /// paired with one on the NAS; the same place there is where it comes from. No play action is needed: Playnite would list an
    /// unticked one in the right-click menu, as a second Install that only opens the file. One that points at the ROM's NAS copy
    /// still comes first, for a file kept somewhere else.
    /// </summary>
    internal partial class AppUpdates
    {
        /// <summary>A pair of folders used in Set Up Emulated Games.</summary>
        public class RomFolders
        {
            public string Nas;
            public string Local;
            public bool Tidy; // the Install actions of the first 9.2 test are gone
        }

        private List<RomFolders> romFolders; // read once

        private class RomPlace
        {
            public string Nas;
            public string Local;
        }

        private readonly HashSet<Guid> copying = new HashSet<Guid>(); // UI thread only

        private string RomFoldersPath
        {
            get { return Path.Combine(Path.GetDirectoryName(stateFile), "rom-folders.json"); }
        }

        /// <summary>The folders used so far, the last used one first.</summary>
        private List<RomFolders> LoadRomFolders()
        {
            return romFolders ?? (romFolders = ReadRomFolders());
        }

        private List<RomFolders> ReadRomFolders()
        {
            try
            {
                if (File.Exists(RomFoldersPath))
                {
                    return JsonConvert.DeserializeObject<List<RomFolders>>(Util.ReadText(RomFoldersPath)) ?? new List<RomFolders>();
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read rom-folders.json");
            }

            return new List<RomFolders>();
        }

        private void KeepRomFolders(string nas, string local)
        {
            var all = LoadRomFolders().Where(f => !RomFiles.Same(f.Nas, nas)).ToList();
            all.Insert(0, new RomFolders { Nas = nas, Local = local, Tidy = true });
            SaveRomFolders(all);
        }

        private void SaveRomFolders(List<RomFolders> all)
        {
            Util.WriteText(RomFoldersPath, JsonConvert.SerializeObject(all, Formatting.Indented));
            romFolders = all;
        }

        /// <summary>Once: takes out the Install actions the first 9.2 test added, which showed as a second Install in the right-click menu.</summary>
        public void TidyRomActions()
        {
            var all = LoadRomFolders();
            if (all.All(f => f.Tidy))
            {
                return;
            }

            var changed = new List<Game>();
            foreach (var game in api.Database.Games.Where(HasRom).ToList())
            {
                var rom = RomFile(game);
                var nas = all.Select(f => RomFiles.Mirror(f.Local, f.Nas, rom)).FirstOrDefault(f => f != null);
                if (nas != null && DropRomAction(game, nas))
                {
                    changed.Add(game);
                    Util.Log("ROMs: took the Install action out of " + game.Name);
                }
            }

            if (changed.Count > 0)
            {
                api.Database.Games.Update(changed);
            }

            all.ForEach(f => f.Tidy = true);
            SaveRomFolders(all);
        }

        /// <summary>Removes the unticked Install action that only points at this NAS file. The caller saves the game.</summary>
        private bool DropRomAction(Game game, string nas)
        {
            if (game.GameActions == null)
            {
                return false;
            }

            var keep = game.GameActions.Where(a => a.Type != GameActionType.File || a.IsPlayAction || a.Name != "Install" || !RomFiles.Same(a.Path, nas)).ToList();
            if (keep.Count == game.GameActions.Count)
            {
                return false;
            }

            game.GameActions = new System.Collections.ObjectModel.ObservableCollection<GameAction>(keep);
            return true;
        }

        internal static bool HasRom(Game game)
        {
            return game.PluginId == Guid.Empty && game.Roms != null && game.Roms.Count > 0 && !IsApp(game);
        }

        /// <summary>Where the ROM is on the NAS and where it goes, or null when the entry isn't set up for it.</summary>
        private RomPlace PlaceOf(Game game)
        {
            if (!HasRom(game) || game.Roms.Count != 1)
            {
                return null;
            }

            try
            {
                var name = Path.GetFileName(game.Roms[0].Path ?? string.Empty);
                string nas = null;
                foreach (var action in (game.GameActions ?? new System.Collections.ObjectModel.ObservableCollection<GameAction>()).Where(a => a.Type == GameActionType.File && !a.IsPlayAction))
                {
                    var file = ExpandFor(game, action.Path);
                    if (!string.IsNullOrEmpty(file) && Path.IsPathRooted(file) && name.Length > 0 && string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase))
                    {
                        nas = file;
                        break;
                    }
                }

                if (nas == null)
                {
                    var here = RomFile(game);
                    nas = here == null || !RomFiles.IsSingle(here) ? null : LoadRomFolders().Select(f => RomFiles.Mirror(f.Local, f.Nas, here)).FirstOrDefault(f => f != null);
                    return nas == null ? null : new RomPlace { Nas = nas, Local = here };
                }

                var local = RomFile(game);
                if (string.IsNullOrEmpty(game.InstallDirectory) && (local == null || !Path.IsPathRooted(local) || (game.Roms[0].Path ?? string.Empty).IndexOf("{InstallDir}", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    // the install folder was emptied: the folders used in Set Up Emulated Games still say where it goes
                    local = LoadRomFolders().Select(f => RomFiles.Mirror(f.Nas, f.Local, nas)).FirstOrDefault(f => f != null);
                }

                return local == null || RomFiles.Same(local, nas) ? null : new RomPlace { Nas = nas, Local = local };
            }
            catch (Exception)
            {
                return null; // a path that isn't one
            }
        }

        public bool CanInstallRom(Game game)
        {
            return !game.IsInstalled && PlaceOf(game) != null;
        }

        public bool CanUninstallRom(Game game)
        {
            return game.IsInstalled && PlaceOf(game) != null;
        }

        // ------------------------------------------------------------ install

        private class RomJob
        {
            public Guid Id;
            public string Name;
            public RomPlace Place;
        }

        /// <summary>The right-click tool, for one or more games: one copy after the other.</summary>
        public void InstallRoms(List<Game> games)
        {
            CopyRoms(games, CancellationToken.None, null);
        }

        /// <summary>
        /// Copies the ROMs in the background with a small progress window; Playnite stays usable. finished gets the local file
        /// of a single game, or null when it wasn't installed; without it the games are marked installed here.
        /// </summary>
        internal void CopyRoms(List<Game> games, CancellationToken outside, Action<string> finished)
        {
            var jobs = new List<RomJob>();
            foreach (var game in games)
            {
                var place = PlaceOf(game);
                if (place != null && copying.Add(game.Id))
                {
                    jobs.Add(new RomJob { Id = game.Id, Name = game.Name, Place = place });
                }
            }

            if (jobs.Count == 0)
            {
                if (finished != null)
                {
                    finished(null);
                }

                return;
            }

            var stop = CancellationTokenSource.CreateLinkedTokenSource(outside);
            var title = Ui.Bold("Looking for the file on the NAS...");
            title.TextWrapping = TextWrapping.Wrap;
            var bar = new ContentControl { Content = Ui.Bar(0), Focusable = false, Margin = new Thickness(0, 6, 0, 6) };
            var amount = Ui.Muted(string.Empty);
            var left = Ui.Muted(string.Empty);
            var sums = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(left, Dock.Right);
            sums.Children.Add(left);
            sums.Children.Add(amount);
            var body = new StackPanel();
            body.Children.Add(title);
            body.Children.Add(bar);
            body.Children.Add(sums);
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            var heading = jobs.Count == 1 ? "Installing " + jobs[0].Name : "Installing " + jobs.Count + " Games";
            var window = Dlg.Shell(api, heading, null, Dlg.Tile(body, new Thickness(14, 12, 14, 12)), null, cancel);
            window.Width = 480;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow(); // not a Toolkit window that may be closed meanwhile
            var over = false;
            cancel.Click += delegate
            {
                cancel.IsEnabled = false;
                stop.Cancel();
            };
            window.Closing += (s, e) =>
            {
                if (!over)
                {
                    e.Cancel = true; // closes itself once the copy has stopped
                    cancel.IsEnabled = false;
                    stop.Cancel();
                }
            };
            window.Show();

            Task.Run(() =>
            {
                var problems = new List<string>();
                var installed = 0;
                string last = null;
                for (var i = 0; i < jobs.Count && !stop.IsCancellationRequested; i++)
                {
                    var job = jobs[i];
                    var which = jobs.Count == 1 ? "Copying from the NAS" : (i + 1) + " of " + jobs.Count + ": " + job.Name;
                    OnUi(() => title.Text = which);
                    try
                    {
                        var watch = Stopwatch.StartNew();
                        long shown = -1000;
                        if (Fetch(job, stop.Token, (at, all) =>
                        {
                            var now = watch.ElapsedMilliseconds;
                            if (now - shown < 200 && at < all)
                            {
                                return;
                            }

                            shown = now;
                            var seconds = now < 1500 || at == 0 ? -1 : (int)Math.Ceiling(now / 1000.0 * (all - at) / at);
                            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                            {
                                bar.Content = Ui.Bar(all == 0 ? 1 : at / (double)all);
                                amount.Text = Util.FormatSize(at) + " of " + Util.FormatSize(all);
                                left.Text = seconds < 0 ? string.Empty : seconds >= 90 ? "About " + (seconds + 30) / 60 + " minutes left"
                                    : "About " + seconds + (seconds == 1 ? " second left" : " seconds left");
                            }));
                        }))
                        {
                            last = job.Place.Local;
                            installed++;
                            Util.Log("ROM installed: " + job.Name + ": " + job.Place.Nas + " -> " + job.Place.Local);
                            ActivityLog.Add(ActivityLog.Games, "installed", job.Id, job.Name, "Installed from the NAS");
                            if (finished == null)
                            {
                                OnUi(() => MarkRom(job, true));
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        Util.Log("ROM install cancelled: " + job.Name);
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Playnite Toolkit: couldn't install a ROM");
                        Util.Log("ROM not installed: " + job.Name + ": " + ex.Message);
                        problems.Add(jobs.Count == 1 ? ex.Message : job.Name + ": " + ex.Message);
                    }
                }

                OnUi(() =>
                {
                    over = true;
                    window.Close();
                    jobs.ForEach(j => copying.Remove(j.Id));
                    if (finished != null)
                    {
                        finished(last);
                    }

                    if (problems.Count > 0)
                    {
                        Dlg.Say(api, jobs.Count == 1 ? jobs[0].Name + " Wasn't Installed" : problems.Count + " Weren't Installed", string.Join("\n", problems.ToArray()));
                    }
                    else if (installed > 0)
                    {
                        Toast.Show(api, installed == 1 && jobs.Count == 1 ? jobs[0].Name + " is installed." : "Installed " + installed + " of " + jobs.Count + " games.");
                    }
                });
            });
        }

        /// <summary>One game, in the background. True when its file is there now.</summary>
        private bool Fetch(RomJob job, CancellationToken cancel, Action<long, long> progress)
        {
            var from = job.Place.Nas;
            var to = job.Place.Local;
            if (!File.Exists(from))
            {
                throw new FileNotFoundException(DriveThere(from) ? "This file isn't on the NAS: " + from : "The NAS can't be reached: " + Path.GetPathRoot(from));
            }

            var size = new FileInfo(from).Length;
            if (File.Exists(to))
            {
                if (new FileInfo(to).Length == size)
                {
                    return true; // already copied by hand
                }

                if (Dlg.Ask(api, "Replace the File on This PC?", to + "\n\nIt has another size than the one on the NAS ("
                    + Util.FormatSize(new FileInfo(to).Length) + ", NAS: " + Util.FormatSize(size) + ").", "Replace", "Cancel") != 0)
                {
                    return false;
                }

                // the old one goes only when the new one is complete
                var old = to + ".old";
                File.Delete(old);
                File.Move(to, old);
                try
                {
                    RomFiles.Copy(from, to, cancel, progress);
                }
                catch (Exception)
                {
                    File.Move(old, to);
                    throw;
                }

                File.Delete(old);
                return true;
            }

            var root = Path.GetPathRoot(to);
            if (!DriveThere(to))
            {
                throw new IOException("This drive isn't there: " + root);
            }

            long free = -1;
            try
            {
                free = new DriveInfo(root).AvailableFreeSpace;
            }
            catch (Exception)
            {
                // a network folder has no drive letter to ask
            }

            if (free >= 0 && free < size + 50L * 1024 * 1024)
            {
                throw new IOException("There isn't enough space on " + root + " It needs " + Util.FormatSize(size) + ", " + Util.FormatSize(free) + " is free.");
            }

            RomFiles.Copy(from, to, cancel, progress);
            return true;
        }

        private void MarkRom(RomJob job, bool installed)
        {
            var game = api.Database.Games.Get(job.Id);
            if (game == null)
            {
                return;
            }

            game.IsInstalled = installed;
            if (string.IsNullOrEmpty(game.InstallDirectory))
            {
                game.InstallDirectory = Path.GetDirectoryName(job.Place.Local);
            }

            if (installed)
            {
                game.InstallSize = (ulong)new FileInfo(job.Place.Local).Length;
            }

            api.Database.Games.Update(game);
        }

        // ------------------------------------------------------------ uninstall

        /// <summary>Deletes the local ROMs whose NAS copy is there and has the same size. Nothing else in the folder is touched.</summary>
        public void UninstallRoms(List<Game> games)
        {
            var jobs = new List<RomJob>();
            foreach (var game in games.Where(g => g.IsInstalled))
            {
                var place = PlaceOf(game);
                if (place == null || copying.Contains(game.Id))
                {
                    continue;
                }

                if (game.IsRunning || game.IsLaunching)
                {
                    Dlg.Say(api, game.Name + " Is Running", "Close the game first.");
                    return;
                }

                jobs.Add(new RomJob { Id = game.Id, Name = game.Name, Place = place });
            }

            var kept = new List<string>();
            var go = new List<RomJob>();
            long size = 0;
            var stopped = false;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                foreach (var job in jobs)
                {
                    stopped = progress.CancelToken.IsCancellationRequested;
                    if (stopped)
                    {
                        return;
                    }

                    try
                    {
                        // a file that is already gone only needs the entry changed
                        var there = File.Exists(job.Place.Local);
                        var why = there ? RomFiles.KeepBecause(job.Place.Local, job.Place.Nas) : null;
                        if (why != null)
                        {
                            kept.Add(job.Name + ": " + why);
                            continue;
                        }

                        size += there ? new FileInfo(job.Place.Local).Length : 0;
                        go.Add(job);
                    }
                    catch (Exception ex)
                    {
                        kept.Add(job.Name + ": " + ex.Message);
                    }
                }
            }, new GlobalProgressOptions("Looking for the NAS copy...", true) { IsIndeterminate = true });
            if (stopped || jobs.Count == 0)
            {
                return;
            }

            var left = kept.Count == 0 ? string.Empty : "Not uninstalled:\n - " + string.Join("\n - ", kept.ToArray());
            if (go.Count == 0)
            {
                Dlg.Say(api, "Nothing Was Uninstalled", left);
                return;
            }

            var text = (go.Count == 1 ? Path.GetFileName(go[0].Place.Local) + " is deleted from " + Path.GetPathRoot(go[0].Place.Local).TrimEnd('\\')
                    : go.Count + " files are deleted from this PC") + " (" + Util.FormatSize(size) + ").\n"
                + (go.Count == 1 ? "The copy on your NAS was found and stays." : "The copies on your NAS were found and stay.") + "\nSave files stay too."
                + (go.Count == 1 ? string.Empty : "\n\n - " + string.Join("\n - ", go.Select(j => j.Name).ToArray()))
                + (left.Length == 0 ? string.Empty : "\n\n" + left);
            if (Dlg.Ask(api, go.Count == 1 ? "Uninstall " + go[0].Name + "?" : "Uninstall " + go.Count + " Games?", text, "Cancel", "Uninstall") != 1)
            {
                return;
            }

            var done = 0;
            var failed = new List<string>();
            using (ActivityLog.Group())
            {
                foreach (var job in go)
                {
                    try
                    {
                        File.Delete(job.Place.Local);
                        done++;
                        Util.Log("ROM uninstalled: " + job.Name + ": deleted " + job.Place.Local);
                        ActivityLog.Add(ActivityLog.Games, "installed", job.Id, job.Name, "Uninstalled, still on the NAS");
                        MarkRom(job, false);
                    }
                    catch (Exception ex)
                    {
                        failed.Add(job.Name + ": " + ex.Message);
                    }
                }
            }

            if (failed.Count > 0)
            {
                Dlg.Say(api, failed.Count == 1 ? "One Wasn't Uninstalled" : failed.Count + " Weren't Uninstalled", string.Join("\n", failed.ToArray()));
            }
            else
            {
                Toast.Show(api, done == 1 ? go[0].Name + " is uninstalled." : done + " games are uninstalled.");
            }
        }
    }
}
