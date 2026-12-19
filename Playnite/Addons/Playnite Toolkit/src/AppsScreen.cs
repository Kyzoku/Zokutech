using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>One screen for every app: a list with search and filters, and actions on the ticked apps.</summary>
    internal partial class AppUpdates
    {
        private class AppLine
        {
            public Guid Id;
            public string Name;
            public string Age;
            public string Version;
            public string Source;
            public string Status;
            public bool NoArt;
            public bool NotInstalled;
            public bool NoFile;
            public CheckBox Tick;
            public FrameworkElement Row;
        }

        private static readonly string[] Filters = { "All", "Update Found", "Check Due", "No Images", "No Source", "Not Installed", "No Installed File" };

        public UIElement AppsView(Action<ToolEntry> pick)
        {
            var state = Load();
            var art = LoadArt();
            var due = new HashSet<Guid>(Due(state).Select(a => a.Id));
            var pending = new HashSet<Guid>(state.Pending.Select(p => p.Id));
            var withFile = new HashSet<Guid>(LoadInstalled().Files.Keys);
            var lines = new List<AppLine>();
            foreach (var app in Apps(state).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            {
                var game = api.Database.Games.Get(app.Id);
                if (game == null)
                {
                    continue;
                }

                var age = string.Join(" ", ArtPainter.Labels[StatusOf(game)].Split(' ')
                    .Select(w => w.Substring(0, 1) + w.Substring(1).ToLowerInvariant()).ToArray());
                lines.Add(new AppLine
                {
                    Id = app.Id,
                    Name = app.Name,
                    Age = age,
                    Version = app.Version ?? string.Empty,
                    Source = app.Source ?? "none",
                    Status = pending.Contains(app.Id) ? "Update Found"
                        : app.Source == null ? "No Source"
                        : due.Contains(app.Id) ? "Check Due"
                        : Checkable(app) ? "Up to Date" : "Manual",
                    NoArt = !art.Games.ContainsKey(app.Id),
                    NotInstalled = !game.IsInstalled,
                    NoFile = !withFile.Contains(app.Id)
                });
            }

            var filter = StartFilter;
            StartFilter = 0;
            var search = new TextBox { Width = 260, Padding = new Thickness(6, 4, 6, 4), FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
            var hint = new TextBlock { Text = "Search Apps...", IsHitTestVisible = false, Opacity = 0.5, FontSize = 12, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var searchBox = new Grid { Margin = new Thickness(0, 0, 6, 0) };
            searchBox.Children.Add(search);
            searchBox.Children.Add(hint);
            var clearButton = new Button { Content = "Clear", Padding = new Thickness(12, 4, 12, 4) };
            var count = Note(string.Empty);
            count.VerticalAlignment = VerticalAlignment.Center;
            var message = Note(string.Empty);
            message.Foreground = Brushes.OrangeRed;
            var filterButtons = new List<Button>();

            Action apply = () =>
            {
                var text = search.Text.Trim();
                var shown = 0;
                foreach (var line in lines)
                {
                    var ok = (text.Length == 0 || line.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                        && (filter == 0
                            || (filter == 1 && line.Status == "Update Found")
                            || (filter == 2 && line.Status == "Check Due")
                            || (filter == 3 && line.NoArt)
                            || (filter == 4 && line.Status == "No Source")
                            || (filter == 5 && line.NotInstalled)
                            || (filter == 6 && line.NoFile));
                    line.Row.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
                    if (ok)
                    {
                        shown++;
                    }
                }

                for (var i = 0; i < filterButtons.Count; i++)
                {
                    filterButtons[i].Tag = i == filter ? Look.Selected : null;
                }

                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                count.Text = "   " + shown + " of " + lines.Count + " shown, " + lines.Count(l => l.Tick.IsChecked == true) + " ticked";
            };

            var searchRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            searchRow.Children.Add(searchBox);
            searchRow.Children.Add(clearButton);
            searchRow.Children.Add(count);
            search.TextChanged += delegate { apply(); };
            clearButton.Click += delegate
            {
                search.Text = string.Empty;
                apply();
            };

            var filterRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            for (var i = 0; i < Filters.Length; i++)
            {
                var index = i;
                var button = new Button { Content = Filters[i], Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
                button.Click += delegate
                {
                    filter = index;
                    apply();
                };
                filterButtons.Add(button);
                filterRow.Children.Add(button);
            }

            // tools that work on the whole library, so they need no ticks
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            Action<string, Action> tool = (text, run) =>
            {
                var button = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
                button.Click += delegate { pick(new ToolEntry("Apps", text, string.Empty, run)); };
                tools.Children.Add(button);
            };
            tool("Check All for Updates", CheckNow);
            tool("Review Found Updates", ReviewPending);
            tool("Manual Checks Due", ShowManual);
            tool("Download Waiting Installers", DownloadQueued);
            tool("All Update Sources", EditSources);
            tool("Update App Ages", ages.UpdateNow);
            tool("Check Installed", CheckInstalledNow);
            tool("Open Logos Folder", OpenLogos);

            var top = new StackPanel();
            top.Children.Add(tools);
            top.Children.Add(searchRow);
            top.Children.Add(filterRow);

            // widths of the tick, App, Age, Version and Source columns; Status takes what is left. Dragging a title edge changes them.
            var widths = new[] { 30.0, 300, 170, 110, 150 };
            var widthFile = ToolkitWindow.SizeFile == null ? null
                : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(ToolkitWindow.SizeFile), "apps-columns.txt");
            try
            {
                if (widthFile != null && System.IO.File.Exists(widthFile))
                {
                    var saved = System.IO.File.ReadAllText(widthFile).Split(',');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var parsed = new double[widths.Length];
                    var good = saved.Length == widths.Length;
                    for (var i = 0; good && i < widths.Length; i++)
                    {
                        good = double.TryParse(saved[i], System.Globalization.NumberStyles.Float, inv, out parsed[i]) && parsed[i] >= 30;
                    }

                    if (good)
                    {
                        widths = parsed;
                    }
                }
            }
            catch (Exception)
            {
            }
            var grids = new List<Grid>();
            Action sizeColumns = () =>
            {
                foreach (var g in grids)
                {
                    for (var i = 0; i < widths.Length; i++)
                    {
                        g.ColumnDefinitions[i].Width = new GridLength(widths[i]);
                    }
                }
            };
            Func<Grid> grid = () =>
            {
                var g = new Grid { Margin = new Thickness(4, 3, 4, 3) };
                foreach (var width in widths)
                {
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
                }

                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grids.Add(g);
                return g;
            };
            Action<Grid, int, UIElement> put = (g, column, element) =>
            {
                Grid.SetColumn(element, column);
                g.Children.Add(element);
            };

            var head = grid();
            var all = new CheckBox { VerticalAlignment = VerticalAlignment.Center, ToolTip = "Tick or untick every app shown" };
            all.Click += delegate
            {
                foreach (var line in lines.Where(l => l.Row.Visibility == Visibility.Visible))
                {
                    line.Tick.IsChecked = all.IsChecked == true;
                }

                apply();
            };
            LightBox(all, search);
            put(head, 0, all);
            var titles = new[] { null, "App", "Age", "Version", "Source", "Status" };
            for (var c = 1; c < titles.Length; c++)
            {
                var title = Note(titles[c]);
                title.FontWeight = FontWeights.Bold;
                title.Opacity = 0.7;
                title.Margin = new Thickness(8, 0, 8, 0);
                put(head, c, title);
                if (c < widths.Length)
                {
                    // a thin marker at the column's right edge, with a wider invisible handle to grab
                    var marker = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 3, 0) };
                    LineColor(marker, Border.BackgroundProperty, search);
                    put(head, c, marker);
                    var handle = new Thumb { Width = 8, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, Cursor = System.Windows.Input.Cursors.SizeWE, Opacity = 0 };
                    var column = c;
                    handle.DragDelta += (s, e) =>
                    {
                        widths[column] = Math.Max(50, widths[column] + e.HorizontalChange);
                        sizeColumns();
                    };
                    handle.DragCompleted += delegate
                    {
                        try
                        {
                            if (widthFile != null)
                            {
                                var inv = System.Globalization.CultureInfo.InvariantCulture;
                                System.IO.File.WriteAllText(widthFile, string.Join(",", widths.Select(w => Math.Round(w).ToString(inv)).ToArray()));
                            }
                        }
                        catch (Exception)
                        {
                        }
                    };
                    put(head, c, handle);
                }
            }

            var header = new StackPanel();
            header.Children.Add(head);
            var underline = new Border { Height = 1, Margin = new Thickness(0, 2, 0, 4) };
            LineColor(underline, Border.BackgroundProperty, search);
            header.Children.Add(underline);

            var rows = new StackPanel();
            foreach (var line in lines)
            {
                var g = grid();
                line.Tick = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
                LightBox(line.Tick, search);
                line.Tick.Click += delegate { apply(); };
                put(g, 0, line.Tick);
                var cells = new[] { line.Name, line.Age, line.Version, line.Source, line.NotInstalled ? "Not Installed" : line.Status };
                for (var c = 0; c < cells.Length; c++)
                {
                    var cell = Note(cells[c]);
                    cell.TextTrimming = TextTrimming.CharacterEllipsis;
                    cell.TextWrapping = TextWrapping.NoWrap;
                    cell.Margin = new Thickness(8, 0, 8, 0);
                    cell.ToolTip = c == 4 && line.NotInstalled ? "Not Installed (" + line.Status + ")" : cells[c];
                    if (c == 4 && line.NotInstalled)
                    {
                        cell.Foreground = Brushes.Orange;
                    }
                    else if (c == 4 && line.Status == "Update Found")
                    {
                        cell.Foreground = Brushes.LightGreen;
                    }
                    else if (c == 4 && (line.Status == "Check Due" || line.Status == "No Source"))
                    {
                        cell.Foreground = Brushes.Gold;
                    }

                    put(g, c + 1, cell);
                }

                line.Row = g;
                rows.Children.Add(g);
            }

            var list = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            // the buttons that act on the ticked apps; the window closes, the tool runs, the window comes back
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            Action<string, bool, Func<List<Game>, Action>> act = (text, single, make) =>
            {
                var button = new Button { Content = text, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
                button.Click += delegate
                {
                    var games = lines.Where(l => l.Tick.IsChecked == true)
                        .Select(l => api.Database.Games.Get(l.Id)).Where(g => g != null).ToList();
                    message.Text = games.Count == 0 ? "Tick one or more apps first."
                        : single && games.Count > 1 ? "Tick just one app for this."
                        : string.Empty;
                    if (message.Text.Length == 0)
                    {
                        pick(new ToolEntry("Apps", text, string.Empty, make(games)));
                    }
                };
                buttons.Children.Add(button);
            };
            act("Check for Updates", false, games => () => CheckSelected(games));
            act("Edit Source", false, games => () => EditSourcesFor(games));
            act("Create App Images", false, games => () => CreateArt(games));
            act("Download Installer", false, games => () => DownloadFor(games));
            act("Set Installed File", false, games => () => SetInstalledFiles(games));

            var panel = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(header, Dock.Top);
            var table = new DockPanel();
            table.Children.Add(header);
            table.Children.Add(list);
            var frame = new Border { BorderThickness = new Thickness(1), Child = table, Padding = new Thickness(2) };
            LineColor(frame, Border.BorderBrushProperty, search);
            frame.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { Source = search });
            var bottom = new StackPanel();
            bottom.Children.Add(message);
            bottom.Children.Add(buttons);
            DockPanel.SetDock(bottom, Dock.Bottom);
            panel.Children.Add(top);
            panel.Children.Add(bottom);
            panel.Children.Add(frame);
            apply();
            return panel;
        }

        /// <summary>Gives a line or border the same color as the search box.</summary>
        private static void LineColor(Border line, DependencyProperty property, Control searchBox)
        {
            // a light, see-through white, so the lines show on the table's fill
            line.SetValue(property, new SolidColorBrush(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)));
        }

        /// <summary>A lighter tick box, so it still shows on the table's fill.</summary>
        private static void LightBox(CheckBox box, Control searchBox)
        {
            // the box is filled like the table, with a lighter outline
            box.SetBinding(Control.BackgroundProperty, new System.Windows.Data.Binding("Background") { Source = searchBox });
            box.BorderBrush = ArtQueue.BoxEdge;
        }

        /// <summary>Source boxes for just the chosen apps.</summary>
        private void EditSourcesFor(List<Game> games)
        {
            var state = Load();
            var apps = Apps(state).Where(a => games.Any(g => g.Id == a.Id)).OrderBy(a => a.Name).ToList();
            if (apps.Count == 0)
            {
                api.Dialogs.ShowMessage("None of these is in a category containing \"Apps (\".", ToolkitPlugin.Title);
                return;
            }

            var boxes = new Dictionary<Guid, TextBox>();
            var list = new StackPanel();
            foreach (var app in apps)
            {
                var box = new TextBox { Text = app.Source ?? string.Empty, Width = 360 };
                boxes[app.Id] = box;
                list.Children.Add(Row(app.Name + "  (" + app.Category + ")", box));
            }

            if (!Window("App Update Sources - " + apps.Count + (apps.Count == 1 ? " app" : " apps"),
                "Where to look: winget:Publisher.Name, github:owner/repo, steam:appid, or manual. Empty means no source yet.",
                list, "Save", null, null))
            {
                return;
            }

            foreach (var app in apps)
            {
                var text = boxes[app.Id].Text.Trim();
                if (text.Length == 0)
                {
                    state.Sources.Remove(app.Id);
                }
                else
                {
                    state.Sources[app.Id] = text;
                }
            }

            Save(state);
        }
    }
}
