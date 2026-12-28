using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualBasic.FileIO;
using Newtonsoft.Json;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>
    /// Every kind of backup the Toolkit makes: how big it is, how long it is kept, and clearing it
    /// (by hand or once a day). Backups go to the Recycle Bin; leftover temp downloads are deleted.
    /// </summary>
    internal class ToolkitCleanup
    {
        private const string NotificationId = "toolkit-backup-expiry";
        private static readonly int[] KeepChoices = { 7, 30, 90, 365, 0 };
        private static readonly string[] KeepNames = { "7 Days", "30 Days", "90 Days", "1 Year", "Forever" };

        private readonly IPlayniteAPI api;
        private readonly string dataPath;
        private readonly object working = new object();
        private DateTime askedOn; // the "can be cleared" notice shows once a day at most

        private class Settings
        {
            public Dictionary<string, int> KeepDays = new Dictionary<string, int>(); // 0 = forever
            public Dictionary<string, bool> Ticked = new Dictionary<string, bool>();
            public bool Confirmed; // automatic expiry waits for one yes
        }

        private class Item
        {
            public string Path;
            public DateTime Date;
            public long Size;
            public bool IsFolder;
        }

        private class Group
        {
            public string Key;
            public string Name;
            public string Help;
            public string Folder;   // for Open Folder
            public bool Temp;       // always cleared, deleted for good
            public int AlwaysKeep;  // this many of the newest stay, however old
            public List<Item> Items = new List<Item>();
        }

        public ToolkitCleanup(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
            this.dataPath = dataPath;
        }

        // ------------------------------------------------------------ settings

        private string SettingsFile { get { return Path.Combine(dataPath, "cleanup-settings.json"); } }

        private Settings Load()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    var s = JsonConvert.DeserializeObject<Settings>(Util.ReadText(SettingsFile));
                    if (s != null && s.KeepDays != null && s.Ticked != null)
                    {
                        return s;
                    }
                }
            }
            catch (Exception ex)
            {
                Util.Damaged(SettingsFile, ex);
            }

            return new Settings();
        }

        private void Save(Settings settings)
        {
            try
            {
                Util.WriteText(SettingsFile, JsonConvert.SerializeObject(settings, Formatting.Indented));
                cachedBytes = -1;
            }
            catch (Exception ex)
            {
                Util.Log("Clean up: couldn't save the settings: " + ex.Message);
            }
        }

        private static int Keep(Settings s, string key)
        {
            int days;
            return s.KeepDays.TryGetValue(key, out days) ? days : key == "installers" ? 0 : key == "data" ? 7 : 30;
        }

        private static bool Ticked(Settings s, string key)
        {
            bool on;
            return !s.Ticked.TryGetValue(key, out on) || on;
        }

        private static List<Item> Eligible(Settings s, Group group)
        {
            if (group.Temp)
            {
                return group.Items.ToList();
            }

            var days = Keep(s, group.Key);
            if (days <= 0)
            {
                return new List<Item>();
            }

            var limit = DateTime.Now.AddDays(-days);
            return group.Items.OrderByDescending(i => i.Date).Skip(group.AlwaysKeep).Where(i => i.Date < limit).ToList();
        }

        /// <summary>What a clean-up would remove now: the ticked kinds' items that are old enough.</summary>
        private List<Tuple<Group, List<Item>>> Plan(Settings s, List<Group> groups)
        {
            return groups.Where(g => Ticked(s, g.Key))
                .Select(g => Tuple.Create(g, Eligible(s, g)))
                .Where(p => p.Item2.Count > 0)
                .ToList();
        }

        private static long Bytes(List<Tuple<Group, List<Item>>> plan)
        {
            return plan.Sum(p => p.Item2.Sum(i => i.Size));
        }

        // ------------------------------------------------------------ finding

        private static long cachedBytes = -1;
        private static DateTime cachedAt;

        /// <summary>How much could be cleared now (checked at most every ten minutes).</summary>
        public long TotalBytes()
        {
            if (cachedBytes >= 0 && (DateTime.Now - cachedAt).TotalMinutes < 10)
            {
                return cachedBytes;
            }

            long total = 0;
            try
            {
                total = Bytes(Plan(Load(), Find()));
            }
            catch (Exception ex)
            {
                Util.Log("Clean up: couldn't size the backups: " + ex.Message);
            }

            cachedBytes = total;
            cachedAt = DateTime.Now;
            return total;
        }

        private List<Group> Find()
        {
            var claudeDir = Path.Combine(dataPath, "claude-edits", "Backups");
            var toolkitBackups = Path.Combine(api.Paths.ConfigurationPath, "ToolkitBackups");
            var transfer = Path.Combine(api.Paths.ConfigurationPath, "TransferBackup");

            var pictures = new Group { Key = "pictures", Name = "Replaced Pictures", Help = "Old images from Set Image, Get Images and borders.", Folder = Path.Combine(dataPath, "image-backups") };
            AddFolders(pictures, pictures.Folder);

            var claude = new Group { Key = "claude", Name = "Claude Edit Backups", Help = "Values from before each Apply. The newest is always kept.", Folder = claudeDir };
            var last = Path.Combine(dataPath, "claude-edits", "last-backup.txt");
            AddFiles(claude, claudeDir, "*", File.Exists(last) ? Util.ReadText(last).Trim() : null);

            var unpack = new Group { Key = "unpack", Name = "Unpack Backups", Help = "What Unpack replaced (TransferBackup).", Folder = transfer };
            AddFolders(unpack, transfer);

            var zips = new Group { Key = "zips", Name = "Extension Data Zips", Help = "Zips made before cleaning up extension data.", Folder = toolkitBackups };
            AddFiles(zips, toolkitBackups, "*", null);
            AddFolders(zips, toolkitBackups);
            var ownData = ToolkitData.Folder(api);
            zips.Items.RemoveAll(i => string.Equals(Path.GetFullPath(i.Path), Path.GetFullPath(ownData), StringComparison.OrdinalIgnoreCase));

            var data = new Group { Key = "data", Name = "Toolkit Data Backups", Help = "The Toolkit's own settings, lists and marks, once a day. The newest three are always kept.", Folder = ownData, AlwaysKeep = 3 };
            AddFiles(data, ownData, "*.zip", null);

            var portable = new Group { Key = "portable", Name = "Portable App Backups", Help = "Files replaced by an update, to undo it. The newest two per app are kept.", Folder = AppUpdates.PortableBackups(dataPath) };
            AddFiles(portable, portable.Folder, "*.zip", null);

            var installers = new Group { Key = "installers", Name = "Old App Installers", Help = "The previous installer in each app's Extras\\Old Version." };
            AddInstallers(installers);

            var temp = new Group { Key = "temp", Name = "Leftover Downloads", Help = "Temp files left when Playnite closed mid-download. Deleted for good.", Folder = Path.GetTempPath(), Temp = true };
            try
            {
                foreach (var dir in Directory.GetDirectories(Path.GetTempPath(), "PlayniteGameTransfer_*"))
                {
                    var date = Directory.GetLastWriteTime(dir);
                    if (date < DateTime.Now.AddHours(-1))
                    {
                        temp.Items.Add(new Item { Path = dir, Date = date, Size = Util.FolderSize(dir), IsFolder = true });
                    }
                }
            }
            catch (Exception)
            {
            }

            return new List<Group> { data, pictures, claude, unpack, zips, portable, installers, temp };
        }

        private void AddInstallers(Group group)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var game in api.Database.Games.ToList())
            {
                try
                {
                    if (!AppUpdates.IsApp(game) || game.Links == null)
                    {
                        continue;
                    }

                    var link = game.Links.FirstOrDefault(l => string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase));
                    if (link == null || string.IsNullOrEmpty(link.Url) || !Directory.Exists(link.Url))
                    {
                        continue;
                    }

                    var old = Path.Combine(link.Url, "Extras", "Old Version");
                    if (seen.Add(old))
                    {
                        AddFiles(group, old, "Setup.*", null); // only the installers the Toolkit moves there
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Clean up: couldn't look in " + game.Name + "'s folder: " + ex.Message);
                }
            }
        }

        private static void AddFolders(Group group, string folder)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (var dir in Directory.GetDirectories(folder))
            {
                group.Items.Add(new Item { Path = dir, Date = Directory.GetLastWriteTime(dir), Size = Util.FolderSize(dir), IsFolder = true });
            }
        }

        private static void AddFiles(Group group, string folder, string pattern, string except)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(folder, pattern))
            {
                if (!string.IsNullOrEmpty(except) && string.Equals(Path.GetFullPath(file), Path.GetFullPath(except), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var info = new FileInfo(file);
                group.Items.Add(new Item { Path = file, Date = info.LastWriteTime, Size = info.Length });
            }
        }

        // ------------------------------------------------------------ clearing

        private static void Remove(List<Tuple<Group, List<Item>>> plan, out int removed, out long freed, out int failed)
        {
            removed = 0;
            freed = 0;
            failed = 0;
            foreach (var part in plan)
            {
                foreach (var item in part.Item2)
                {
                    try
                    {
                        if (part.Item1.Temp)
                        {
                            Util.DeleteDir(item.Path);
                        }
                        else if (item.IsFolder)
                        {
                            FileSystem.DeleteDirectory(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                        }
                        else
                        {
                            FileSystem.DeleteFile(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                        }

                        removed++;
                        freed += item.Size;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        Util.Log("Clean up: couldn't remove " + item.Path + ": " + ex.Message);
                    }
                }
            }

            cachedBytes = -1;
            Util.Log("Clean up: removed " + removed + " item(s), " + Util.FormatSize(freed) + ", " + failed + " failed");
            if (removed > 0)
            {
                ActivityLog.Add(ActivityLog.Backups, "cleanup", null, "Old Backups", Util.FormatSize(freed) + " cleared");
            }
        }

        private static UIElement PlanList(List<Tuple<Group, List<Item>>> plan, string note)
        {
            var rows = new StackPanel();
            foreach (var part in plan)
            {
                var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var size = Ui.Text(Util.FormatSize(part.Item2.Sum(i => i.Size)));
                DockPanel.SetDock(size, Dock.Right);
                line.Children.Add(size);
                line.Children.Add(Ui.Text(part.Item1.Name));
                rows.Children.Add(line);
            }

            var panel = new StackPanel();
            panel.Children.Add(Dlg.Tile(rows, new Thickness(12, 8, 12, 8)));
            if (note != null)
            {
                var text = Ui.Muted(note);
                text.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(text);
            }

            return panel;
        }

        /// <summary>Clear what is old enough, after showing the sizes.</summary>
        public void CleanNow()
        {
            List<Tuple<Group, List<Item>>> plan = null;
            var settings = Load();
            api.Dialogs.ActivateGlobalProgress(progress => { plan = Plan(settings, Find()); },
                new GlobalProgressOptions("Looking at the backups\u2026", false));
            if (plan == null || plan.Count == 0)
            {
                Dlg.Say(api, "Nothing to Clear", "No ticked backup is older than you keep it.");
                return;
            }

            if (!Dlg.Confirm(api, "Clear " + Util.FormatSize(Bytes(plan)) + " of Backups?",
                    "They go to the Recycle Bin. Empty it to free the space.", PlanList(plan, null), "Cancel", "Clear Backups"))
            {
                return;
            }

            int removed = 0, failed = 0;
            long freed = 0;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                lock (working)
                {
                    Remove(plan, out removed, out freed, out failed);
                }
            }, new GlobalProgressOptions("Clearing backups\u2026", false));

            if (failed > 0)
            {
                Dlg.Say(api, "Some Items Stayed", removed + " item(s) removed (" + Util.FormatSize(freed) + "). " + failed + " couldn't be removed; they may be in use.");
            }
            else
            {
                Toast.Show(api, removed + " backup item(s) removed (" + Util.FormatSize(freed) + ").");
            }
        }

        // ------------------------------------------------------------ automatic expiry

        /// <summary>Once a day: ask the first time, then clear by itself.</summary>
        public void RunIfDue()
        {
            var last = AutoTasks.LastRan(AutoTasks.Expiry);
            if (!AutoTasks.IsOn(AutoTasks.Expiry) || (last.HasValue && last.Value.Date == DateTime.Today))
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    lock (working)
                    {
                        var settings = Load();
                        var plan = Plan(settings, Find());
                        if (!settings.Confirmed)
                        {
                            if (plan.Count > 0 && askedOn != DateTime.Today)
                            {
                                askedOn = DateTime.Today;
                                api.Notifications.Add(new NotificationMessage(NotificationId,
                                    "Playnite Toolkit: " + Util.FormatSize(Bytes(plan)) + " of old backups can be cleared. Click to review.",
                                    NotificationType.Info, AskFirst));
                            }

                            return;
                        }

                        AutoTasks.Ran(AutoTasks.Expiry);
                        if (plan.Count == 0)
                        {
                            return;
                        }

                        int removed, failed;
                        long freed;
                        using (ActivityLog.Auto())
                        {
                            Remove(plan, out removed, out freed, out failed);
                        }

                        if (removed > 0)
                        {
                            api.Notifications.Add(new NotificationMessage(NotificationId,
                                "Playnite Toolkit: moved " + Util.FormatSize(freed) + " of old backups to the Recycle Bin.", NotificationType.Info));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Clean up: automatic expiry failed: " + ex.Message);
                }
            });
        }

        private void AskFirst()
        {
            try
            {
                var settings = Load();
                var plan = Plan(settings, Find());
                if (plan.Count == 0)
                {
                    return;
                }

                if (!Dlg.Confirm(api, "Start Automatic Backup Expiry?", Util.FormatSize(Bytes(plan)) + " is already older than you keep it.",
                        PlanList(plan, "After this, old backups go to the Recycle Bin once a day. To stop being asked, switch Backup Expiry off in the Toolkit's Settings."),
                        "Not Now", "Turn On and Clear"))
                {
                    return;
                }

                settings.Confirmed = true;
                Save(settings);
                int removed, failed;
                long freed;
                lock (working)
                {
                    Remove(plan, out removed, out freed, out failed);
                }

                AutoTasks.Ran(AutoTasks.Expiry);
                Toast.Show(api, removed + " backup item(s) removed (" + Util.FormatSize(freed) + ")." + (failed > 0 ? " " + failed + " couldn't be removed." : string.Empty));
            }
            catch (Exception ex)
            {
                Util.Log("Clean up: " + ex.Message);
                Dlg.Say(api, "The Clean-Up Didn't Finish", ex.Message);
            }
        }

        // ------------------------------------------------------------ the Cleanup page

        private static Grid Row(params UIElement[] cells)
        {
            var grid = new Grid();
            var widths = new[] { new GridLength(30), new GridLength(1, GridUnitType.Star), new GridLength(55), new GridLength(80), new GridLength(75), new GridLength(130) };
            for (var i = 0; i < widths.Length; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[i] });
                var cell = cells[i] as FrameworkElement;
                if (cell != null)
                {
                    cell.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(cell, i);
                    grid.Children.Add(cell);
                }
            }

            return grid;
        }

        private static TextBlock Right(string text)
        {
            var block = Ui.Text(text);
            block.TextAlignment = TextAlignment.Right;
            block.Margin = new Thickness(0, 0, 8, 0);
            return block;
        }

        public UIElement View(Action<ToolEntry> pick, ToolEntry cleanNow, ToolEntry leftover, ToolEntry restore, ToolEntry restoreData, MediaBorders borders)
        {
            var settings = Load();
            var groups = Find();
            var originals = borders.StoredOriginals(); // only deleted by hand, so never part of a clean-up
            var page = new StackPanel();

            var total = PageParts.Stat(Util.FormatSize(groups.Sum(g => g.Items.Sum(i => i.Size)) + originals.Size), "All Backups", null);
            var clear = PageParts.Stat("", "Can Be Cleared", Ui.Warn);
            var ran = settings.Confirmed ? Ui.Ago(AutoTasks.LastRan(AutoTasks.Expiry)) : "Not Yet";
            var stats = PageParts.Stats(total, clear, PageParts.Stat(AutoTasks.IsOn(AutoTasks.Expiry) ? ran : "Off", "Last Automatic Cleanup", null));
            Action count = () =>
            {
                var bytes = Bytes(Plan(settings, groups));
                ((TextBlock)clear.Children[0]).Text = bytes > 0 ? Util.FormatSize(bytes) : "0 MB";
            };

            var table = new StackPanel();
            table.Children.Add(stats);
            table.Children.Add(Row(null, Dlg.ColumnTitle("Kind"), Dlg.ColumnTitle("Items"), Dlg.ColumnTitle("     Size"), Dlg.ColumnTitle("    Oldest"), Dlg.ColumnTitle("Keep For")));
            Action<UIElement, string, string, int, long, string, UIElement> addRow = (tick, title, about, items, bytes, age, last) =>
            {
                var name = new StackPanel();
                name.Children.Add(Ui.Text(title));
                var help = Ui.Muted(about);
                help.MaxWidth = double.PositiveInfinity;
                name.Children.Add(help);
                table.Children.Add(new Border
                {
                    BorderBrush = Tk.TileBorderBrush,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(0, 7, 0, 7),
                    Child = Row(tick, name, Right(items.ToString("N0")), Right(items == 0 ? "-" : Util.FormatSize(bytes)), Right(age), last)
                });
            };
            foreach (var each in groups)
            {
                var group = each;
                var box = new CheckBox { IsChecked = Ticked(settings, group.Key) };
                box.Click += delegate
                {
                    settings.Ticked[group.Key] = box.IsChecked == true;
                    Save(settings);
                    count();
                };

                FrameworkElement keep;
                if (group.Temp)
                {
                    keep = Ui.Muted("Always Cleared");
                }
                else
                {
                    var combo = new ComboBox { Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
                    foreach (var choice in KeepNames)
                    {
                        combo.Items.Add(new ComboBoxItem { Content = choice });
                    }

                    combo.SelectedIndex = Math.Max(0, Array.IndexOf(KeepChoices, Keep(settings, group.Key)));
                    combo.SelectionChanged += delegate
                    {
                        settings.KeepDays[group.Key] = KeepChoices[Math.Max(0, combo.SelectedIndex)];
                        Save(settings);
                        count();
                    };
                    keep = combo;
                }

                var oldest = group.Items.Count == 0 ? "-" : (int)(DateTime.Now - group.Items.Min(i => i.Date)).TotalDays + " days";
                addRow(box, group.Name, group.Help, group.Items.Count, group.Items.Sum(i => i.Size), oldest, keep);
                if (group.Key == "pictures" && originals.Count > 0)
                {
                    var delete = new Button { Content = "Delete...", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
                    delete.Click += delegate { pick(new ToolEntry(cleanNow.Page, "Delete Originals", string.Empty, borders.DeleteOriginals)); };
                    addRow(null, "Originals From Before WebP", "Never cleared automatically. Restore them on the Images page.", originals.Count, originals.Size,
                        (int)(DateTime.Now - originals.Oldest).TotalDays + " days", delete);
                }
            }

            var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            var clean = Ui.Button("Clean Up Now", () => pick(cleanNow));
            clean.Tag = Look.Primary;
            buttons.Children.Add(clean);
            var open = Ui.Button("Open Folder", null);
            var menu = new ContextMenu();
            foreach (var each in groups.Where(g => g.Folder != null))
            {
                var group = each;
                var item = new MenuItem { Header = group.Name, IsEnabled = Directory.Exists(group.Folder) };
                item.Click += delegate
                {
                    try
                    {
                        System.Diagnostics.Process.Start("explorer.exe", "\"" + group.Folder.TrimEnd('\\') + "\"");
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Clean up: couldn't open a folder: " + ex.Message);
                    }
                };
                menu.Items.Add(item);
            }

            Look.Dress(menu);
            open.Click += delegate
            {
                menu.PlacementTarget = open;
                menu.IsOpen = true;
            };
            buttons.Children.Add(open);
            var note = Ui.Muted("Removes ticked items older than Keep For.");
            note.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(note, Dock.Right);
            buttons.Children.Add(note);
            table.Children.Add(buttons);
            count();

            page.Children.Add(PageParts.Card("Storage", "Copies the Toolkit keeps so changes can be undone.", table));

            var own = new StackPanel();
            own.Children.Add(PageParts.ToolLine("Restore Toolkit Data...", "Puts settings, lists and marks back from a daily backup. Undo: restore the copy made just before.", () => pick(restoreData)));
            page.Children.Add(PageParts.Card("Toolkit Data", "The Toolkit's own files. Pictures aren't in these backups.", own));

            var tools = new StackPanel();
            tools.Children.Add(PageParts.ToolLine("Clean Up Leftover Data...", "Removes folders no add-on uses. Undo: Restore, or the Recycle Bin.", () => pick(leftover)));
            tools.Children.Add(PageParts.ToolLine("Restore Extension Data...", "Puts folders back from a zip. Undo: clean them up again.", () => pick(restore)));
            page.Children.Add(PageParts.Card("Extension Data", "Data folders belonging to add-ons.", tools));

            Dlg.Dress(page);
            return PageParts.Scroll(page);
        }
    }
}
