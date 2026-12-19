using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualBasic.FileIO;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>Clears out old backups the Toolkit has made: replaced pictures, Claude edit backups, pack backups and leftover downloads.</summary>
    internal class ToolkitCleanup
    {
        private const string Title = "Playnite Toolkit - Clean Up Toolkit Backups";
        private readonly IPlayniteAPI api;
        private readonly string dataPath;

        /// <summary>One kind of backup: what it is and each file or folder in it, with its date and size.</summary>
        private class Group
        {
            public string Name;
            public string Help;
            public bool Permanent; // deleted for good rather than sent to the Recycle Bin
            public bool OnByDefault;
            public List<Tuple<string, DateTime, long, bool>> Items = new List<Tuple<string, DateTime, long, bool>>(); // path, date, bytes, is a folder
            public CheckBox Box;
            public TextBlock Note;
        }

        public ToolkitCleanup(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
            this.dataPath = dataPath;
        }

        private const string Xaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""20"" Width=""560"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" TextWrapping=""Wrap""
               Text=""The Toolkit keeps a copy of what it replaces, so changes can be undone. These copies build up over time. Tick what to clear out.""/>
    <DockPanel Margin=""0,12,0,8"" LastChildFill=""False"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Remove backups"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
        <ComboBox x:Name=""cmbAge"" Width=""200"" SelectedIndex=""1"">
            <ComboBoxItem Content=""Older Than 1 Month""/>
            <ComboBoxItem Content=""Older Than 3 Months""/>
            <ComboBoxItem Content=""Older Than 6 Months""/>
            <ComboBoxItem Content=""Older Than 1 Year""/>
            <ComboBoxItem Content=""All of Them""/>
        </ComboBox>
    </DockPanel>
    <StackPanel x:Name=""pnlGroups""/>
    <TextBlock x:Name=""txtTotal"" Foreground=""{DynamicResource TextBrush}"" FontWeight=""Bold"" Margin=""0,10,0,0""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Opacity=""0.7"" TextWrapping=""Wrap"" Margin=""0,6,0,0""
               Text=""Backups go to the Recycle Bin (empty it to free the space). Leftover downloads are deleted for good. The newest Claude edit backup is always kept, so Undo still works.""/>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,14,0,0"">
        <Button x:Name=""btnOk"" Content=""Clean Up"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
</StackPanel>";

        private static long cachedBytes = -1;
        private static DateTime cachedAt;

        /// <summary>The size of everything the cleanup would list (checked at most every ten minutes).</summary>
        public long TotalBytes()
        {
            if (cachedBytes >= 0 && (DateTime.Now - cachedAt).TotalMinutes < 10)
            {
                return cachedBytes;
            }

            long total = 0;
            try
            {
                foreach (var group in Find())
                {
                    foreach (var item in group.Items)
                    {
                        total += item.Item3;
                    }
                }
            }
            catch (Exception)
            {
            }

            cachedBytes = total;
            cachedAt = DateTime.Now;
            return total;
        }

        private List<Group> Find()
        {
            var groups = new List<Group>();

            var pictures = new Group { Name = "Replaced Pictures", Help = "image-backups, from Set Image, Get Images, borders and copying", OnByDefault = true };
            AddFolders(pictures, Path.Combine(dataPath, "image-backups"));
            groups.Add(pictures);

            var claude = new Group { Name = "Claude Edit Backups", Help = "claude-edits\\Backups, the values from before each Apply" };
            var keep = Path.Combine(dataPath, "claude-edits", "last-backup.txt");
            var newest = File.Exists(keep) ? Util.ReadText(keep).Trim() : null;
            AddFiles(claude, Path.Combine(dataPath, "claude-edits", "Backups"), newest);
            groups.Add(claude);

            var pack = new Group { Name = "Pack and Clean Up Backups", Help = "ToolkitBackups in the Playnite folder, zips made before unpacking or cleaning up" };
            var toolkitBackups = Path.Combine(api.Paths.ConfigurationPath, "ToolkitBackups");
            AddFiles(pack, toolkitBackups, null);
            AddFolders(pack, toolkitBackups);
            groups.Add(pack);

            var temp = new Group { Name = "Leftover Downloads", Help = "in Windows' temp folder, left when Playnite closed while a picture window was open", Permanent = true, OnByDefault = true };
            try
            {
                foreach (var dir in Directory.GetDirectories(Path.GetTempPath(), "PlayniteGameTransfer_*"))
                {
                    var date = Directory.GetLastWriteTime(dir);
                    if (date < DateTime.Now.AddHours(-1))
                    {
                        temp.Items.Add(Tuple.Create(dir, date, Util.FolderSize(dir), true));
                    }
                }
            }
            catch (Exception)
            {
            }

            groups.Add(temp);
            return groups;
        }

        private static void AddFolders(Group group, string folder)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (var dir in Directory.GetDirectories(folder))
            {
                group.Items.Add(Tuple.Create(dir, Directory.GetLastWriteTime(dir), Util.FolderSize(dir), true));
            }
        }

        private static void AddFiles(Group group, string folder, string except)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(folder))
            {
                if (except != null && string.Equals(Path.GetFullPath(file), Path.GetFullPath(except), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var info = new FileInfo(file);
                group.Items.Add(Tuple.Create(file, info.LastWriteTime, info.Length, false));
            }
        }

        public void Run()
        {
            var groups = Find();
            Func<int, DateTime> cutoff = index =>
            {
                switch (index)
                {
                    case 0: return DateTime.Now.AddMonths(-1);
                    case 1: return DateTime.Now.AddMonths(-3);
                    case 2: return DateTime.Now.AddMonths(-6);
                    case 3: return DateTime.Now.AddYears(-1);
                    default: return DateTime.MaxValue;
                }
            };
            var age = 1;

            var content = Util.ShowXamlDialog(api, Title, Xaml, root =>
            {
                var list = (StackPanel)root.FindName("pnlGroups");
                var total = (TextBlock)root.FindName("txtTotal");
                var combo = (ComboBox)root.FindName("cmbAge");
                var ok = (Button)root.FindName("btnOk");
                Action refresh = () =>
                {
                    age = combo.SelectedIndex;
                    var before = cutoff(age);
                    long sum = 0;
                    var count = 0;
                    foreach (var group in groups)
                    {
                        var all = group.Items.Sum(i => i.Item3);
                        var old = group.Items.Where(i => group.Permanent || i.Item2 < before).ToList();
                        var oldSize = old.Sum(i => i.Item3);
                        group.Note.Text = group.Items.Count == 0
                            ? "Nothing here."
                            : group.Items.Count + " item(s), " + Util.FormatSize(all) + " in all; " + old.Count + " to remove (" + Util.FormatSize(oldSize) + ")";
                        group.Box.IsEnabled = group.Items.Count > 0;
                        if (group.Box.IsChecked == true)
                        {
                            sum += oldSize;
                            count += old.Count;
                        }
                    }

                    total.Text = count == 0 ? "Nothing ticked to remove." : "Will remove " + count + " item(s), " + Util.FormatSize(sum) + ".";
                    ok.IsEnabled = count > 0;
                };

                foreach (var group in groups)
                {
                    var box = new CheckBox { Content = group.Name, FontWeight = FontWeights.Bold, IsChecked = group.OnByDefault && group.Items.Count > 0, Margin = new Thickness(0, 8, 0, 0) };
                    var help = new TextBlock { Text = group.Help, Opacity = 0.7, FontSize = 12, Margin = new Thickness(22, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
                    var note = new TextBlock { FontSize = 12, Margin = new Thickness(22, 0, 0, 0) };
                    help.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    note.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    group.Box = box;
                    group.Note = note;
                    box.Click += delegate { refresh(); };
                    list.Children.Add(box);
                    list.Children.Add(help);
                    list.Children.Add(note);
                }

                combo.SelectionChanged += delegate { refresh(); };
                refresh();
            });

            if (content == null)
            {
                return;
            }

            var limit = cutoff(age);
            var removed = 0;
            long freed = 0;
            var failed = 0;
            foreach (var group in groups.Where(g => g.Box.IsChecked == true))
            {
                foreach (var item in group.Items.Where(i => group.Permanent || i.Item2 < limit))
                {
                    try
                    {
                        if (group.Permanent)
                        {
                            Util.DeleteDir(item.Item1);
                        }
                        else if (item.Item4)
                        {
                            FileSystem.DeleteDirectory(item.Item1, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                        }
                        else
                        {
                            FileSystem.DeleteFile(item.Item1, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                        }

                        removed++;
                        freed += item.Item3;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        Util.Log("Clean up: couldn't remove " + item.Item1 + ": " + ex.Message);
                    }
                }
            }

            Util.Log("Clean up: removed " + removed + " item(s), " + Util.FormatSize(freed));
            if (failed > 0)
            {
                api.Dialogs.ShowMessage(removed + " item(s) removed (" + Util.FormatSize(freed) + "). " + failed + " couldn't be removed; they may be in use.", Title);
            }
            else
            {
                Toast.Show(api, removed + " backup item(s) removed (" + Util.FormatSize(freed) + ").");
            }
        }
    }
}
