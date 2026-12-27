using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Apps page while its Updates filter is on: the waiting updates in the sections Portable, Winget and Manual, with
    /// a tick for each. Clicking a name opens the app's own window.
    /// </summary>
    internal partial class AppUpdates
    {
        // kept while Playnite is open, since the page is made anew after each tool that ran from it
        private static readonly Dictionary<Guid, bool> updateTicks = new Dictionary<Guid, bool>();
        private static List<string> updateProblems = new List<string>(); // what the last check couldn't look at
        private static double updatesScroll;

        /// <summary>After a check: opens the Apps page on what was found, or says that there is nothing.</summary>
        private void ShowOnPage(List<string> problems)
        {
            updateProblems = problems;
            var state = Load();
            if (state.Pending.Count == 0 && problems.Count == 0)
            {
                if (state.Finish.Count > 0)
                {
                    FinishWinget();
                }
                else
                {
                    Toast.Show(api, "No app updates waiting.");
                }

                return;
            }

            StartFilter = UpdatesFilter;
            if (OpenAppsPage != null)
            {
                OpenAppsPage();
            }
        }

        /// <summary>Show Updates: marks what turns out to be updated already, then opens the list.</summary>
        public void ReviewPending()
        {
            var state = Load();
            if (state.Finish.Count > 0 || state.Pending.Count > 0)
            {
                LookForUpdated(state.Finish.Count > 0);
            }

            ShowOnPage(new List<string>());
        }

        /// <summary>A file beside the one with the window size, for column widths.</summary>
        private static string PageFile(string name)
        {
            return ToolkitWindow.SizeFile == null ? null : Path.Combine(Path.GetDirectoryName(ToolkitWindow.SizeFile), name);
        }

        private static void LoadColumns(AppCols cols, string file)
        {
            try
            {
                if (file != null && File.Exists(file))
                {
                    cols.Load(File.ReadAllText(file));
                }
            }
            catch (Exception)
            {
                // the standard widths are fine
            }
        }

        /// <summary>A line at the right edge of a column title that can be dragged to change the column's width.</summary>
        private static void AddColumnHandle(Grid head, AppCols cols, int column, string file)
        {
            // a thin marker, with a wider invisible handle to grab
            var marker = new Border { Width = 1, Margin = new Thickness(0, 7, 3, 7), HorizontalAlignment = HorizontalAlignment.Right, Background = Tk.TileBorderBrush };
            Grid.SetColumn(marker, column);
            head.Children.Add(marker);
            var handle = new Thumb { Width = 8, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.SizeWE, Opacity = 0 };
            var which = column - 1;
            handle.DragDelta += (s, e) =>
            {
                cols.Set(which, cols.Get(which) + e.HorizontalChange);
                head.ColumnDefinitions[column].Width = new GridLength(cols.Get(which));
            };
            handle.DragCompleted += delegate
            {
                try
                {
                    if (file != null)
                    {
                        File.WriteAllText(file, cols.Text());
                    }
                }
                catch (Exception)
                {
                    // only the widths are lost
                }
            };
            Grid.SetColumn(handle, column);
            head.Children.Add(handle);
        }

        private static CheckBox TickBox(string tip)
        {
            return new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), ToolTip = tip, Background = Tk.ControlBrush, BorderBrush = Tk.MutedBrush };
        }

        private static TextBlock Cell(TextBlock text, string tip)
        {
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.HorizontalAlignment = HorizontalAlignment.Left;
            text.Margin = new Thickness(8, 0, 8, 0);
            text.MaxWidth = double.PositiveInfinity;
            text.ToolTip = tip ?? text.Text;
            return text;
        }

        /// <summary>An app's name that opens its window.</summary>
        internal static TextBlock NameLink(string name, Action open)
        {
            var text = Cell(Ui.Text(name), "Open " + name);
            text.Cursor = Cursors.Hand;
            text.TextDecorations = new TextDecorationCollection
            {
                new TextDecoration(TextDecorationLocation.Underline, new Pen(Tk.TileBorderBrush, 1), 2, TextDecorationUnit.Pixel, TextDecorationUnit.Pixel)
            };
            text.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                text.Dispatcher.BeginInvoke(open); // after the click is over, so the mouse isn't held by the list
            };
            return text;
        }

        /// <summary>One line of the Updates list; its columns follow the dragged widths.</summary>
        private static Grid UpdateLine(AppCols cols, params FrameworkElement[] cells)
        {
            var grid = new Grid { Height = 34, Background = Brushes.Transparent };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            for (var i = 0; i < 3; i++)
            {
                var column = new ColumnDefinition();
                BindingOperations.SetBinding(column, ColumnDefinition.WidthProperty, new Binding("W" + i) { Source = cols });
                grid.ColumnDefinitions.Add(column);
            }

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
            for (var i = 0; i < cells.Length; i++)
            {
                if (cells[i] != null)
                {
                    Grid.SetColumn(cells[i], i);
                    grid.Children.Add(cells[i]);
                }
            }

            return grid;
        }

        /// <summary>
        /// Draws the waiting updates. The install button belongs to the page: its text follows the ticks here.
        /// Search gets the action that hides the apps whose names don't match.
        /// </summary>
        private UIElement UpdatesView(Action<string, Action> run, Button install, out Action<string> search)
        {
            var state = Load();
            var rows = UpdateRows(state);
            foreach (var gone in updateTicks.Keys.Where(k => rows.All(r => r.Found.Id != k)).ToList())
            {
                updateTicks.Remove(gone);
            }

            var cols = new AppCols(200, 200, 250);
            var colFile = PageFile("updates-columns.txt");
            LoadColumns(cols, colFile);
            var titles = new[] { "Portable", "Winget", "Manual", "Windows" };
            var body = new StackPanel();
            var boxes = new List<Tuple<UpdateRow, CheckBox, FrameworkElement>>();
            var changes = new List<Action>();     // each section's own count
            var searches = new List<Action<string>>();
            var tickAll = TickBox("Tick or untick every update shown");
            Func<List<UpdateRow>> chosen = () => boxes.Where(b => b.Item2.IsChecked == true).Select(b => b.Item1).ToList();
            Action count = () =>
            {
                var ticked = chosen();
                install.Content = (ticked.Count > 0 && ticked.All(r => r.Section == 2) ? "Mark as Updated (" : "Install Updates (") + ticked.Count + ")";
                install.IsEnabled = ticked.Count > 0;
                tickAll.IsChecked = ticked.Count > 0 && ticked.Count == boxes.Count(b => b.Item2.IsEnabled);
                changes.ForEach(c => c());
            };
            Action<IEnumerable<Tuple<UpdateRow, CheckBox, FrameworkElement>>, bool> tickThese = (some, on) =>
            {
                foreach (var pair in some.Where(b => b.Item2.IsEnabled && b.Item3.Visibility == Visibility.Visible))
                {
                    pair.Item2.IsChecked = on;
                    updateTicks[pair.Item1.Found.Id] = on;
                }

                count();
            };

            foreach (var s in SectionOrder)
            {
                var section = s;
                var some = rows.Where(r => r.Section == section).ToList();
                if (some.Count == 0)
                {
                    continue;
                }

                var mine = new List<Tuple<UpdateRow, CheckBox, FrameworkElement>>();
                var all = TickBox("Tick or untick this section");
                all.IsEnabled = some.Any(r => r.CanTick);
                all.Click += delegate { tickThese(mine, all.IsChecked == true); };
                var title = Ui.Bold(titles[section]);
                title.VerticalAlignment = VerticalAlignment.Center;
                title.Margin = new Thickness(9, 0, 12, 0);
                var note = Ui.Muted(string.Empty);
                note.VerticalAlignment = VerticalAlignment.Center;
                var headLine = new DockPanel { Height = 34, LastChildFill = false };
                headLine.Children.Add(all);
                headLine.Children.Add(title);
                headLine.Children.Add(note);
                if (section == 1)
                {
                    var hereText = Ui.Muted("Install Here Instead of UniGetUI");
                    hereText.VerticalAlignment = VerticalAlignment.Center;
                    hereText.Margin = new Thickness(8, 0, 12, 0);
                    DockPanel.SetDock(hereText, Dock.Right);
                    headLine.Children.Add(hereText);
                    var here = Dlg.Switch(new CheckBox { IsChecked = !state.ByUniGetUI, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Off: the Toolkit only backs up the installers, and you update in UniGetUI" });
                    here.Click += delegate
                    {
                        run("Install Winget Updates Here: " + (here.IsChecked == true ? "On" : "Off"), () =>
                        {
                            var latest = Load();
                            latest.ByUniGetUI = here.IsChecked != true;
                            Save(latest);
                        });
                    };
                    DockPanel.SetDock(here, Dock.Right);
                    headLine.Children.Add(here);
                }

                var headBorder = new Border { Background = Tk.TileBrush, BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = headLine };
                body.Children.Add(headBorder);
                foreach (var each in some)
                {
                    var row = each;
                    bool before;
                    var box = TickBox(row.CanTick ? null : "Set it up first");
                    box.IsEnabled = row.CanTick;
                    box.IsChecked = row.CanTick && (updateTicks.TryGetValue(row.Found.Id, out before) ? before : row.Tick);
                    box.Click += delegate
                    {
                        updateTicks[row.Found.Id] = box.IsChecked == true;
                        count();
                    };

                    var version = Ui.Text(string.Empty);
                    version.Inlines.Add(new Run((string.IsNullOrEmpty(row.Found.OldVersion) ? "none" : row.Found.OldVersion) + "  \u2192  ") { Foreground = Tk.MutedBrush });
                    version.Inlines.Add(new Run(row.Found.Rolling ? "newer build" : row.Found.NewVersion));
                    Cell(version, VersionTip(row.Found));
                    var what = Cell(row.Warn ? Colored(row.Text, Ui.Warn) : Ui.Text(row.Text), null);
                    var line = UpdateLine(cols, box, NameLink(row.Found.Name, () => run("App: " + row.Found.Name, () => OpenApp(row.Game))), version, what,
                        RowButtons(row, run, () =>
                        {
                            box.IsChecked = true; // it was started to update itself, so marking it comes next
                            updateTicks[row.Found.Id] = true;
                            count();
                        }));
                    // a click beside the name ticks the app, as in the full list
                    line.MouseLeftButtonUp += (o, e) =>
                    {
                        if (row.CanTick && !e.Handled && !OverControl(e.OriginalSource as DependencyObject, line))
                        {
                            box.IsChecked = box.IsChecked != true;
                            updateTicks[row.Found.Id] = box.IsChecked == true;
                            count();
                        }
                    };
                    line.MouseEnter += delegate { line.Background = new SolidColorBrush(Tk.TileHover); };
                    line.MouseLeave += delegate { line.Background = Brushes.Transparent; };
                    var pair = Tuple.Create(row, box, (FrameworkElement)line);
                    mine.Add(pair);
                    boxes.Add(pair);
                    body.Children.Add(line);
                }

                changes.Add(() =>
                {
                    var on = mine.Count(b => b.Item2.IsChecked == true);
                    all.IsChecked = on > 0 && on == mine.Count(b => b.Item2.IsEnabled);
                    note.Text = section == 2 ? "Update these yourself, then tick them." : on + " of " + mine.Count + " ticked" + (section == 3 ? ". Their installers open one after another." : string.Empty);
                });
                searches.Add(text =>
                {
                    foreach (var pair in mine)
                    {
                        pair.Item3.Visibility = text.Length == 0 || pair.Item1.Found.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ? Visibility.Visible : Visibility.Collapsed;
                    }

                    headBorder.Visibility = mine.Any(p => p.Item3.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
                });
            }

            if (rows.Count == 0)
            {
                var none = Ui.Muted("No updates waiting.");
                none.Margin = new Thickness(14, 16, 14, 16);
                body.Children.Add(none);
            }

            if (updateProblems.Count > 0)
            {
                var text = Ui.Muted(string.Join("\n", updateProblems.ToArray()));
                text.MaxWidth = double.PositiveInfinity;
                var card = PageParts.Card("Couldn't Check", "Try these again later.", text);
                card.Margin = new Thickness(12);
                body.Children.Add(card);
            }

            // ---- the titles
            var head = new Grid { Height = 34, Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            for (var i = 0; i < 3; i++)
            {
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cols.Get(i)) });
            }

            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
            tickAll.IsEnabled = rows.Any(r => r.CanTick);
            tickAll.Click += delegate { tickThese(boxes, tickAll.IsChecked == true); };
            head.Children.Add(tickAll);
            var names = new[] { "App", "Version", "What Happens" };
            for (var i = 0; i < names.Length; i++)
            {
                var name = Dlg.ColumnTitle(names[i]);
                name.VerticalAlignment = VerticalAlignment.Center;
                name.Margin = new Thickness(8, 0, 8, 0);
                Grid.SetColumn(name, i + 1);
                head.Children.Add(name);
                AddColumnHandle(head, cols, i + 1, colFile);
            }

            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var placed = false;
            scroll.Loaded += delegate
            {
                scroll.ScrollToVerticalOffset(updatesScroll);
                placed = true;
            };
            scroll.Unloaded += delegate { placed = false; };
            scroll.ScrollChanged += (o, e) =>
            {
                if (placed && scroll.ExtentHeight > 0)
                {
                    updatesScroll = e.VerticalOffset;
                }
            };

            install.Click += delegate
            {
                var ticked = chosen();
                if (ticked.Count > 0)
                {
                    run("Install Updates", () => InstallChosen(ticked));
                }
            };
            count();
            search = text => searches.ForEach(a => a(text));

            var table = new DockPanel();
            var titleLine = new Border { BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = head };
            DockPanel.SetDock(titleLine, Dock.Top);
            table.Children.Add(titleLine);
            table.Children.Add(scroll);
            return GameTile(table, new Thickness(0, 0, 0, 4));
        }

        private static string VersionTip(Found found)
        {
            return found.Rolling ? "Its newest build has no number. The version is read from the program after the update."
                : found.DateGuessed ? found.NewVersion + ", no release date given" : found.NewVersion + ", released " + Day(found.Date);
        }

        /// <summary>True when the click was on a tick box or button, which do their own work.</summary>
        private static bool OverControl(DependencyObject at, DependencyObject row)
        {
            while (at != null && at != row)
            {
                if (at is ButtonBase)
                {
                    return true;
                }

                at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
            }

            return false;
        }

        /// <summary>The one or two buttons an update needs. Everything else is in the app's own window.</summary>
        private FrameworkElement RowButtons(UpdateRow row, Action<string, Action> run, Action started)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
            if (row.Button != null)
            {
                var button = RowButton(new Button { Content = row.Button }, 90);
                button.Click += delegate
                {
                    run(row.Button + ": " + row.Found.Name, () =>
                    {
                        if (row.Section == 2 ? ShowSteps(row) : SetUpOne(row.Game))
                        {
                            updateTicks.Remove(row.Found.Id);
                        }
                    });
                };
                buttons.Children.Add(button);
                return buttons;
            }

            if (row.Section != 2)
            {
                return buttons;
            }

            if (CanRun(row.Game))
            {
                var start = RowButton(new Button { Content = "Run App", ToolTip = "Start it to use its own updater" }, 74);
                start.Click += delegate
                {
                    RunApp(row.Game);
                    started();
                };
                buttons.Children.Add(start);
            }

            var links = WebLinks(row.Game, row.Found.Page);
            if (links.Count > 0)
            {
                Button page;
                if (links.Count == 1)
                {
                    page = new Button { Content = "Open Page", ToolTip = links[0].Value };
                    page.Click += delegate { OpenLink(links[0].Value); };
                }
                else
                {
                    page = LinksButton(row.Game, row.Found.Page);
                }

                RowButton(page, 74).Margin = new Thickness(6, 0, 0, 0);
                buttons.Children.Add(page);
            }

            return buttons;
        }

        /// <summary>Installs the ticked updates; when all of them were updated by the user, it only marks them.</summary>
        private void InstallChosen(List<UpdateRow> chosen)
        {
            if (chosen.Any(r => r.Section != 2))
            {
                InstallUpdates(chosen);
                return;
            }

            var marked = new List<string>();
            foreach (var row in chosen)
            {
                var written = MarkByProgram(row);
                updateTicks.Remove(row.Found.Id);
                if (written != null)
                {
                    marked.Add(row.Found.Name + " is now " + written + ".");
                }
            }

            ages.RunIfOn();
            if (marked.Count > 0)
            {
                Toast.Show(api, marked.Count == 1 ? marked[0] : marked.Count + " apps marked as updated.");
            }
        }
    }
}
