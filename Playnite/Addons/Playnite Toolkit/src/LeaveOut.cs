using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Choosing which files of a portable app's download are left out at every update.</summary>
    internal partial class AppUpdates
    {
        /// <summary>
        /// The download's files with a tick for each one to leave out. Folders are one line; a search shows single files.
        /// Returns the new list (a folder ends with "\"), or null if cancelled.
        /// </summary>
        private List<string> ChooseLeftOut(Game game, PortableSetup setup, Dictionary<string, string> download, IEnumerable<string> now, string main)
        {
            var left = new HashSet<string>(now, StringComparer.OrdinalIgnoreCase);
            var rows = new StackPanel();
            var tally = Ui.Muted(string.Empty);
            tally.VerticalAlignment = VerticalAlignment.Center;
            Action count = () =>
            {
                var files = download.Keys.Count(k => PortableFiles.IsKept(left, k));
                tally.Text = files == 0 ? "Nothing left out" : files == 1 ? "1 file left out" : files.ToString("N0") + " files left out";
            };

            Action<string, string, string, bool, bool> add = (key, name, note, can, inFolder) =>
            {
                var line = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                var box = new CheckBox { IsChecked = inFolder || left.Contains(key), IsEnabled = can && !inFolder, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                box.Click += delegate
                {
                    if (box.IsChecked == true)
                    {
                        left.Add(key);
                    }
                    else
                    {
                        left.Remove(key);
                    }

                    count();
                };
                DockPanel.SetDock(box, Dock.Left);
                line.Children.Add(box);
                var size = Ui.Muted(Util.FormatSize(download.Where(d => key.EndsWith("\\", StringComparison.Ordinal) ? d.Key.StartsWith(key, StringComparison.OrdinalIgnoreCase) : d.Key == key).Sum(d => new FileInfo(d.Value).Length)));
                size.VerticalAlignment = VerticalAlignment.Center;
                size.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(size, Dock.Right);
                line.Children.Add(size);
                var words = new StackPanel();
                words.Children.Add(Dlg.OneLine(name));
                words.Children.Add(Dlg.OneLine(note, true));
                line.Children.Add(words);
                line.Opacity = can ? 1 : 0.55;
                rows.Children.Add(line);
            };
            Action<string> addFile = rel =>
            {
                var can = PortableFiles.CanLeaveOut(setup, rel, main);
                var folder = left.Any(l => l.EndsWith("\\", StringComparison.Ordinal) && rel.StartsWith(l, StringComparison.OrdinalIgnoreCase));
                add(rel, rel, !can ? (main == null ? "A program, always updated" : "The app itself, always updated") : folder && can ? "Its folder is left out"
                    : File.Exists(PortableFiles.Full(setup.Folder, rel)) ? "In your folder. Moves to the backup if left out" : "Not in your folder", can, folder && can);
            };

            var search = Dlg.Field(new TextBox());
            Action fill = () =>
            {
                rows.Children.Clear();
                var text = search.Text.Trim();
                if (text.Length > 0)
                {
                    var hits = download.Keys.Where(k => k.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
                    hits.Take(200).ToList().ForEach(addFile);
                    if (hits.Count == 0 || hits.Count > 200)
                    {
                        rows.Children.Add(Ui.Muted(hits.Count == 0 ? "No file has that in its name." : "and " + (hits.Count - 200).ToString("N0") + " more"));
                    }

                    return;
                }

                foreach (var group in download.Keys.GroupBy(TopFolder, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key.Length > 0 ? 1 : 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var files = group.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                    if (group.Key.Length == 0)
                    {
                        files.ForEach(addFile);
                        continue;
                    }

                    var can = files.All(f => PortableFiles.CanLeaveOut(setup, f, main));
                    add(group.Key + "\\", group.Key + "\\", (files.Count == 1 ? "A folder, 1 file" : "A whole folder, " + files.Count.ToString("N0") + " files") +
                        (can ? string.Empty : ". Holds the app itself; search for single files"), can, false);
                }
            };
            search.TextChanged += delegate { fill(); };
            fill();
            count();

            var body = new DockPanel();
            var top = Dlg.Hint(search, "Search files...");
            top.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(top, Dock.Top);
            body.Children.Add(top);
            body.Children.Add(Dlg.Tile(PageParts.Scroll(rows), new Thickness(14, 8, 14, 8)));
            var ok = new Button { Content = "Save", Tag = Look.Primary };
            var window = Dlg.Shell(api, "Leave Files Out: " + game.Name, "Ticked files are skipped at every update.", body, tally, new Button { Content = "Cancel", IsCancel = true }, ok);
            window.Width = 620;
            window.Height = Math.Min(640, SystemParameters.WorkArea.Height * 0.9);
            WindowSize.Keep(window, "leave-files-out");
            ok.Click += delegate { window.DialogResult = true; };
            return window.ShowDialog() == true ? left.ToList() : null;
        }
    }
}
