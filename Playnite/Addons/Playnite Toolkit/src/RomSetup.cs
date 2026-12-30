using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Set Up Emulated Games: after Playnite scanned a system's folder on the NAS, points the new entries at the local folder
    /// and remembers which NAS folder it belongs to, so they are not installed until the user wants them. No game files are touched here.
    /// </summary>
    internal partial class AppUpdates
    {
        /// <summary>One row of Set Up Emulated Games.</summary>
        public class RomLine : INotifyPropertyChanged
        {
            public Guid Id;
            public string Nas;
            public string Local;
            public int State; // index in RomFilters
            public string Name { get; set; }
            public string FileText { get; set; }
            public string FileTip { get; set; }
            public string SizeText { get; set; }
            public string StatusText { get; set; }
            public string StatusTip { get; set; }
            public Brush StatusBrush { get; set; }
            public bool CanTick { get; set; }
            public Action Changed;
            private bool ticked;

            public event PropertyChangedEventHandler PropertyChanged;

            public bool IsTicked
            {
                get { return ticked; }
                set
                {
                    if (ticked == value)
                    {
                        return;
                    }

                    ticked = value;
                    var handler = PropertyChanged;
                    if (handler != null)
                    {
                        handler(this, new PropertyChangedEventArgs("IsTicked"));
                    }

                    if (Changed != null)
                    {
                        Changed();
                    }
                }
            }
        }

        private const int RomNew = 1, RomInstalled = 2, RomNotInstalled = 3, RomDouble = 4, RomLater = 5;
        private static readonly string[] RomFilters = { "All", "New", "Installed", "Not Installed", "Already Added", "Can't Set Up" };

        private const string RomRowXaml =
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<Grid Height='30'>" +
            "<Grid.ColumnDefinitions><ColumnDefinition Width='34'/><ColumnDefinition Width='*'/><ColumnDefinition Width='*'/><ColumnDefinition Width='90'/><ColumnDefinition Width='150'/></Grid.ColumnDefinitions>" +
            "<CheckBox Grid.Column='0' IsChecked='{Binding IsTicked, Mode=TwoWay}' IsEnabled='{Binding CanTick}' VerticalAlignment='Center' Margin='10,0,0,0' Background='@CONTROL@' BorderBrush='@MUTED@'/>" +
            "<TextBlock Grid.Column='1' Text='{Binding Name}' ToolTip='{Binding Name}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='{DynamicResource TextBrush}'/>" +
            "<TextBlock Grid.Column='2' Text='{Binding FileText}' ToolTip='{Binding FileTip}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='@MUTED@'/>" +
            "<TextBlock Grid.Column='3' Text='{Binding SizeText}' VerticalAlignment='Center' Margin='8,0' Foreground='{DynamicResource TextBrush}'/>" +
            "<TextBlock Grid.Column='4' Text='{Binding StatusText}' ToolTip='{Binding StatusTip}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='{Binding StatusBrush}'/>" +
            "</Grid></DataTemplate>";

        /// <summary>A first guess for the local folder: the one used before, else where games of this system already are, else beside the last system's.</summary>
        private string GuessLocal(string nas)
        {
            var known = LoadRomFolders();
            var same = known.FirstOrDefault(f => RomFiles.Same(f.Nas, nas));
            if (same != null)
            {
                return same.Local;
            }

            var system = Path.GetFileName(RomFiles.Trimmed(nas));
            foreach (var game in api.Database.Games.Where(HasRom))
            {
                var folder = ExpandFor(game, game.InstallDirectory);
                if (!string.IsNullOrEmpty(folder) && !RomFiles.Same(folder, nas) && !RomFiles.Under(nas, folder)
                    && string.Equals(RomFiles.Trimmed(folder).Split('\\').Last(), system, StringComparison.OrdinalIgnoreCase))
                {
                    return RomFiles.Trimmed(folder);
                }
            }

            var parent = known.Count == 0 ? null : Path.GetDirectoryName(RomFiles.Trimmed(known[0].Local));
            return parent == null || string.IsNullOrEmpty(system) ? null : Path.Combine(parent, system);
        }

        /// <summary>The entries of one system: what is new, set up, there twice or not possible yet.</summary>
        private List<RomLine> RomLines(string nas, string local, Dictionary<string, long> sizes)
        {
            var good = new SolidColorBrush(Ui.Good);
            var info = new SolidColorBrush(Ui.Info);
            var warn = new SolidColorBrush(Ui.Warn);
            var lines = new List<RomLine>();
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // files on the NAS an entry already stands for
            var fresh = new List<RomLine>();
            foreach (var game in api.Database.Games.Where(HasRom).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                try
                {
                    var place = PlaceOf(game);
                    var rom = place != null ? place.Local : ExpandFor(game, game.Roms[0].Path);
                    if (string.IsNullOrEmpty(rom) || !Path.IsPathRooted(rom))
                    {
                        continue;
                    }

                    var onNas = place == null && RomFiles.Under(nas, rom);
                    if (!onNas && !RomFiles.Under(local, rom) && !(place != null && RomFiles.Under(nas, place.Nas)))
                    {
                        continue;
                    }

                    var line = new RomLine
                    {
                        Id = game.Id,
                        Name = game.Name,
                        FileText = Path.GetFileName(rom),
                        Nas = place != null ? place.Nas : onNas ? rom : RomFiles.Mirror(local, nas, rom),
                        Local = onNas ? RomFiles.Mirror(nas, local, rom) : rom
                    };
                    line.FileTip = "NAS: " + line.Nas + "\nThis PC: " + line.Local;
                    long size;
                    var there = sizes.TryGetValue(line.Nas, out size);
                    line.SizeText = there ? SizeLabel(size) : "\u2014";
                    if (place != null)
                    {
                        line.State = game.IsInstalled ? RomInstalled : RomNotInstalled;
                        line.StatusBrush = game.IsInstalled ? (Brush)good : Tk.MutedBrush;
                        line.StatusTip = !there ? "Its file isn't on the NAS." : game.IsInstalled ? "Already set up." : "Already set up. Install it from Playnite whenever you like.";
                        taken.Add(line.Nas);
                    }
                    else if (game.Roms.Count > 1 || !RomFiles.IsSingle(rom))
                    {
                        line.State = RomLater;
                        line.StatusText = "Several Files";
                        line.StatusTip = "Only games that are a single file can be set up for now.";
                        line.StatusBrush = Tk.MutedBrush;
                    }
                    else if (!there)
                    {
                        line.State = RomLater;
                        line.StatusText = "Not on the NAS";
                        line.StatusTip = "There is no " + line.Nas;
                        line.StatusBrush = warn;
                    }
                    else
                    {
                        line.State = RomNew;
                        line.StatusBrush = info;
                        line.StatusTip = onNas ? null : "Its file is on this PC. Setting it up adds where it is on the NAS.";
                        line.CanTick = true;
                        fresh.Add(line);
                    }

                    lines.Add(line);
                }
                catch (Exception ex)
                {
                    Util.Log("Set Up Emulated Games: skipped " + game.Name + ": " + ex.Message);
                }
            }

            // entries with the file on this PC count before ones that a new scan of the NAS added
            foreach (var line in fresh.OrderBy(l => RomFiles.Under(nas, ExpandFor(api.Database.Games.Get(l.Id), api.Database.Games.Get(l.Id).Roms[0].Path)) ? 1 : 0))
            {
                if (!taken.Add(line.Nas))
                {
                    line.State = RomDouble;
                    line.CanTick = false;
                    line.StatusBrush = warn;
                    line.StatusTip = "Another entry already stands for this file.";
                }
            }

            foreach (var line in lines)
            {
                line.StatusText = line.StatusText ?? RomFilters[line.State];
                line.IsTicked = line.State == RomNew;
            }

            return lines;
        }

        /// <summary>Points the entries at the local folder. Returns how many were changed.</summary>
        private int SetUpRoms(List<RomLine> lines)
        {
            var changed = new List<Game>();
            foreach (var line in lines)
            {
                var game = api.Database.Games.Get(line.Id);
                if (game == null)
                {
                    continue;
                }

                var file = Path.GetFileName(line.Local);
                game.InstallDirectory = Path.GetDirectoryName(line.Local);
                game.Roms = new ObservableCollection<GameRom> { new GameRom(game.Roms[0].Name, "{InstallDir}\\" + file) };
                DropRomAction(game, line.Nas);
                game.IsInstalled = File.Exists(line.Local);
                changed.Add(game);
                Util.Log("Set Up Emulated Games: " + game.Name + ": " + line.Nas + " -> " + line.Local);
            }

            if (changed.Count > 0)
            {
                api.Database.Games.Update(changed);
                using (ActivityLog.Group())
                {
                    changed.ForEach(g => ActivityLog.Add(ActivityLog.Games, "rom-setup", g.Id, g.Name, "Set up to install from the NAS"));
                }
            }

            return changed.Count;
        }

        public void ShowRomSetup()
        {
            var last = LoadRomFolders().FirstOrDefault();
            var nas = last == null ? null : last.Nas;
            var local = last == null ? null : last.Local;
            var lines = new List<RomLine>();
            var filter = 0;
            var bulk = false;
            var unknown = 0; // games on the NAS that Playnite doesn't have
            var onNas = 0;
            string checkedAt = null; // after Check Again, so it shows that it did something
            const string plainNote = "New games become Not Installed. No files are copied or deleted here.";
            var note = Ui.Muted(plainNote);

            var nasText = Dlg.OneLine(string.Empty);
            var localText = Dlg.OneLine(string.Empty);
            Func<string, TextBlock, Action, UIElement> folderRow = (label, text, change) =>
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var name = Ui.Muted(label);
                name.Width = 90;
                name.VerticalAlignment = VerticalAlignment.Center;
                var button = Ui.Button("Change...", change);
                button.Margin = new Thickness(10, 0, 0, 0);
                text.VerticalAlignment = VerticalAlignment.Center;
                var frame = GameTile(text, new Thickness(11, 6, 11, 6));
                DockPanel.SetDock(name, Dock.Left);
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(name);
                row.Children.Add(button);
                row.Children.Add(frame);
                return row;
            };

            var list = new ListBox
            {
                ItemTemplate = (DataTemplate)XamlReader.Parse(Tk.Fill(RomRowXaml)),
                ItemContainerStyle = (Style)XamlReader.Parse(Tk.Fill(ItemStyleXaml)),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)))
            };
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Visible);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(list, true);
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            var empty = Ui.Muted(string.Empty);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.TextAlignment = TextAlignment.Center;

            var set = new Button { Content = "Set Up", Tag = Look.Primary };
            var twice = new Button { Content = "Remove Duplicates..." };
            var close = new Button { Content = "Close", IsCancel = true };
            var chips = new List<Button>();
            var chipRow = new WrapPanel();

            Action ticks = () =>
            {
                var count = lines.Count(l => l.IsTicked);
                set.Content = count == 0 ? "Set Up" : "Set Up " + count + (count == 1 ? " Game" : " Games");
                set.IsEnabled = count > 0;
            };
            Func<RomLine, bool> shown = l => filter == 0 || l.State == filter;
            Action show = () =>
            {
                nasText.Text = nas ?? "Choose the system's folder on your NAS";
                nasText.ToolTip = nas;
                localText.Text = local ?? "Choose where this system's games go on this PC";
                localText.ToolTip = local;
                var view = lines.Where(shown).ToList();
                list.ItemsSource = view;
                for (var i = 0; i < chips.Count; i++)
                {
                    var count = i == 0 ? lines.Count : lines.Count(l => l.State == i);
                    chips[i].Content = RomFilters[i] + "  " + count.ToString("N0");
                    chips[i].Tag = i == filter ? Look.Selected : null;
                    chips[i].Visibility = i < RomDouble || count > 0 || i == filter ? Visibility.Visible : Visibility.Collapsed;
                }

                var doubles = lines.Count(l => l.State == RomDouble);
                twice.Content = "Remove Duplicates (" + doubles + ")...";
                twice.Visibility = doubles > 0 ? Visibility.Visible : Visibility.Collapsed;
                empty.Text = nas == null || local == null ? "Choose both folders first." : lines.Count > 0 ? "Nothing here."
                    : "Playnite has no games from this folder yet.\nScan it first: Playnite's menu, Add Game, Emulated Game.";
                empty.Visibility = view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                note.Text = (checkedAt == null ? string.Empty : "Checked at " + checkedAt + ". ") + (unknown == 0
                    ? onNas == 0 || lines.Any(l => l.State == RomNew) ? plainNote : onNas == 1 ? "The one game file on the NAS is in Playnite." : "All " + onNas.ToString("N0") + " game files on the NAS are in Playnite."
                    : unknown.ToString("N0") + (unknown == 1 ? " file on the NAS isn't" : " files on the NAS aren't")
                    + " in Playnite yet. To add more: Playnite's menu, Add Game, Emulated Game.");
                ticks();
            };
            Action read = () =>
            {
                lines = new List<RomLine>();
                unknown = 0;
                onNas = 0;
                if (nas != null && local != null)
                {
                    var sizes = new Dictionary<string, long>();
                    var there = false;
                    var stopped = false;
                    api.Dialogs.ActivateGlobalProgress(progress =>
                    {
                        there = Directory.Exists(nas);
                        sizes = there ? RomFiles.Sizes(nas, progress.CancelToken) : sizes;
                        stopped = progress.CancelToken.IsCancellationRequested;
                    }, new GlobalProgressOptions("Reading the NAS folder...", true) { IsIndeterminate = true });
                    if (!there || stopped)
                    {
                        if (!stopped)
                        {
                            Dlg.Say(api, "The NAS Folder Can't Be Reached", nas);
                        }
                    }
                    else
                    {
                        lines = RomLines(nas, local, sizes);
                        var kinds = new HashSet<string>(lines.Where(l => RomFiles.IsSingle(l.Nas)).Select(l => Path.GetExtension(l.Nas)), StringComparer.OrdinalIgnoreCase);
                        var has = new HashSet<string>(lines.Select(l => l.Nas), StringComparer.OrdinalIgnoreCase);
                        onNas = sizes.Keys.Count(f => kinds.Contains(Path.GetExtension(f)));
                        unknown = sizes.Keys.Count(f => kinds.Contains(Path.GetExtension(f)) && !has.Contains(f));
                        lines.ForEach(l => l.Changed = () =>
                        {
                            if (!bulk)
                            {
                                ticks();
                            }
                        });
                    }
                }

                show();
            };

            for (var i = 0; i < RomFilters.Length; i++)
            {
                var index = i;
                var chip = new Button { Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 8) };
                chip.Click += delegate
                {
                    filter = index;
                    show();
                };
                chips.Add(chip);
                chipRow.Children.Add(chip);
            }

            Action<bool> tickShown = on =>
            {
                bulk = true;
                foreach (var line in lines.Where(shown).Where(l => l.CanTick))
                {
                    line.IsTicked = on;
                }

                bulk = false;
                ticks();
            };
            var all = Ui.Button("Select All", () => tickShown(true));
            var none = Ui.Button("Deselect All", () => tickShown(false));
            var again = Ui.Button("Check Again", () =>
            {
                checkedAt = DateTime.Now.ToString("t");
                read();
                Util.Log("Set Up Emulated Games: checked again, " + onNas + " game files on the NAS, " + unknown + " not in Playnite");
            });
            again.ToolTip = "Reads the NAS folder and Playnite's games again";
            again.Margin = new Thickness(0);
            var picks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            picks.Children.Add(all);
            picks.Children.Add(none);
            picks.Children.Add(again);
            var chipLine = new DockPanel { Margin = new Thickness(14, 12, 14, 0) };
            DockPanel.SetDock(picks, Dock.Right);
            chipLine.Children.Add(picks);
            chipLine.Children.Add(chipRow);

            var head = new Grid { Height = 30, Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0) };
            var widths = new[] { new GridLength(34), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(90), new GridLength(150) };
            var titles = new[] { null, "Game", "File", "Size", "Status" };
            for (var i = 0; i < widths.Length; i++)
            {
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[i] });
                if (titles[i] != null)
                {
                    var title = Dlg.ColumnTitle(titles[i]);
                    title.Margin = new Thickness(8, 0, 8, 0);
                    title.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(title, i);
                    head.Children.Add(title);
                }
            }

            var top = new StackPanel();
            top.Children.Add(folderRow("NAS Folder", nasText, () =>
            {
                var picked = api.Dialogs.SelectFolder();
                if (!string.IsNullOrEmpty(picked))
                {
                    nas = RomFiles.Trimmed(picked);
                    local = GuessLocal(nas);
                    filter = 0;
                    read();
                }
            }));
            top.Children.Add(folderRow("Installs To", localText, () =>
            {
                var picked = api.Dialogs.SelectFolder();
                if (string.IsNullOrEmpty(picked))
                {
                    return;
                }

                picked = RomFiles.Trimmed(picked);
                if (nas != null && (RomFiles.Same(picked, nas) || RomFiles.Under(nas, picked) || RomFiles.Under(picked, nas)))
                {
                    Dlg.Say(api, "Choose Another Folder", "Games can't be installed into the NAS folder itself.");
                    return;
                }

                local = picked;
                read();
            }));
            var folders = Dlg.Tile(top, new Thickness(14, 8, 14, 8));
            folders.Margin = new Thickness(0, 0, 0, 14);

            var table = new DockPanel();
            var headLine = new Border { BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = head };
            DockPanel.SetDock(chipLine, Dock.Top);
            DockPanel.SetDock(headLine, Dock.Top);
            table.Children.Add(chipLine);
            table.Children.Add(headLine);
            var area = new Grid();
            area.Children.Add(list);
            area.Children.Add(empty);
            table.Children.Add(area);
            var body = new DockPanel();
            DockPanel.SetDock(folders, Dock.Top);
            body.Children.Add(folders);
            body.Children.Add(Dlg.Tile(table, new Thickness(0, 0, 0, 4)));

            note.VerticalAlignment = VerticalAlignment.Center;
            var window = Dlg.Shell(api, "Set Up Emulated Games", null, body, note, twice, close, set);
            window.Width = 1040;
            window.Height = Math.Min(720, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "rom-setup");

            set.Click += delegate
            {
                var ticked = lines.Where(l => l.IsTicked).ToList();
                KeepRomFolders(nas, local);
                var count = SetUpRoms(ticked);
                Toast.Show(api, "Set up " + count + (count == 1 ? " game." : " games."));
                read();
            };
            twice.Click += delegate
            {
                var doubles = lines.Where(l => l.State == RomDouble).ToList();
                if (Dlg.Ask(api, doubles.Count == 1 ? "Remove This Duplicate?" : "Remove " + doubles.Count + " Duplicates?",
                    "Only the extra entries leave Playnite. No game files are deleted, and the entries you already had stay.\n\n - "
                    + string.Join("\n - ", doubles.Select(l => l.Name).ToArray()), "Cancel", "Remove") != 1)
                {
                    return;
                }

                foreach (var line in doubles)
                {
                    api.Database.Games.Remove(line.Id);
                    Util.Log("Set Up Emulated Games: removed the duplicate entry " + line.Name + " (" + line.Nas + ")");
                }

                read();
            };
            show();
            window.ContentRendered += delegate
            {
                if (nas != null && lines.Count == 0)
                {
                    read();
                }
            };
            window.ShowDialog();
        }
    }
}
