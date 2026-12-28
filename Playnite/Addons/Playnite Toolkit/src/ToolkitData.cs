using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>
    /// A daily zip of the Toolkit's own files (settings, lists and marks; no pictures, databases or other backups), and putting
    /// them back. A restore happens at the next start, before anything has read the files.
    /// </summary>
    internal class ToolkitData
    {
        private const string Prefix = "Toolkit Data ";
        private static readonly string[] Types = { ".json", ".jsonl", ".txt" };
        private static readonly string[] SkippedFolders = { "image-backups", "webp-originals", "portable-backups", "claude-edits/backups", "appart/backup", "appart/headers", "appart/logos", "extras", "patterns", "searchicons", "window-identity" };
        private static readonly string[] SkippedFiles = { "restore-next.json", "activity.jsonl" }; // an old activity list would hide newer lines

        private readonly IPlayniteAPI api;
        private readonly string dataPath;
        private readonly object working = new object();

        /// <summary>What a restore can be limited to. The first that fits a file is its kind; the last takes the rest.</summary>
        private class Kind
        {
            public string Name;
            public string Help;
            public Func<string, bool> Fits;
        }

        private static readonly Kind[] Kinds =
        {
            new Kind { Name = "Images", Help = "Done marks, builder settings and image source keys", Fits = f => Starts(f, "art-done", "builder-settings", "recent-colors", "images-job", "batch-skipped", "image-sources", "webp") },
            new Kind { Name = "Portable App Setups", Help = "Only if they are damaged: updates since the backup are forgotten", Fits = f => Starts(f, "portable-apps") },
            new Kind { Name = "Apps", Help = "Sources, installed files, installer backups and app images", Fits = f => Starts(f, "app-updates", "app-installed", "app-ages", "file-versions", "appart/") },
            new Kind { Name = "Search Sites", Help = "Your list of sites", Fits = f => Starts(f, "search-sites") },
            new Kind { Name = "Steam Guides", Help = "Kept games, turned-down matches and check dates", Fits = f => Starts(f, "steam-guides", "kept-guides") },
            new Kind { Name = "Claude Edits", Help = "Exchange folder and dropped links", Fits = f => Starts(f, "claude-edits/") },
            new Kind { Name = "Owned Games", Help = "Upload settings and Steam matches", Fits = f => Starts(f, "owned-games/") },
            new Kind { Name = "Everything Else", Help = "Automatic tasks, Keep For, window sizes and columns", Fits = f => true }
        };

        private class Order
        {
            public string Zip;
            public List<string> Kinds = new List<string>();
        }

        public ToolkitData(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
            this.dataPath = dataPath;
        }

        public static string Folder(IPlayniteAPI api)
        {
            return Path.Combine(api.Paths.ConfigurationPath, "ToolkitBackups", "Toolkit Data");
        }

        private static bool Starts(string file, params string[] with)
        {
            return with.Any(w => file.StartsWith(w, StringComparison.OrdinalIgnoreCase));
        }

        private static string KindOf(string file)
        {
            return Kinds.First(k => k.Fits(file)).Name;
        }

        // ------------------------------------------------------------ making one

        /// <summary>The files that go in a backup, as names below the data folder with forward slashes.</summary>
        public static List<string> Files(string dataPath)
        {
            var found = new List<string>();
            Collect(dataPath, string.Empty, found);
            return found;
        }

        private static void Collect(string folder, string below, List<string> found)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(folder))
            {
                var name = below + Path.GetFileName(file);
                if (Types.Contains(Path.GetExtension(file).ToLowerInvariant()) && !SkippedFiles.Contains(name.ToLowerInvariant()))
                {
                    found.Add(name);
                }
            }

            foreach (var dir in Directory.GetDirectories(folder))
            {
                var name = below + Path.GetFileName(dir);
                if (!SkippedFolders.Contains(name.ToLowerInvariant()))
                {
                    Collect(dir, name + "/", found);
                }
            }
        }

        /// <summary>Writes a backup. The zip gets its name only once it is complete.</summary>
        public static void Make(string dataPath, string zipFile)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(zipFile));
            var half = zipFile + ".tmp";
            try
            {
                using (var stream = new FileStream(half, FileMode.Create))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var name in Files(dataPath))
                    {
                        // read first: a file that can't be read must not leave an empty one in the zip
                        var bytes = Read(Path.Combine(dataPath, name.Replace('/', Path.DirectorySeparatorChar)));
                        using (var to = zip.CreateEntry(name, CompressionLevel.Optimal).Open())
                        {
                            to.Write(bytes, 0, bytes.Length);
                        }
                    }
                }

                File.Delete(zipFile);
                File.Move(half, zipFile);
            }
            finally
            {
                File.Delete(half);
            }
        }

        private static byte[] Read(string file)
        {
            using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var memory = new MemoryStream())
            {
                from.CopyTo(memory);
                return memory.ToArray();
            }
        }

        /// <summary>Once a day, in the background.</summary>
        public void RunIfDue()
        {
            var last = AutoTasks.LastRan(AutoTasks.DataBackup);
            if (!AutoTasks.IsOn(AutoTasks.DataBackup) || (last.HasValue && last.Value.Date == DateTime.Today))
            {
                return;
            }

            Task.Run(() =>
            {
                lock (working)
                {
                    try
                    {
                        var zip = Path.Combine(Folder(api), Prefix + DateTime.Now.ToString("yyyy-MM-dd") + ".zip");
                        if (!File.Exists(zip))
                        {
                            Make(dataPath, zip);
                            Util.Log("Toolkit data backup: " + Path.GetFileName(zip) + ", " + Util.FormatSize(new FileInfo(zip).Length));
                        }

                        AutoTasks.Ran(AutoTasks.DataBackup);
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Toolkit data backup failed: " + ex.Message); // tried again in half an hour
                    }
                }
            });
        }

        // ------------------------------------------------------------ putting one back

        /// <summary>Lets the user pick a backup and what to take from it. The files change at the next start.</summary>
        public void Restore()
        {
            var folder = Folder(api);
            var zips = !Directory.Exists(folder) ? new List<FileInfo>()
                : Directory.GetFiles(folder, "*.zip").Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).ToList();
            if (zips.Count == 0)
            {
                Dlg.Say(api, "No Backup Yet", "The first one is made within half an hour of Playnite starting, then once a day.");
                return;
            }

            var pick = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var zip in zips)
            {
                pick.Items.Add(new ComboBoxItem
                {
                    Content = zip.LastWriteTime.ToString("D") + ", " + zip.LastWriteTime.ToString("t") +
                        (zip.Name.IndexOf("before restore", StringComparison.OrdinalIgnoreCase) >= 0 ? "  (before a restore)" : string.Empty),
                    Tag = zip.FullName
                });
            }

            var body = new StackPanel();
            body.Children.Add(pick);
            var list = new StackPanel();
            var boxes = new List<CheckBox>();
            foreach (var kind in Kinds)
            {
                var line = new StackPanel();
                line.Children.Add(Ui.Text(kind.Name));
                line.Children.Add(Ui.Muted(kind.Help));
                var box = new CheckBox { Content = line, Tag = kind.Name, Margin = new Thickness(0, 5, 0, 5), VerticalContentAlignment = VerticalAlignment.Center };
                boxes.Add(box);
                list.Children.Add(box);
            }

            var tile = Dlg.Tile(list, new Thickness(14, 8, 14, 8));
            tile.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(tile);

            var ok = new Button { Content = "Restore", Tag = Look.Primary, IsDefault = true };
            var window = Dlg.Shell(api, "Restore Toolkit Data", "The files are put back the next time Playnite starts. Today's are saved first.", body, null,
                new Button { Content = "Cancel", IsCancel = true }, ok);
            window.Width = 520;
            window.SizeToContent = SizeToContent.Height;
            Action count = () => ok.IsEnabled = boxes.Any(b => b.IsEnabled && b.IsChecked == true);
            Action show = () =>
            {
                var there = new HashSet<string>();
                try
                {
                    using (var zip = ZipFile.OpenRead((string)((ComboBoxItem)pick.SelectedItem).Tag))
                    {
                        there = new HashSet<string>(zip.Entries.Select(e => KindOf(e.FullName)));
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Toolkit data backup: couldn't read a zip: " + ex.Message);
                }

                foreach (var box in boxes)
                {
                    box.IsEnabled = there.Contains((string)box.Tag);
                    box.IsChecked = box.IsEnabled && (string)box.Tag != "Portable App Setups";
                }

                count();
            };
            boxes.ForEach(b => b.Click += delegate { count(); });
            pick.SelectionChanged += delegate { show(); };
            pick.SelectedIndex = 0;
            ok.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true)
            {
                return;
            }

            var order = new Order
            {
                Zip = (string)((ComboBoxItem)pick.SelectedItem).Tag,
                Kinds = boxes.Where(b => b.IsEnabled && b.IsChecked == true).Select(b => (string)b.Tag).ToList()
            };
            Util.WriteText(OrderFile(dataPath), JsonConvert.SerializeObject(order, Formatting.Indented));
            Util.Log("Restore Toolkit Data: " + Path.GetFileName(order.Zip) + ", " + string.Join(", ", order.Kinds.ToArray()));
            Dlg.Say(api, "Restart Playnite to Finish", "The files are put back as soon as Playnite starts again.");
        }

        private static string OrderFile(string dataPath)
        {
            return Path.Combine(dataPath, "restore-next.json");
        }

        /// <summary>At the start, before any file is read: does the restore that was asked for. Null = there was none.</summary>
        public static string FinishRestore(string dataPath, string backups)
        {
            var file = OrderFile(dataPath);
            if (!File.Exists(file))
            {
                return null;
            }

            try
            {
                var order = JsonConvert.DeserializeObject<Order>(Util.ReadText(file));
                File.Delete(file); // first, so a problem can't come back at every start
                Make(dataPath, Path.Combine(backups, Prefix + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + " before restore.zip"));
                var count = Put(dataPath, order.Zip, order.Kinds);
                Util.Log("Restore Toolkit Data: " + count + " file(s) put back");
                return "The Toolkit's data was restored (" + count + (count == 1 ? " file)." : " files).");
            }
            catch (Exception ex)
            {
                Util.Log("Restore Toolkit Data failed: " + ex.Message);
                return "The Toolkit's data couldn't be restored: " + ex.Message;
            }
        }

        /// <summary>Puts the files of the chosen kinds back, never outside the data folder.</summary>
        public static int Put(string dataPath, string zipFile, List<string> kinds)
        {
            var root = Path.GetFullPath(dataPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var texts = new List<KeyValuePair<string, string>>();
            using (var zip = ZipFile.OpenRead(zipFile))
            {
                foreach (var entry in zip.Entries.Where(e => kinds.Contains(KindOf(e.FullName))))
                {
                    var target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !Types.Contains(Path.GetExtension(target).ToLowerInvariant()))
                    {
                        continue;
                    }

                    using (var reader = new StreamReader(entry.Open()))
                    {
                        texts.Add(new KeyValuePair<string, string>(target, reader.ReadToEnd()));
                    }
                }
            }

            // everything was readable, so start writing
            foreach (var text in texts)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(text.Key));
                Util.WriteText(text.Key, text.Value);
            }

            return texts.Count;
        }
    }
}
