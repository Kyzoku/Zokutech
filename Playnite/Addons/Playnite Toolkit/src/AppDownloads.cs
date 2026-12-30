using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Puts new installers into the backup folder of Winget apps (the entry's "Directory" link).
    /// The file replaced is moved to "Extras\Old Version" there. Where a Data folder holds the installer,
    /// the small Setup.exe beside it is a wrapper and is never touched.
    /// </summary>
    internal partial class AppUpdates
    {
        private static readonly string[] InstallerTypes = { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".zip" };

        private class Download
        {
            public Guid Id;
            public string Name;
            public string Folder;
            public List<string[]> Packages = new List<string[]>(); // Winget id, file name or null
        }

        /// <summary>The entries waiting since their update was applied.</summary>
        public void DownloadQueued()
        {
            var state = Load();
            var games = InstallersWaiting(state).Select(id => api.Database.Games.Get(id)).Where(g => g != null).ToList();
            if (games.Count == 0)
            {
                Toast.Show(api, "No installers are waiting or out of date. To fetch one anyway, " +
                    "tick the app on the Apps page and choose More > Download Installer.");
                return;
            }

            DownloadFor(games);
        }

        /// <summary>
        /// Apps whose installer is still to be downloaded. An app can be queued and then get another source: a GitHub one
        /// counts until its installer was saved, one without installers not at all.
        /// </summary>
        private List<Guid> InstallersWaiting(State state)
        {
            var apps = Apps(state).ToDictionary(a => a.Id);
            return state.Queue.Where(id =>
            {
                App app;
                return apps.TryGetValue(id, out app) && (IsWingetApp(app) ||
                    (!state.Installers.ContainsKey(id) && InstallerFolder(api.Database.Games.Get(id), app.Source) != null));
            }).Union(OutOfDate(state)).ToList();
        }

        /// <summary>Winget apps whose saved installer was written before the listed release came out.</summary>
        private List<Guid> OutOfDate(State state)
        {
            var old = new List<Guid>();
            foreach (var app in Apps(state))
            {
                DateTime had;
                if (app.Ignored || app.Category != "Winget" || app.Source == null || !app.Date.HasValue ||
                    !app.Source.StartsWith("winget:", StringComparison.OrdinalIgnoreCase) ||
                    (state.Have.TryGetValue(app.Id, out had) && had >= app.Date.Value))
                {
                    continue;
                }

                var game = api.Database.Games.Get(app.Id);
                var link = game == null || game.Links == null ? null
                    : game.Links.FirstOrDefault(l => string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase));
                if (link == null || string.IsNullOrEmpty(link.Url) || !Directory.Exists(link.Url))
                {
                    continue;
                }

                try
                {
                    var files = app.Source.Substring(7).Split(';').Where(p => p.Trim().Length > 0)
                        .Select(p => p.Split('>'))
                        .Select(p => Target(link.Url, p.Length > 1 ? p[1].Trim() : null));
                    if (files.Any(f => f != null && File.GetLastWriteTime(f).Date < app.Date.Value))
                    {
                        old.Add(app.Id);
                    }
                }
                catch (InvalidOperationException)
                {
                    // unclear which file is the installer; the right-click download says why
                }
            }

            return old;
        }

        public void DownloadFor(List<Game> games)
        {
            games = DownloadHub(games);
            if (games.Count == 0)
            {
                return;
            }

            var state = Load();
            var apps = Apps(state).ToDictionary(a => a.Id);
            var downloads = new List<Download>();
            var skipped = new List<string[]>();
            foreach (var game in games.OrderBy(g => g.Name))
            {
                App app;
                if (!apps.TryGetValue(game.Id, out app) || app.Category != "Winget" || app.Source == null ||
                    !app.Source.StartsWith("winget:", StringComparison.OrdinalIgnoreCase))
                {
                    skipped.Add(new[] { game.Name, "Not a Winget app with a winget: source" });
                    continue;
                }

                var link = game.Links == null ? null
                    : game.Links.FirstOrDefault(l => string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase));
                if (link == null || string.IsNullOrEmpty(link.Url) || !Directory.Exists(link.Url))
                {
                    skipped.Add(new[] { game.Name, link == null ? "No Directory link" : "Folder not found: " + link.Url });
                    continue;
                }

                var download = new Download { Id = game.Id, Name = game.Name, Folder = link.Url };
                foreach (var part in app.Source.Substring(7).Split(';').Where(p => p.Trim().Length > 0))
                {
                    var pair = part.Split('>');
                    download.Packages.Add(new[] { pair[0].Trim(), pair.Length > 1 ? pair[1].Trim() : null });
                }

                if (download.Packages.Count > 1 && download.Packages.Any(p => p[1] == null))
                {
                    skipped.Add(new[] { game.Name, "Several packages, so each needs a file name in its source (winget:Id>File.exe; ...)" });
                    continue;
                }

                downloads.Add(download);
            }

            var ticks = new List<CheckBox>();
            if (downloads.Count == 0)
            {
                Results("Nothing to Download", "These can't be downloaded.", panel => Dlg.AddGroup(panel, "Can't Download", null, skipped));
                return;
            }

            var list = new Dlg.Table(new double[] { 34, 200, 0 }, string.Empty, "App", "Saved In");
            foreach (var download in downloads)
            {
                var tick = new CheckBox { IsChecked = true };
                ticks.Add(tick);
                list.Add(tick, Dlg.OneLine(download.Name), Dlg.OneLine(download.Folder, true));
            }

            var body = new DockPanel();
            if (skipped.Count > 0)
            {
                var cant = new StackPanel();
                Dlg.AddGroup(cant, "Can't Download", null, skipped);
                var scroll = PageParts.Scroll(cant);
                scroll.MaxHeight = 150;
                var tile = Dlg.Tile(scroll, new Thickness(14, 12, 14, 12));
                tile.Margin = new Thickness(0, 12, 0, 0);
                DockPanel.SetDock(tile, Dock.Bottom);
                body.Children.Add(tile);
            }

            body.Children.Add(list.Element);
            if (!Window("Download Installers", "The old installer moves to Extras\\Old Version. Files that haven't changed are left alone.",
                body, 820, "Download Ticked", null, null, ticks))
            {
                return;
            }

            var chosen = downloads.Where((d, i) => ticks[i].IsChecked == true).ToList();
            var replaced = new List<string[]>();
            var same = new List<string[]>();
            var problems = new List<string[]>();
            var done = new List<Guid>();
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = chosen.Sum(d => d.Packages.Count);
                foreach (var download in chosen)
                {
                    var ok = true;
                    foreach (var package in download.Packages)
                    {
                        if (progress.CancelToken.IsCancellationRequested)
                        {
                            return;
                        }

                        progress.Text = "Downloading " + download.Name + "...";
                        try
                        {
                            var file = Fetch(download.Folder, package[0], package[1], progress.CancelToken);
                            if (file == null)
                            {
                                same.Add(new[] { download.Name, package[0] });
                            }
                            else
                            {
                                replaced.Add(new[] { download.Name, file });
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }
                        catch (Exception ex)
                        {
                            ok = false;
                            logger.Warn(ex, "Playnite Toolkit: couldn't download " + package[0]);
                            problems.Add(new[] { download.Name, package[0] + ": " + ex.Message + " It stays waiting." });
                        }

                        progress.CurrentProgressValue++;
                    }

                    if (ok)
                    {
                        done.Add(download.Id);
                    }
                }
            }, new GlobalProgressOptions("Downloading installers...", true) { IsIndeterminate = false });

            state = Load();
            state.Queue.RemoveAll(done.Contains);
            foreach (var app in Apps(state).Where(a => done.Contains(a.Id) && a.Date.HasValue))
            {
                state.Have[app.Id] = app.Date.Value;
            }

            Save(state);

            Results("Installer Downloads", replaced.Count + problems.Count + same.Count == 0 ? "Nothing was downloaded."
                : replaced.Count + " new, " + same.Count + " unchanged, " + problems.Count + (problems.Count == 1 ? " problem." : " problems."), panel =>
            {
                Dlg.AddGroup(panel, "New", new SolidColorBrush(Ui.Good), replaced);
                Dlg.AddGroup(panel, "Already the Same", null, same);
                Dlg.AddGroup(panel, "Problems", new SolidColorBrush(Ui.Warn), problems);
            });
        }

        /// <summary>A window that only tells something, in groups.</summary>
        private void Results(string heading, string subtitle, Action<Panel> fill)
        {
            var panel = new StackPanel();
            fill(panel);
            UIElement body = null;
            if (panel.Children.Count > 0)
            {
                body = Dlg.Tile(PageParts.Scroll(panel), new Thickness(14, 12, 14, 12));
            }

            var window = Dlg.Shell(api, heading, subtitle, body ?? new StackPanel(), null, new Button { Content = "Close", IsCancel = true, IsDefault = true, Tag = Look.Primary });
            window.Width = 620;
            window.MaxHeight = SystemParameters.WorkArea.Height * 0.85;
            window.SizeToContent = SizeToContent.Height;
            window.ShowDialog();
        }

        private static void AddSection(List<string> report, string title, List<string> lines)
        {
            if (lines.Count > 0)
            {
                report.Add(title + ":");
                report.AddRange(lines);
                report.Add(string.Empty);
            }
        }

        /// <summary>The path written, or null if the file there is already this one.</summary>
        private static string Fetch(string folder, string id, string fileName, CancellationToken cancel)
        {
            var temp = Util.NewTempDir();
            try
            {
                var target = Target(folder, fileName);
                var file = RunDownload(temp, id, null, cancel);
                file = OutOfZip(file) ?? file;
                var extension = Path.GetExtension(file).ToLowerInvariant();
                if (target != null && !string.Equals(Path.GetExtension(target), extension, StringComparison.OrdinalIgnoreCase))
                {
                    // ask for the kind you already keep
                    var wanted = Path.GetExtension(target).ToLowerInvariant();
                    // Winget names kinds by the tool that built them, so several can give the same extension
                    var types = wanted == ".exe" ? new[] { "exe", "inno", "nullsoft", "burn" }
                        : wanted == ".msi" ? new[] { "wix", "msi" }
                        : wanted == ".msix" ? new[] { "msix" } : new string[0];
                    foreach (var type in types)
                    {
                        var other = Path.Combine(temp, type);
                        try
                        {
                            file = RunDownload(other, id, type, cancel);
                            extension = Path.GetExtension(file).ToLowerInvariant();
                            break;
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    }

                    if (!string.Equals(wanted, extension, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("Winget offers a " + extension + " file but you keep " +
                            Path.GetFileName(target) + "; nothing was changed");
                    }
                }

                if (target == null)
                {
                    var data = Path.Combine(folder, "Data");
                    target = Path.Combine(Directory.Exists(data) ? data : folder,
                        fileName ?? "Setup" + extension);
                }

                if (File.Exists(target))
                {
                    if (SameFile(file, target))
                    {
                        return null;
                    }

                    RefuseSet(target);
                    var old = Path.Combine(folder, "Extras", "Old Version");
                    Directory.CreateDirectory(old);
                    var backup = Path.Combine(old, Path.GetFileName(target));
                    File.Delete(backup);
                    File.Move(target, backup);
                    try
                    {
                        File.Move(file, target);
                    }
                    catch
                    {
                        File.Delete(target);
                        File.Copy(backup, target);
                        throw;
                    }

                    try
                    {
                        File.SetLastWriteTime(backup, DateTime.Now); // Backup Expiry counts from when it was replaced
                    }
                    catch (Exception)
                    {
                    }
                }
                else
                {
                    File.Move(file, target);
                }

                return target;
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        /// <summary>
        /// Some packages (XYplorer) are a zip that only holds the installer. Takes it out, by the name in the manifest that
        /// Winget saves beside the download. Null for any other file, also a zip with the program itself.
        /// </summary>
        private static string OutOfZip(string file)
        {
            if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var folder = Path.GetDirectoryName(file);
            var inside = Directory.GetFiles(folder, "*.yaml").Select(f => NestedInstaller(File.ReadAllText(f))).FirstOrDefault(n => n != null);
            if (inside == null)
            {
                return null;
            }

            using (var zip = System.IO.Compression.ZipFile.OpenRead(file))
            {
                var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('/', '\\'), inside, StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                {
                    throw new InvalidOperationException("the .zip doesn't have " + inside + "; nothing was changed");
                }

                var target = Path.Combine(folder, "inside" + Path.GetExtension(inside).ToLowerInvariant());
                System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, target, true);
                File.SetLastWriteTime(target, DateTime.Now); // when it was fetched, as for other installers
                return target;
            }
        }

        /// <summary>The installer named in a Winget manifest for a zip; null when it has none, several, or a plain program.</summary>
        internal static string NestedInstaller(string manifest)
        {
            var type = Regex.Match(manifest, @"(?m)^[ \t-]*NestedInstallerType:\s*[""']?([\w]+)").Groups[1].Value.ToLowerInvariant();
            var files = Regex.Matches(manifest, @"(?m)^[ \t-]*RelativeFilePath:\s*[""']?([^""'\r\n]+?)[""']?\s*$").Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace('/', '\\').Replace("\\\\", "\\")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return type.Length == 0 || type == "portable" || files.Count != 1 || !InstallerTypes.Contains(Path.GetExtension(files[0]).ToLowerInvariant()) ? null : files[0];
        }

        /// <summary>The installer to replace, or null if there is none yet.</summary>
        private static string Target(string folder, string fileName)
        {
            var data = Path.Combine(folder, "Data");
            if (fileName != null)
            {
                if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    throw new InvalidOperationException("\"" + fileName + "\" is not a file name");
                }

                return new[] { Path.Combine(data, fileName), Path.Combine(folder, fileName) }.FirstOrDefault(File.Exists);
            }

            var inData = Setups(data);
            var found = inData.Count > 0 ? inData : Setups(folder);
            if (found.Count > 1)
            {
                throw new InvalidOperationException("more than one Setup file, so it isn't clear which to replace");
            }

            if (OnlyWrapper(folder))
            {
                throw new InvalidOperationException("Setup.exe looks like your wrapper and there is no installer in Data");
            }

            return found.FirstOrDefault();
        }

        /// <summary>True when the folder has the user's small Setup.exe wrapper and no Setup file in Data: a tiny one beside a Data folder is no installer.</summary>
        private static bool OnlyWrapper(string folder)
        {
            var data = Path.Combine(folder, "Data");
            var root = Setups(folder);
            return Directory.Exists(data) && Setups(data).Count == 0 && root.Count == 1 && (new FileInfo(root[0]).Length < 1024 * 1024 || Starters.Is(root[0]));
        }

        private static List<string> Setups(string folder)
        {
            return !Directory.Exists(folder) ? new List<string>()
                : Directory.GetFiles(folder, "Setup.*")
                    .Where(f => InstallerTypes.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .ToList();
        }

        private static string RunDownload(string folder, string id, string type, CancellationToken cancel, string version = null, bool alone = false)
        {
            Directory.CreateDirectory(folder);
            var start = new ProcessStartInfo("winget", "download --id \"" + id.Replace("\"", string.Empty) +
                "\" --exact --source winget --download-directory \"" + folder + "\"" +
                (type == null ? string.Empty : " --installer-type " + type) +
                (version == null ? string.Empty : " --version \"" + version.Replace("\"", string.Empty) + "\"") +
                (alone ? " --skip-dependencies" : string.Empty) +
                " --accept-source-agreements --accept-package-agreements --disable-interactivity")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using (var process = Process.Start(start))
            {
                var minutes = Stopwatch.StartNew();
                while (!process.WaitForExit(500))
                {
                    if (cancel.IsCancellationRequested || minutes.Elapsed.TotalMinutes > 30)
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                        cancel.ThrowIfCancellationRequested();
                        throw new TimeoutException("the download took more than 30 minutes");
                    }
                }

                // dependencies go in a subfolder and the manifest is a .yaml, so this is the installer
                var file = Directory.GetFiles(folder)
                    .FirstOrDefault(f => InstallerTypes.Contains(Path.GetExtension(f).ToLowerInvariant()));
                if ((uint)process.ExitCode == 0x8A150104 && !alone)
                {
                    return RunDownload(folder, id, type, cancel, version, true); // something it needs couldn't be had; the app's own file is enough
                }

                if ((uint)process.ExitCode == 0x8A150011)
                {
                    throw new InvalidOperationException("Winget's listing doesn't match the file on the app's site yet; try again in a day or two");
                }

                if (process.ExitCode != 0 || file == null)
                {
                    throw new InvalidOperationException("Winget couldn't download it (code 0x" + process.ExitCode.ToString("X8") + ")");
                }

                return file;
            }
        }

        private static bool SameFile(string a, string b)
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length)
            {
                return false;
            }

            using (var sha = SHA256.Create())
            using (var x = File.OpenRead(a))
            using (var y = File.OpenRead(b))
            {
                return sha.ComputeHash(x).SequenceEqual(sha.ComputeHash(y));
            }
        }
    }
}
