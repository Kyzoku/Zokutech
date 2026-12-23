using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Apps page: every app in a list with filters and one main Check for Updates button, plus a bar for the ticked apps.
    /// Built like the Games page: tiles, theme colors, one main button.
    /// </summary>
    internal partial class AppUpdates
    {
        /// <summary>The widths of a table's resizable columns, shared by its header and every row.</summary>
        public class AppCols : INotifyPropertyChanged
        {
            private readonly double[] w;

            public AppCols(params double[] widths)
            {
                w = widths;
            }

            public event PropertyChangedEventHandler PropertyChanged;

            public GridLength W0 { get { return new GridLength(w[0]); } }
            public GridLength W1 { get { return new GridLength(w[1]); } }
            public GridLength W2 { get { return new GridLength(w[2]); } }
            public GridLength W3 { get { return new GridLength(w[3]); } }
            public GridLength W4 { get { return new GridLength(w[4]); } }

            public double Get(int index)
            {
                return w[index];
            }

            public void Set(int index, double value)
            {
                w[index] = Math.Max(50, value);
                var handler = PropertyChanged;
                if (handler != null)
                {
                    handler(this, new PropertyChangedEventArgs("W" + index));
                }
            }

            public string Text()
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                return string.Join(",", w.Select(x => Math.Round(x).ToString(inv)).ToArray());
            }

            public void Load(string text)
            {
                var parts = (text ?? string.Empty).Split(',');
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var parsed = new double[w.Length];
                if (parts.Length != w.Length)
                {
                    return; // an older file with another column layout
                }

                for (var i = 0; i < w.Length; i++)
                {
                    if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, inv, out parsed[i]) || parsed[i] < 50)
                    {
                        return;
                    }
                }

                for (var i = 0; i < w.Length; i++)
                {
                    w[i] = parsed[i];
                }
            }
        }

        /// <summary>One row of the Apps page.</summary>
        public class AppLine : INotifyPropertyChanged
        {
            public Guid Id;
            public AppCols Cols { get; set; }
            public string Name { get; set; }
            public string Age { get; set; }
            public string Version { get; set; }
            public string Source { get; set; }
            public string SourceTip { get; set; }
            public string Portable { get; set; }
            public Brush PortableBrush { get; set; }
            public string StatusText { get; set; }
            public string StatusTip { get; set; }
            public Brush StatusBrush { get; set; }
            public bool UpdateFound;
            public bool CheckDue;
            public bool NoSource;
            public bool NoArt;
            public bool NotInstalled;
            public bool NoFile;
            public bool Ignored;
            public Action TickChanged;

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

                    if (TickChanged != null)
                    {
                        TickChanged();
                    }
                }
            }
        }

        private static readonly string[] Filters = { "All", "Updates", "Manual", "No Images", "No Source", "Not Installed", "No Installed File", "Portable", "Ignored" };
        private const int UpdatesFilter = 1;
        private const int ManualFilter = 2;
        private const int PortableFilter = 7;
        private const int IgnoredFilter = 8;
        private static readonly int[] FilterOrder = { 0, UpdatesFilter, ManualFilter, PortableFilter, 5 };
        private static readonly int[] MoreFilters = { 3, 4, 6, IgnoredFilter }; // under More

        private static readonly string[] FilterHelp =
        {
            "Click a name to open the app.",
            "Ticked apps are updated. Click a name for more.",
            "Apps you check yourself that are due.",
            "Apps with no Toolkit images yet.",
            "Apps with no place to look for updates. Click a name to pick one.",
            "Apps whose files are gone.",
            "Apps with no file that shows they are installed.",
            "Apps the Toolkit updates by replacing their files.",
            "Apps whose updates you ignore. They show only here."
        };

        // what the page keeps when it is drawn again after a tool ran
        private static string appsSearch = string.Empty;
        private static HashSet<Guid> appsTicked = new HashSet<Guid>();
        private static int appsSort = 1; // header column: 1 App, 2 Age, 3 Version, 4 Source, 5 Portable Updates, 6 Status
        private static bool appsSortDown;
        private static int appsFilter;      // kept while Playnite is open, like the search and the ticks
        private static double appsScroll;
        private static readonly string[] AppSortProperties = { null, "Name", "Age", "Version", "Source", "Portable", "StatusText" };

        private const string AppRowXaml =
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<Grid Height='30'>" +
            "<Grid.ColumnDefinitions>" +
            "<ColumnDefinition Width='34'/><ColumnDefinition Width='{Binding Cols.W0}'/><ColumnDefinition Width='{Binding Cols.W1}'/>" +
            "<ColumnDefinition Width='{Binding Cols.W2}'/><ColumnDefinition Width='{Binding Cols.W3}'/><ColumnDefinition Width='{Binding Cols.W4}'/>" +
            "<ColumnDefinition Width='*' MinWidth='120'/>" +
            "</Grid.ColumnDefinitions>" +
            "<CheckBox Grid.Column='0' IsChecked='{Binding IsTicked, Mode=TwoWay}' VerticalAlignment='Center' Margin='10,0,0,0' Background='@CONTROL@' BorderBrush='@MUTED@'/>" +
            "<TextBlock Grid.Column='1' Text='{Binding Name}' ToolTip='{Binding Name}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' HorizontalAlignment='Left' Margin='8,0' Cursor='Hand' Tag='open' Foreground='{DynamicResource TextBrush}'>" +
            "<TextBlock.TextDecorations><TextDecorationCollection><TextDecoration Location='Underline' PenOffset='2' PenOffsetUnit='Pixel' PenThicknessUnit='Pixel'>" +
            "<TextDecoration.Pen><Pen Brush='@TILEBORDER@' Thickness='1'/></TextDecoration.Pen></TextDecoration></TextDecorationCollection></TextBlock.TextDecorations></TextBlock>" +
            "<TextBlock Grid.Column='2' Text='{Binding Age}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='@MUTED@'/>" +
            "<TextBlock Grid.Column='3' Text='{Binding Version}' ToolTip='{Binding Version}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='{DynamicResource TextBrush}'/>" +
            "<TextBlock Grid.Column='4' Text='{Binding Source}' ToolTip='{Binding SourceTip}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='@MUTED@'/>" +
            "<TextBlock Grid.Column='5' Text='{Binding Portable}' ToolTip='{Binding Portable}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='{Binding PortableBrush}'/>" +
            "<TextBlock Grid.Column='6' Text='{Binding StatusText}' ToolTip='{Binding StatusTip}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='{Binding StatusBrush}'/>" +
            "</Grid></DataTemplate>";

        public UIElement AppsView(Action<ToolEntry> pick)
        {
            var state = Load();
            var art = LoadArt();
            var due = new HashSet<Guid>(Due(state).Select(a => a.Id));
            var pending = new HashSet<Guid>(state.Pending.Select(p => p.Id));
            var finish = new HashSet<Guid>(state.Finish.Select(p => p.Id));
            var withFile = new HashSet<Guid>(LoadInstalled().Files.Keys);
            var setups = LoadPortable();

            // column widths: dragging a header edge changes them, and they are kept between sessions
            var cols = new AppCols(230, 130, 110, 150, 150);
            var colFile = PageFile("apps-columns.txt");
            LoadColumns(cols, colFile);

            var good = new SolidColorBrush(Ui.Good);
            var warn = new SolidColorBrush(Ui.Warn);
            var bad = new SolidColorBrush(Ui.Bad);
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
                var status = app.Ignored ? "Ignored"
                    : pending.Contains(app.Id) ? "Update Found"
                    : finish.Contains(app.Id) ? "Finish in UniGetUI"
                    : app.Source == null ? "No Source"
                    : due.Contains(app.Id) ? "Manual Check Due"
                    : Checkable(app) ? "Up to Date" : "Manual";
                var line = new AppLine
                {
                    Id = app.Id,
                    Cols = cols,
                    Name = app.Name,
                    Age = age,
                    Version = app.Version ?? string.Empty,
                    Source = SourceText.Label(app.Source),
                    SourceTip = app.Source ?? "Not set",
                    UpdateFound = status == "Update Found",
                    CheckDue = status == "Manual Check Due",
                    NoSource = status == "No Source",
                    NoArt = !art.Games.ContainsKey(app.Id),
                    NotInstalled = !game.IsInstalled,
                    NoFile = !withFile.Contains(app.Id),
                    Ignored = app.Ignored,
                    Portable = PortableState(game, app.Source, setups)
                };
                line.PortableBrush = app.Ignored ? Tk.MutedBrush : line.Portable.StartsWith("Automatic") ? (Brush)good : line.Portable.StartsWith("Review First") ? new SolidColorBrush(Tk.Text) : Tk.MutedBrush;
                line.StatusText = line.NotInstalled ? "Not Installed" : status;
                line.StatusTip = line.NotInstalled ? "Not Installed (" + status + ")" : status;
                line.StatusBrush = line.NotInstalled ? (Brush)bad
                    : line.UpdateFound ? (Brush)good
                    : (line.CheckDue || line.NoSource || finish.Contains(app.Id)) ? (Brush)warn
                    : Tk.MutedBrush;
                line.IsTicked = appsTicked.Contains(app.Id);
                lines.Add(line);
            }

            var filter = StartFilter != 0 ? StartFilter : appsFilter;
            appsScroll = StartFilter != 0 ? 0 : appsScroll;
            if (filter == IgnoredFilter && lines.All(l => !l.Ignored))
            {
                filter = 0; // the last ignored app is back
            }

            appsFilter = filter;
            if (StartFilter != 0)
            {
                appsSearch = string.Empty; // or it would hide what was asked for
                StartFilter = 0;
            }

            var shown = lines.Where(l => !l.Ignored).ToList(); // ignored apps are only under their own filter
            var counts = new[]
            {
                shown.Count, shown.Count(l => l.UpdateFound), shown.Count(l => l.CheckDue), shown.Count(l => l.NoArt),
                shown.Count(l => l.NoSource), shown.Count(l => l.NotInstalled), shown.Count(l => l.NoFile),
                shown.Count(l => l.Portable.Length > 0), lines.Count(l => l.Ignored)
            };

            Func<AppLine, bool> matches = l => l.Ignored ? filter == IgnoredFilter : filter == 0 || (filter == 1 && l.UpdateFound) || (filter == 2 && l.CheckDue)
                || (filter == 3 && l.NoArt) || (filter == 4 && l.NoSource) || (filter == 5 && l.NotInstalled) || (filter == 6 && l.NoFile)
                || (filter == PortableFilter && l.Portable.Length > 0);

            // ---- the list
            var template = (DataTemplate)XamlReader.Parse(Tk.Fill(AppRowXaml));
            var itemStyle = (Style)XamlReader.Parse(Tk.Fill(ItemStyleXaml));
            var view = CollectionViewSource.GetDefaultView(lines);
            var list = new ListBox
            {
                ItemsSource = view,
                ItemTemplate = template,
                ItemContainerStyle = itemStyle,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                SelectionMode = SelectionMode.Single
            };
            var panelFactory = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
            list.ItemsPanel = new ItemsPanelTemplate(panelFactory);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Visible);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(list, true);
            KeepScroll(list, () => appsScroll, at => appsScroll = at);
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);

            // ---- the top tile: filters and search, then what the filter means and the main button
            var search = new TextBox { Width = 210, Padding = new Thickness(8, 5, 8, 5), FontSize = 12, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Text = appsSearch ?? string.Empty };
            var hint = Ui.Text("Search Apps...");
            hint.FontSize = 12;
            hint.Foreground = Tk.MutedBrush;
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(12, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.HorizontalAlignment = HorizontalAlignment.Left;
            var searchGrid = new Grid();
            searchGrid.Children.Add(search);
            searchGrid.Children.Add(hint);
            var searchFrame = GameTile(searchGrid, new Thickness(0));
            searchFrame.Margin = new Thickness(12, 0, 0, 8);
            searchFrame.VerticalAlignment = VerticalAlignment.Top;

            var chips = new List<Button>();
            var chipRow = new WrapPanel();
            var count = Ui.Muted(string.Empty);
            var help = Ui.Muted(string.Empty);
            var tickText = Ui.Text(string.Empty);
            tickText.VerticalAlignment = VerticalAlignment.Center;
            tickText.Margin = new Thickness(0, 0, 14, 0);
            var bottom = (Border)null;
            Action<List<AppLine>> forKind = null; // shows the buttons that fit the ticked apps
            var bulk = false;

            Border tableTile = null;
            var tableHost = new Grid(); // the table, or the Updates list
            UIElement updates = null;
            Action<string> searchUpdates = null;
            Action<string, Action> run = (text, action) => pick(new ToolEntry("Apps", text, string.Empty, action));
            var install = new Button { Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), Tag = Look.Primary };
            Action fillTools = null; // the buttons beside the filter's help follow the filter
            Button moreFilter = null;

            var titles = new[] { null, "App", "Age", "Version", "Source", "Portable Updates", "Status" };
            var sortTitles = new List<TextBlock>();
            for (var k = 0; k < titles.Length; k++)
            {
                sortTitles.Add(null);
            }

            Action apply = () =>
            {
                appsSearch = search.Text;
                var text = search.Text.Trim();
                var onUpdates = filter == UpdatesFilter;
                if (onUpdates && updates == null)
                {
                    updates = UpdatesView(run, install, out searchUpdates);
                    tableHost.Children.Add(updates);
                }

                if (updates != null)
                {
                    updates.Visibility = onUpdates ? Visibility.Visible : Visibility.Collapsed;
                    searchUpdates(text);
                }

                tableTile.Visibility = onUpdates ? Visibility.Collapsed : Visibility.Visible;
                view.Filter = o =>
                {
                    var l = (AppLine)o;
                    return matches(l) && (text.Length == 0 || l.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
                };
                view.SortDescriptions.Clear();
                var direction = appsSortDown ? ListSortDirection.Descending : ListSortDirection.Ascending;
                view.SortDescriptions.Add(new SortDescription(AppSortProperties[appsSort], direction));
                if (appsSort != 1)
                {
                    view.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
                }

                for (var k = 1; k < sortTitles.Count; k++)
                {
                    sortTitles[k].Text = titles[k] + (k == appsSort ? (appsSortDown ? "  \u25BC" : "  \u25B2") : string.Empty);
                }

                view.Refresh();
                count.Text = onUpdates ? "Last checked: " + Ui.Ago(LastCheckTime()) : "Showing " + view.Cast<object>().Count().ToString("N0") + " of " + (filter == IgnoredFilter ? lines.Count - shown.Count : shown.Count).ToString("N0") + " apps  \u00B7  Last checked: " + Ui.Ago(LastCheckTime());
                help.Text = FilterHelp[filter];
                for (var i = 0; i < chips.Count; i++)
                {
                    chips[i].Tag = FilterOrder[i] == filter ? Look.Selected : null;
                }

                var hidden = MoreFilters.Contains(filter);
                moreFilter.Tag = hidden ? Look.Selected : null;
                moreFilter.Content = (hidden ? Filters[filter] + "  " + counts[filter].ToString("N0") : "More") + " \u25BE";
                fillTools();
                if (bottom != null)
                {
                    bottom.Visibility = !onUpdates && lines.Any(l => l.IsTicked) ? Visibility.Visible : Visibility.Collapsed;
                }

                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            };

            Action ticksChanged = () =>
            {
                var ticked = lines.Where(l => l.IsTicked).Select(l => l.Id).ToList();
                appsTicked = new HashSet<Guid>(ticked);
                tickText.Text = ticked.Count + " Ticked";
                if (forKind != null)
                {
                    forKind(lines.Where(l => l.IsTicked).ToList());
                }

                if (bottom != null)
                {
                    bottom.Visibility = ticked.Count > 0 && filter != UpdatesFilter ? Visibility.Visible : Visibility.Collapsed;
                }
            };
            foreach (var line in lines)
            {
                line.TickChanged = () =>
                {
                    if (!bulk)
                    {
                        ticksChanged();
                    }
                };
            }

            foreach (var each in FilterOrder)
            {
                var index = each;
                var chip = new Button { Content = Filters[index] + "  " + counts[index].ToString("N0"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 8) };
                chip.Click += delegate
                {
                    filter = appsFilter = index;
                    apply();
                };
                chips.Add(chip);
                chipRow.Children.Add(chip);
            }

            var filterMenu = new ContextMenu();
            foreach (var each in MoreFilters)
            {
                var index = each;
                if (counts[index] == 0 && index != filter)
                {
                    continue;
                }

                var entry = new MenuItem { Header = Filters[index] + "  " + counts[index].ToString("N0") };
                entry.Click += delegate
                {
                    filter = appsFilter = index;
                    apply();
                };
                filterMenu.Items.Add(entry);
            }

            Look.Dress(filterMenu);
            moreFilter = new Button { Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 8) };
            moreFilter.Click += delegate
            {
                filterMenu.PlacementTarget = moreFilter;
                filterMenu.Placement = PlacementMode.Bottom;
                filterMenu.IsOpen = true;
            };
            moreFilter.Visibility = filterMenu.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            chipRow.Children.Add(moreFilter);

            search.TextChanged += delegate { apply(); };

            var chipLine = new DockPanel();
            DockPanel.SetDock(searchFrame, Dock.Right);
            chipLine.Children.Add(searchFrame);
            chipLine.Children.Add(chipRow);

            // the gear: everything that isn't the daily job, each with a sentence on what it does
            var gearMenu = new ContextMenu();
            Action<string, string, Action> gearItem = (text, about, action) =>
            {
                var stack = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
                var name = Ui.Text(text);
                name.TextWrapping = TextWrapping.NoWrap;
                var note = Ui.Muted(about);
                note.Margin = new Thickness(0, 1, 0, 0);
                note.MaxWidth = 340;
                stack.Children.Add(name);
                stack.Children.Add(note);
                var entry = new MenuItem { Header = stack };
                entry.Click += delegate { run(text, action); };
                gearMenu.Items.Add(entry);
            };
            gearItem("Sources...", "Where every app is checked, in one list. Also finds missing ones.", EditSources);
            gearItem("Set Up All Portable Apps...", "Every app where nothing has to be decided.", SetUpAll);
            gearItem("Check Installed Apps...", "Finds missing apps and wrong version numbers.", CheckInstalledApps);
            gearItem("Update App Ages", "Current or Discontinued. Also runs by itself.", ages.UpdateNow);
            gearItem("Open Logos Folder", "Logos for app images, named after the app.", OpenLogos);
            Look.Dress(gearMenu);
            var gear = new Button { Content = "\uE713", FontFamily = new FontFamily(Ui.IconFont), Padding = new Thickness(11, 6, 11, 6), ToolTip = "More Tools" };
            gear.Click += delegate
            {
                gearMenu.PlacementTarget = gear;
                gearMenu.Placement = PlacementMode.Bottom;
                gearMenu.IsOpen = true;
            };

            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            Func<string, string, Action, Button> toolButton = (text, log, action) =>
            {
                var button = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
                button.Click += delegate { run(log, action); };
                return button;
            };
            fillTools = () =>
            {
                // from left to right the same every time; only the next step is highlighted
                tools.Children.Clear();
                var onUpdates = filter == UpdatesFilter;
                Button next = null;
                if (due.Count > 0)
                {
                    var manual = toolButton("Manual Checks (" + due.Count + ")", "Manual Checks", ShowManual);
                    next = filter == ManualFilter ? manual : null;
                    tools.Children.Add(manual);
                }

                var checkAll = toolButton("Check for Updates", "Check for App Updates", CheckNow);
                tools.Children.Add(checkAll);
                if (state.Finish.Count > 0)
                {
                    var finishWinget = toolButton("Finish Winget Updates (" + state.Finish.Count + ")", "Finish Winget Updates", FinishWinget);
                    next = next ?? (onUpdates && counts[UpdatesFilter] > 0 ? null : finishWinget);
                    tools.Children.Add(finishWinget);
                }

                if (counts[UpdatesFilter] > 0)
                {
                    var show = onUpdates ? install : toolButton("Show Updates (" + counts[UpdatesFilter] + ")", "Show Updates", ReviewPending);
                    next = next ?? show;
                    tools.Children.Add(show);
                }

                (next ?? checkAll).Tag = Look.Primary;
                tools.Children.Add(gear);
            };

            count.Margin = new Thickness(0, 4, 0, 0);
            var helpBox = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            helpBox.Children.Add(help);
            helpBox.Children.Add(count);
            var toolLine = new DockPanel();
            DockPanel.SetDock(tools, Dock.Right);
            toolLine.Children.Add(tools);
            toolLine.Children.Add(helpBox);

            var topStack = new StackPanel();
            topStack.Children.Add(chipLine);
            topStack.Children.Add(toolLine);
            var top = GameTile(topStack, new Thickness(14, 12, 14, 12));
            top.Margin = new Thickness(0, 0, 0, 14);

            // ---- the table tile
            var head = new Grid { Height = 34, Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0) };
            // tick, then five columns whose widths can be dragged, then Status takes what is left
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            for (var k = 0; k < 5; k++)
            {
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cols.Get(k)) });
            }

            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });

            var tickAll = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), ToolTip = "Tick or untick every app shown", Background = Tk.ControlBrush, BorderBrush = Tk.MutedBrush };
            tickAll.Click += delegate
            {
                bulk = true;
                foreach (var l in view.Cast<AppLine>().ToList())
                {
                    l.IsTicked = tickAll.IsChecked == true;
                }

                bulk = false;
                ticksChanged();
            };
            Grid.SetColumn(tickAll, 0);
            head.Children.Add(tickAll);
            for (var c = 1; c < titles.Length; c++)
            {
                var title = Ui.Text(titles[c]);
                title.FontWeight = FontWeights.SemiBold;
                title.FontSize = 12;
                title.Foreground = Tk.MutedBrush;
                title.VerticalAlignment = VerticalAlignment.Center;
                title.Margin = new Thickness(8, 0, 8, 0);
                title.Background = Brushes.Transparent; // the whole cell can be clicked to sort
                title.Cursor = System.Windows.Input.Cursors.Hand;
                title.ToolTip = "Click to sort. Click again to reverse.";
                var sortColumn = c;
                title.MouseLeftButtonUp += delegate
                {
                    if (appsSort == sortColumn)
                    {
                        appsSortDown = !appsSortDown;
                    }
                    else
                    {
                        appsSort = sortColumn;
                        appsSortDown = false;
                    }

                    apply();
                };
                sortTitles[c] = title;
                Grid.SetColumn(title, c);
                head.Children.Add(title);
                if (c <= 5)
                {
                    AddColumnHandle(head, cols, c, colFile);
                }
            }

            var table = new DockPanel();
            var headLine = new Border { BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = head };
            DockPanel.SetDock(headLine, Dock.Top);
            table.Children.Add(headLine);
            table.Children.Add(list);
            tableTile = GameTile(table, new Thickness(0, 0, 0, 4));
            tableHost.Children.Add(tableTile);

            // a click on a name opens the app; anywhere else on the row ticks it
            list.AddHandler(UIElement.MouseLeftButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler((s, e) =>
            {
                var at = e.OriginalSource as DependencyObject;
                var text = e.OriginalSource as TextBlock;
                while (at != null && !(at is ListBoxItem))
                {
                    if (at is ButtonBase)
                    {
                        return; // the tick box does this itself
                    }

                    at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
                }

                var line = at == null ? null : ((ListBoxItem)at).DataContext as AppLine;
                if (line == null)
                {
                    return;
                }

                if (text == null || !"open".Equals(text.Tag))
                {
                    line.IsTicked = !line.IsTicked;
                    return;
                }

                var game = api.Database.Games.Get(line.Id);
                if (game != null)
                {
                    list.Dispatcher.BeginInvoke(new Action(() => run("App: " + game.Name, () => OpenApp(game))));
                }
            }), true);

            // ---- the bar for ticked apps; it shows only while something is ticked
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(tickText);
            var none = new Button { Content = "Deselect All", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 20, 0), ToolTip = "Untick every app, also those a filter hides" };
            none.Click += delegate
            {
                bulk = true;
                lines.ForEach(l => l.IsTicked = false);
                tickAll.IsChecked = false;
                bulk = false;
                ticksChanged();
            };
            buttons.Children.Add(none);
            Func<List<Game>> tickedGames = () =>
                lines.Where(l => l.IsTicked).Select(l => api.Database.Games.Get(l.Id)).Where(g => g != null).ToList();
            Func<string, Func<List<Game>, Action>, bool, Button> act = (text, make, main) =>
            {
                var button = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
                if (main)
                {
                    button.Tag = Look.Primary;
                }

                button.Click += delegate
                {
                    var games = tickedGames();
                    if (games.Count > 0)
                    {
                        run(text, make(games));
                    }
                };
                buttons.Children.Add(button);
                return button;
            };
            var updateApp = act("Update", games => () => UpdateApps(games), false);
            act("Check for Updates", games => () => CheckSelected(games), false);
            var installer = act("Download Installer", games => () => DownloadFor(games), false);
            act("Create App Images", games => () => CreateArt(games), false);

            var moreMenu = new ContextMenu();
            Action<string, Func<List<Game>, Action>> moreItem = (text, make) =>
            {
                var entry = new MenuItem { Header = text };
                entry.Click += delegate
                {
                    var games = tickedGames();
                    if (games.Count > 0)
                    {
                        run(text, make(games));
                    }
                };
                moreMenu.Items.Add(entry);
            };
            moreItem("Undo Last Update...", games => () => UndoPortable(games));
            var undoItem = (MenuItem)moreMenu.Items[0];
            moreItem("Ignore Updates", games => () => ToggleIgnored(games));
            var ignoreItem = (MenuItem)moreMenu.Items[moreMenu.Items.Count - 1];
            moreItem("Edit Sources...", games => () => EditSourcesFor(games));
            moreItem("Set Installed File...", games => () => SetInstalledFiles(games));
            Look.Dress(moreMenu);
            var more = new Button { Content = "More \u25BE", Padding = new Thickness(14, 6, 14, 6) };
            more.Click += delegate
            {
                moreMenu.PlacementTarget = more;
                moreMenu.Placement = PlacementMode.Top;
                moreMenu.IsOpen = true;
            };
            buttons.Children.Add(more);
            forKind = ticked =>
            {
                var anyPortable = ticked.Any(l => l.Portable.Length > 0);
                updateApp.Visibility = anyPortable || ticked.Any(l => l.UpdateFound) ? Visibility.Visible : Visibility.Collapsed;
                installer.Visibility = ticked.All(l => l.Portable.Length > 0) ? Visibility.Collapsed : Visibility.Visible;
                ignoreItem.Header = ticked.Count > 0 && ticked.All(l => l.Ignored) ? "Stop Ignoring Updates" : "Ignore Updates";
                undoItem.Visibility = anyPortable ? Visibility.Visible : Visibility.Collapsed;
            };
            bottom = GameTile(buttons, new Thickness(14, 10, 14, 10));
            bottom.Margin = new Thickness(0, 14, 0, 0);

            var page = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            page.Children.Add(top);
            page.Children.Add(bottom);
            page.Children.Add(tableHost);
            apply();
            ticksChanged();
            return page;
        }

        /// <summary>Puts a list back where it was: the page is made anew after each tool that opens from it.</summary>
        private static void KeepScroll(ListBox list, Func<double> get, Action<double> set)
        {
            var ready = false;
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) =>
            {
                if (ready)
                {
                    set(e.VerticalOffset);
                }
            }));
            list.Unloaded += delegate { ready = false; };
            list.Loaded += delegate
            {
                list.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
                {
                    var scroller = FindScroller(list);
                    if (scroller != null)
                    {
                        scroller.ScrollToVerticalOffset(get());
                        list.UpdateLayout();
                    }

                    ready = true;
                }));
            };
        }

        private static ScrollViewer FindScroller(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var found = child as ScrollViewer ?? FindScroller(child);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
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

            if (apps.Count == 1)
            {
                OpenApp(games.First(g => g.Id == apps[0].Id)); // its window has the picker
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

            if (!Window("Sources - " + apps.Count + " apps",
                "winget:id, github:owner/name, page:address, file:address, choco:name, steam:number, self or manual.",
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
