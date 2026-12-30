using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Installer backups of apps that come from GitHub, kept the way those of Winget apps are: Setup.* in the entry's
    /// Directory folder, with one older copy in Extras\Old Version. Nothing is installed here.
    /// </summary>
    internal partial class AppUpdates
    {
        /// <summary>The installer of an app that was backed up last.</summary>
        private class SavedInstaller
        {
            public string Tag;     // the release it is from
            public string Version;
            public string File;    // its name on GitHub
            public string Path;    // where it is now
            public DateTime On;
            public string Was;     // its name in Data before its kind changed; the user's wrapper still opens that one
        }

        /// <summary>An installer backup that fails day after day.</summary>
        private class BackupTrouble
        {
            public int Days;
            public DateTime Last;
        }

        private const int TroubleDays = 3; // after this many it is tried once a week, without another word

        /// <summary>
        /// The folder the installers of a GitHub app go in, or null when it keeps none: a portable app, one without a
        /// Directory link, or one whose link leads to where the program itself is.
        /// </summary>
        private string InstallerFolder(Game game, string source)
        {
            if (game == null || GitHubRepo(source) == null || !IsApp(game) || IsPortable(game) || InCategory(game, "Apps (Android)"))
            {
                return null;
            }

            var link = game.Links == null ? null : game.Links.FirstOrDefault(l => string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase));
            var folder = link == null ? null : link.Url;
            if (string.IsNullOrEmpty(folder) || !Path.IsPathRooted(folder) || !Directory.Exists(folder))
            {
                return null;
            }

            folder = Path.GetFullPath(folder).TrimEnd('\\');
            var system = new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)", "SystemRoot", "LOCALAPPDATA", "APPDATA", "ProgramData" }
                .Select(Environment.GetEnvironmentVariable).Where(p => !string.IsNullOrEmpty(p));
            string program;
            if (!LoadInstalled().Files.TryGetValue(game.Id, out program))
            {
                program = DerivedFile(game);
            }

            return folder.Length <= 3 || system.Any(p => PortableFiles.Inside(folder, p)) || (!string.IsNullOrEmpty(program) && Path.IsPathRooted(program) && PortableFiles.Inside(program, folder))
                ? null : folder;
        }

        private static List<JToken> FilesOf(JToken release)
        {
            var files = release["assets"] as JArray;
            return files == null ? new List<JToken>() : files.Where(f => InstallerFiles.Fits((string)f["name"])).ToList();
        }

        /// <summary>
        /// Backs up the newest installer if that isn't done yet. Null = it is there, otherwise why not. Unclear: the user has
        /// to pick the file.
        /// </summary>
        private string BackUpHub(Game game, bool again, CancellationToken cancel, Action<long, long> step, out bool unclear, out bool fresh)
        {
            unclear = fresh = false;
            string source, picked;
            var state = Load();
            state.Sources.TryGetValue(game.Id, out source);
            state.InstallerPick.TryGetValue(game.Id, out picked);
            var folder = InstallerFolder(game, source);
            if (folder == null)
            {
                return "it has no folder for installer backups (a link named Directory)";
            }

            var repo = GitHubRepo(source);
            if (again)
            {
                AskHubAgain(repo);
            }

            JToken rolling;
            var release = LatestHub(repo, out rolling);
            var tag = (string)release["tag_name"] ?? string.Empty;
            SavedInstaller saved;
            if (state.Installers.TryGetValue(game.Id, out saved) && saved.Tag == tag && File.Exists(saved.Path) && !again &&
                (picked == null || PortableFiles.SameAsset(picked, new[] { saved.File }).Count == 1))
            {
                return null;
            }

            var files = FilesOf(release);
            // his own wrapper stays as it is; asked for by hand, the installer goes in Data beside whatever is there
            var target = again && OnlyWrapper(folder) ? null : Target(folder, null);
            var name = InstallerFiles.Pick(files.Select(f => (string)f["name"]), picked, target == null ? null : Path.GetExtension(target), out unclear);
            if (name == null)
            {
                return unclear ? "more than one file could be the installer; pick one in its window" : "its release has no installer for Windows";
            }

            var temp = Util.NewTempDir();
            try
            {
                var file = DownloadAsset(files.First(f => (string)f["name"] == name), temp, cancel, step);
                file = TakeInstaller(file, temp) ?? file;
                var placed = PutInstaller(folder, file, target);
                fresh = placed != null;
                var now = placed ?? target;
                var was = target != null && !string.Equals(target, now, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(target) : saved == null ? null : saved.Was;
                state = Load();
                state.Installers[game.Id] = new SavedInstaller
                {
                    Tag = tag, Version = Tag(release), File = name, Path = now, On = DateTime.Now,
                    Was = WrapperOf(folder, now) == null || Starters.Is(WrapperOf(folder, now)) || string.Equals(was, Path.GetFileName(now), StringComparison.OrdinalIgnoreCase) ? null : was
                };
                Save(state);
                FixInstallAction(game, folder, now);
                return null;
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        /// <summary>
        /// Puts a file in the place of the installer that is there; that one moves to Extras\Old Version. Null when it is the
        /// same file. Another kind of installer than before gets its own ending.
        /// </summary>
        private static string PutInstaller(string folder, string file, string target)
        {
            var kind = Path.GetExtension(file).ToLowerInvariant();
            if (target != null && SameFile(file, target))
            {
                return null;
            }

            if (target != null)
            {
                RefuseSet(target);
            }

            var data = Path.Combine(folder, "Data");
            var place = target != null ? Path.Combine(Path.GetDirectoryName(target), "Setup" + kind) : Path.Combine(Directory.Exists(data) ? data : folder, "Setup" + kind);
            string backup = null;
            if (target != null)
            {
                var old = Path.Combine(folder, "Extras", "Old Version");
                Directory.CreateDirectory(old);
                backup = Path.Combine(old, Path.GetFileName(target));
                File.Delete(backup);
                File.Move(target, backup);
            }

            try
            {
                File.Move(file, place);
            }
            catch
            {
                if (backup != null)
                {
                    File.Delete(place);
                    File.Copy(backup, target);
                }

                throw;
            }

            try
            {
                File.SetLastWriteTime(place, DateTime.Now);
                if (backup != null)
                {
                    File.SetLastWriteTime(backup, DateTime.Now); // Backup Expiry counts from when it was replaced
                }
            }
            catch (Exception)
            {
            }

            return place;
        }

        /// <summary>In the daily run: the new installers of GitHub apps, a few a day.</summary>
        private void BackUpHubWaiting()
        {
            var state = Load();
            var done = 0;
            var pick = new List<string>();
            foreach (var app in Apps(state).Where(a => !a.Ignored && GitHubRepo(a.Source) != null && !state.NoInstaller.Contains(a.Id)).OrderBy(a => a.Name))
            {
                var game = api.Database.Games.Get(app.Id);
                var place = InstallerFolder(game, app.Source);
                if (place == null || OnlyWrapper(place))
                {
                    continue; // with only a wrapper there, Back Up Now has to put the first one in Data
                }

                BackupTrouble trouble;
                if (state.InstallerTrouble.TryGetValue(app.Id, out trouble) && trouble.Days >= TroubleDays && trouble.Last > DateTime.Now.AddDays(-7))
                {
                    continue;
                }

                if (done >= 5)
                {
                    break; // the rest tomorrow
                }

                try
                {
                    bool unclear, fresh;
                    var problem = BackUpHub(game, false, CancellationToken.None, (got, size) => { }, out unclear, out fresh);
                    done += fresh ? 1 : 0;
                    if (trouble != null)
                    {
                        var better = Load();
                        better.InstallerTrouble.Remove(app.Id);
                        Save(better);
                    }

                    if (problem != null || fresh)
                    {
                        Util.Log("Installer backup (GitHub): " + game.Name + ": " + (problem ?? "done"));
                        if (fresh)
                        {
                            // "no installer in its release" and the like come back every day and aren't failures
                            SavedInstaller got;
                            NoteInstaller(game, Load().Installers.TryGetValue(game.Id, out got) ? got.Version : null, null);
                        }
                    }

                    if (unclear && !state.InstallerAsked.Contains(app.Id))
                    {
                        pick.Add(game.Name);
                        var latest = Load();
                        latest.InstallerAsked.Add(app.Id);
                        Save(latest);
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: no installer backup of " + game.Name);
                    Util.Log("Installer backup (GitHub): " + game.Name + ": " + Explain(ex));
                    var web = ex as WebException;
                    var response = web == null ? null : web.Response as HttpWebResponse;
                    var limit = response != null && ((int)response.StatusCode == 403 || (int)response.StatusCode == 429);
                    if (trouble == null || trouble.Days < TroubleDays)
                    {
                        NoteInstaller(game, null, Explain(ex));
                    }

                    if (!limit && (web == null || response != null)) // being offline isn't the app's fault
                    {
                        NoteTrouble(game, Explain(ex));
                    }

                    if (limit)
                    {
                        break; // GitHub's hourly limit
                    }
                }
            }

            if (pick.Count > 0)
            {
                api.Notifications.Add(new NotificationMessage("toolkit-installer-pick", "Playnite Toolkit: pick the installer to back up for " + string.Join(", ", pick.ToArray()) +
                    ". Click the app's name on the Apps page, then choose it under Installer.", NotificationType.Info, () =>
                    {
                        if (OpenAppsPage != null)
                        {
                            OpenAppsPage();
                        }
                    }));
            }
        }

        /// <summary>Counts the days a backup fails; on the last one the user is told, and it stops asking every day.</summary>
        private void NoteTrouble(Game game, string why)
        {
            var state = Load();
            BackupTrouble trouble;
            if (!state.InstallerTrouble.TryGetValue(game.Id, out trouble))
            {
                state.InstallerTrouble[game.Id] = trouble = new BackupTrouble();
            }

            if (trouble.Last.Date == DateTime.Today)
            {
                return;
            }

            trouble.Last = DateTime.Now;
            trouble.Days++;
            Save(state);
            if (trouble.Days == TroubleDays)
            {
                Util.Log("Installer backup (GitHub): " + game.Name + " failed " + TroubleDays + " days in a row; now tried once a week");
                api.Notifications.Add(new NotificationMessage("toolkit-installer-trouble-" + game.Id, "Playnite Toolkit: the installer of " + game.Name +
                    " couldn't be backed up " + TroubleDays + " days in a row (" + why + "). It is tried once a week from now on. Click to open the app.",
                    NotificationType.Info, () => OpenApp(game)));
            }
        }

        /// <summary>Download Installer, for the GitHub apps among the chosen ones. Returns the others.</summary>
        private List<Game> DownloadHub(List<Game> games)
        {
            var state = Load();
            Func<Game, bool> mine = game =>
            {
                string source;
                return state.Sources.TryGetValue(game.Id, out source) && InstallerFolder(game, source) != null;
            };
            var hub = games.Where(mine).OrderBy(g => g.Name).ToList();
            if (hub.Count == 0)
            {
                return games;
            }

            var good = new List<string>();
            var same = new List<string>();
            var bad = new List<string>();
            Work("Downloading installers...", "Couldn't Back Up the Installers", progress =>
            {
                foreach (var game in hub)
                {
                    progress.CancelToken.ThrowIfCancellationRequested();
                    try
                    {
                        bool unclear, fresh;
                        var problem = BackUpHub(game, true, progress.CancelToken, Percent(progress, "Downloading the installer of " + game.Name + "..."), out unclear, out fresh);
                        (problem != null ? bad : fresh ? good : same).Add(game.Name + (problem == null ? string.Empty : ": " + problem));
                        if (problem == null)
                        {
                            var latest = Load();
                            if (latest.Queue.RemoveAll(id => id == game.Id) > 0 | latest.InstallerTrouble.Remove(game.Id))
                            {
                                Save(latest); // queued while it still had another source, or it failed before
                            }

                            if (fresh)
                            {
                                SavedInstaller got;
                                NoteInstaller(game, latest.Installers.TryGetValue(game.Id, out got) ? got.Version : null, null, true);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "Playnite Toolkit: no installer backup of " + game.Name);
                        bad.Add(game.Name + ": " + Explain(ex));
                    }
                }
            });
            var lines = new List<string>();
            AddSection(lines, "New installers", good);
            AddSection(lines, "Already the same file", same);
            AddSection(lines, "Not backed up", bad);
            if (lines.Count > 0)
            {
                Util.Log("Installer backup (GitHub): " + string.Join(" | ", lines.Where(l => l.Length > 0).ToArray()));
                if (bad.Count == 0)
                {
                    Toast.Show(api, good.Count > 0 ? "Backed up: " + string.Join(", ", good.ToArray()) + "." : "You already have the newest installer.");
                }
                else
                {
                    Dlg.Say(api, "Installer Backup", string.Join("\n", lines.ToArray()).Trim());
                }
            }

            return games.Except(hub).ToList();
        }

        /// <summary>Turning the mouse wheel over a closed list scrolls the window; it doesn't pick something else unnoticed.</summary>
        private static void NoWheel(ComboBox box)
        {
            box.PreviewMouseWheel += (sender, e) =>
            {
                if (box.IsDropDownOpen)
                {
                    return;
                }

                e.Handled = true;
                var parent = System.Windows.Media.VisualTreeHelper.GetParent(box) as UIElement;
                if (parent != null)
                {
                    parent.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = box });
                }
            };
        }

        /// <summary>The Installer part of the app's window. Null when the app keeps no installers this way.</summary>
        private UIElement InstallerTile(Game game, App app, Action<Action> act)
        {
            var folder = InstallerFolder(game, app.Source);
            if (folder == null)
            {
                return null;
            }

            var id = game.Id;
            var state = Load();
            SavedInstaller saved;
            string picked;
            state.Installers.TryGetValue(id, out saved);
            state.InstallerPick.TryGetValue(id, out picked);
            var part = new StackPanel();
            part.Children.Add(TileHead("Installer", "One older installer is kept too.", SmallButton("Back Up Now", () => act(() => DownloadHub(new List<Game> { game })))));

            var known = saved == null ? picked : saved.File;
            var box = new ComboBox { IsEnabled = false };
            box.Items.Add(new ComboBoxItem { Content = known ?? "Looking at GitHub..." });
            box.SelectedIndex = 0;
            NoWheel(box);
            part.Children.Add(SetupRow("File", box, null));
            string there = null;
            try
            {
                there = Target(folder, null);
            }
            catch (InvalidOperationException)
            {
                // more than one Setup file; Back Up Now says so
            }

            var repo = GitHubRepo(app.Source);
            Task.Run(() =>
            {
                List<string> names = null;
                string best = null;
                var unclear = false;
                var problem = "Its release has no file for Windows";
                try
                {
                    JToken rolling;
                    names = FilesOf(LatestHub(repo, out rolling)).Select(f => (string)f["name"]).OrderBy(n => InstallerFiles.Installs(n) ? 0 : 1).ThenBy(n => n).ToList();
                    best = InstallerFiles.Pick(names, picked, there == null ? null : Path.GetExtension(there), out unclear);
                }
                catch (Exception ex)
                {
                    names = new List<string>();
                    problem = known ?? Explain(ex);
                }

                box.Dispatcher.BeginInvoke(new Action(() =>
                {
                    box.Items.Clear();
                    foreach (var name in names)
                    {
                        box.Items.Add(new ComboBoxItem { Content = name, Tag = name, ToolTip = InstallerFiles.Installs(name) ? null : name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? "An installer in it is taken out" : "Not an installer" });
                    }

                    if (names.Count == 0 || best == null)
                    {
                        box.Items.Insert(0, new ComboBoxItem { Content = names.Count == 0 ? problem : unclear ? "Pick the installer" : "None is clearly the installer; pick one" });
                    }

                    box.SelectedIndex = best == null ? 0 : names.IndexOf(best);
                    box.IsEnabled = names.Count > 0;
                    box.SelectionChanged += delegate
                    {
                        var chosen = box.SelectedItem == null ? null : (string)((ComboBoxItem)box.SelectedItem).Tag;
                        if (chosen != null && names.Contains(chosen))
                        {
                            var latest = Load();
                            latest.InstallerPick[id] = chosen;
                            Save(latest);
                        }
                    };
                }));
            });

            var place = Cell(Ui.Text(folder), folder);
            place.Margin = new Thickness(0);
            part.Children.Add(SetupRow("Folder", place, null));
            var have = saved != null && File.Exists(saved.Path) ? Path.GetFileName(saved.Path) + "  \u00B7  " + saved.Version + "  \u00B7  " + Day(saved.On)
                : there != null ? Path.GetFileName(there) + "  \u00B7  " + Day(File.GetLastWriteTime(there)) : OnlyWrapper(folder) ? "None yet. Back Up Now puts it in Data as Setup" : "None yet";
            part.Children.Add(SetupRow("Saved", Ui.Text(have), null));
            if (game.IsInstalled)
            {
                string from;
                var opens = new StackPanel();
                opens.Children.Add(Ui.Text(WhatOpens(game, folder, there, out from)));
                opens.Children.Add(Ui.Muted(from));
                part.Children.Add(SetupRow("Opens", opens, null));
            }

            var on = Dlg.Switch(new CheckBox { IsChecked = !state.NoInstaller.Contains(id) });
            on.Click += delegate
            {
                var latest = Load();
                latest.NoInstaller.RemoveAll(i => i == id);
                if (on.IsChecked != true)
                {
                    latest.NoInstaller.Add(id);
                }

                Save(latest);
            };
            part.Children.Add(SwitchLine(on, "Back Up Its Installer", "When a new version is found."));
            return part;
        }
    }
}
