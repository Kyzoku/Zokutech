using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>One of the small H / C / B marks in the Art Queue list.</summary>
    public class ArtChip
    {
        public Brush Fill { get; set; }
        public Brush Edge { get; set; }
        public Brush Text { get; set; }
    }

    /// <summary>A game in the Art Queue list.</summary>
    public class ArtRow : INotifyPropertyChanged
    {
        private bool ticked;

        public Game Game;
        public string Name { get; set; }
        public ArtChip H { get; set; }
        public ArtChip C { get; set; }
        public ArtChip B { get; set; }

        public bool Ticked
        {
            get { return ticked; }
            set
            {
                ticked = value;
                Raise("Ticked");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public void Raise(string name)
        {
            var handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(name));
            }
        }
    }

    /// <summary>
    /// The Art Queue: which games still need a header, cover or background you're happy with,
    /// and one window to set, build or approve them. Done marks live in ArtMarks.
    /// </summary>
    internal class ArtQueue
    {
        private enum ArtState
        {
            Missing,
            Unchecked,
            Done
        }

        private static readonly ImageKind[] AllKinds = { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
        private static readonly string[] ArtChoices = { "All Art", "Header", "Cover", "Background" };
        private static readonly string[] StatusChoices = { "Not Done (All)", "Missing", "Unchecked", "Done", "Everything" };
        private static readonly string[] SortChoices = { "Recently Added", "Name" };

        // the window remembers its filters while Playnite runs
        private static int lastArt = 1;
        private static int lastStatus;
        private static int lastSort;
        private static bool lastSkipApps = true;

        private readonly IPlayniteAPI api;
        private readonly MediaBorders borders;
        private readonly AppUpdates updates;

        private const string RowTemplate = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
    <DockPanel Margin=""2,3"">
        <CheckBox DockPanel.Dock=""Left"" IsChecked=""{Binding Ticked, Mode=TwoWay}"" VerticalAlignment=""Center"" Margin=""0,0,8,0""
                  BorderBrush=""#90FFFFFF"" Background=""{Binding Tag, RelativeSource={RelativeSource AncestorType=ListBox}}""/>
        <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" Margin=""8,0,0,0"">
            <Border Width=""20"" Height=""18"" CornerRadius=""4"" Margin=""4,0,0,0"" BorderThickness=""1"" Background=""{Binding H.Fill}"" BorderBrush=""{Binding H.Edge}"">
                <TextBlock Text=""H"" FontSize=""11"" FontWeight=""Bold"" Foreground=""{Binding H.Text}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <Border Width=""20"" Height=""18"" CornerRadius=""4"" Margin=""4,0,0,0"" BorderThickness=""1"" Background=""{Binding C.Fill}"" BorderBrush=""{Binding C.Edge}"">
                <TextBlock Text=""C"" FontSize=""11"" FontWeight=""Bold"" Foreground=""{Binding C.Text}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <Border Width=""20"" Height=""18"" CornerRadius=""4"" Margin=""4,0,0,0"" BorderThickness=""1"" Background=""{Binding B.Fill}"" BorderBrush=""{Binding B.Edge}"">
                <TextBlock Text=""B"" FontSize=""11"" FontWeight=""Bold"" Foreground=""{Binding B.Text}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
        </StackPanel>
        <TextBlock Text=""{Binding Name}"" Foreground=""{DynamicResource TextBrush}"" TextTrimming=""CharacterEllipsis"" VerticalAlignment=""Center""/>
    </DockPanel>
</DataTemplate>";

        private static readonly ArtChip DoneChip = Chip("#43A047", "#43A047", "#FFFFFF");
        private static readonly ArtChip UncheckedChip = Chip("#B7791F", "#B7791F", "#FFFFFF");
        // the outline of the list's tick boxes (also used on the Apps screen)
        internal static readonly Brush BoxEdge = Frozen(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF));

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static readonly ArtChip MissingChip = Chip("#00000000", "#888D99", "#A9ADB6");

        public ArtQueue(IPlayniteAPI api, MediaBorders borders, AppUpdates updates)
        {
            this.api = api;
            this.borders = borders;
            this.updates = updates;
        }

        /// <summary>How many games (apps left out) have each picture type marked done: header, cover, background, then the game count.</summary>
        public int[] Counts()
        {
            var games = api.Database.Games.Where(g => !AppUpdates.IsApp(g)).ToList();
            return new[]
            {
                games.Count(g => ArtMarks.IsDone(g.Id, ImageKind.Icon)),
                games.Count(g => ArtMarks.IsDone(g.Id, ImageKind.Cover)),
                games.Count(g => ArtMarks.IsDone(g.Id, ImageKind.Background)),
                games.Count
            };
        }

        /// <summary>The Art page in the Toolkit window: a card per picture type, then the Art Queue button.</summary>
        public UIElement ArtView(Action<ToolEntry> pick, ToolEntry queue)
        {
            var games = api.Database.Games.Where(g => !AppUpdates.IsApp(g)).ToList();
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            var heading = Text("Images");
            heading.Visibility = Visibility.Collapsed; // the window header shows the page name
            heading.FontSize = 20;
            heading.FontWeight = FontWeights.Bold;
            heading.Margin = new Thickness(0, 0, 0, 4);
            panel.Children.Add(heading);
            var intro = Text("How many games have images you've marked done. Apps are left out; they have their own image tool.");
            intro.Opacity = 0.75;
            intro.TextWrapping = TextWrapping.Wrap;
            intro.Margin = new Thickness(0, 0, 0, 14);
            panel.Children.Add(intro);

            var cards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
            foreach (var kind in AllKinds)
            {
                var done = games.Count(g => ArtMarks.IsDone(g.Id, kind));
                var missing = games.Count(g => !ArtMarks.IsDone(g.Id, kind) && string.IsNullOrEmpty(Value(g, kind)));
                var unchecked_ = games.Count - done - missing;
                var inside = new StackPanel();
                var name = Text(Word(kind) + "s");
                name.FontWeight = FontWeights.Bold;
                var big = Text(done.ToString("N0"));
                big.FontSize = 26;
                big.FontWeight = FontWeights.Bold;
                big.Foreground = DoneChip.Fill;
                big.Margin = new Thickness(0, 4, 0, 0);
                var of = Text("of " + games.Count.ToString("N0") + " done (" + (games.Count == 0 ? 0 : done * 100 / games.Count) + "%)");
                of.Opacity = 0.8;
                var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = Math.Max(1, games.Count), Value = done, Margin = new Thickness(0, 8, 0, 8), Foreground = DoneChip.Fill };
                var rest = new StackPanel { Orientation = Orientation.Horizontal };
                rest.Children.Add(Legend(UncheckedChip, unchecked_.ToString("N0") + " unchecked"));
                rest.Children.Add(Legend(MissingChip, missing.ToString("N0") + " missing"));
                inside.Children.Add(name);
                inside.Children.Add(big);
                inside.Children.Add(of);
                inside.Children.Add(bar);
                inside.Children.Add(rest);
                var card = Card(inside);
                card.Margin = new Thickness(0, 0, 10, 0);
                cards.Children.Add(card);
            }

            panel.Children.Add(cards);

            var row = new DockPanel { Margin = new Thickness(0, 20, 0, 6) };
            var open = new Button { Content = queue.Name, Width = 250, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            open.Click += delegate { pick(queue); };
            DockPanel.SetDock(open, Dock.Left);
            var help = Text(queue.Help);
            help.TextWrapping = TextWrapping.Wrap;
            help.Opacity = 0.8;
            row.Children.Add(open);
            row.Children.Add(help);
            panel.Children.Add(row);
            var tip = Text("Tip: right-click games → Playnite Toolkit → Image Tools → Mark Images Done approves the images they have without opening the queue. Saving images through Set Image, the builder, Get Images or Copy Images marks it done by itself.");
            tip.TextWrapping = TextWrapping.Wrap;
            tip.Opacity = 0.65;
            tip.FontSize = 12;
            tip.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(tip);
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
        }

        private static ArtChip Chip(string fill, string edge, string text)
        {
            Func<string, Brush> brush = hex =>
            {
                var made = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                made.Freeze();
                return made;
            };
            return new ArtChip { Fill = brush(fill), Edge = brush(edge), Text = brush(text) };
        }

        private static string Value(Game game, ImageKind kind)
        {
            return kind == ImageKind.Icon ? game.Icon : (kind == ImageKind.Cover ? game.CoverImage : game.BackgroundImage);
        }

        private static ArtState State(Game game, ImageKind kind)
        {
            if (ArtMarks.IsDone(game.Id, kind))
            {
                return ArtState.Done;
            }

            return string.IsNullOrEmpty(Value(game, kind)) ? ArtState.Missing : ArtState.Unchecked;
        }

        private static ArtChip ChipFor(ArtState state)
        {
            return state == ArtState.Done ? DoneChip : (state == ArtState.Unchecked ? UncheckedChip : MissingChip);
        }

        private static void Fill(ArtRow row)
        {
            row.Name = row.Game.Name ?? string.Empty;
            row.H = ChipFor(State(row.Game, ImageKind.Icon));
            row.C = ChipFor(State(row.Game, ImageKind.Cover));
            row.B = ChipFor(State(row.Game, ImageKind.Background));
            row.Raise("Name");
            row.Raise("H");
            row.Raise("C");
            row.Raise("B");
        }

        private static string Word(ImageKind kind)
        {
            return kind == ImageKind.Icon ? "Header" : kind.ToString();
        }

        // ------------------------------------------------------------ right-click items

        /// <summary>Marks every picture the selected games have as done.</summary>
        public void MarkDone(List<Game> games)
        {
            var count = 0;
            foreach (var kind in AllKinds)
            {
                var have = games.Where(g => !string.IsNullOrEmpty(Value(g, kind))).Select(g => g.Id).ToList();
                ArtMarks.SetMany(have, new[] { kind }, true);
                count += have.Count;
            }

            Util.Log("Art Queue: marked " + count + " pictures done on " + games.Count + " games");
            Toast.Show(api, count == 0
                ? "None of the selected games has any images to mark."
                : count + " picture" + (count == 1 ? string.Empty : "s") + " marked done. Missing images stay in the queue.");
        }

        public void MarkNotDone(List<Game> games)
        {
            ArtMarks.SetMany(games.Select(g => g.Id), AllKinds, false);
            Util.Log("Art Queue: cleared done marks on " + games.Count + " games");
            Toast.Show(api, "Images marked not done on " + games.Count + " game" + (games.Count == 1 ? string.Empty : "s") + ".");
        }

        // ------------------------------------------------------------ the window

        private class Slot
        {
            public ImageKind Kind;
            public double Width;
            public double Height;
            public TextBlock Status;
            public Image Picture;
            public FrameworkElement Empty;
            public Button Mark;
            public Button SetButton;
            public Button BuildButton;
        }

        public void Show()
        {
            Show(null);
        }

        public void Show(Game first)
        {
            var rows = api.Database.Games.Select(g => new ArtRow { Game = g }).ToList();
            foreach (var r in rows)
            {
                Fill(r);
            }

            var shown = new List<ArtRow>();
            ArtRow current = null;
            var loading = true;

            // ---- top: report
            var stats = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            var statTexts = new TextBlock[3];
            var statBars = new ProgressBar[3];
            for (var i = 0; i < 3; i++)
            {
                stats.ColumnDefinitions.Add(new ColumnDefinition());
                var cell = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 14, 0, i == 2 ? 0 : 14, 0) };
                statTexts[i] = Text(string.Empty);
                statBars[i] = new ProgressBar { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Foreground = DoneChip.Fill };
                cell.Children.Add(statTexts[i]);
                cell.Children.Add(statBars[i]);
                Grid.SetColumn(cell, i);
                stats.Children.Add(cell);
            }

            // ---- filters
            var artBox = Combo(ArtChoices, lastArt);
            var statusBox = Combo(StatusChoices, lastStatus);
            var sortBox = Combo(SortChoices, lastSort);
            var search = new TextBox { Width = 180, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            var skipApps = new CheckBox { Content = "Skip Apps", IsChecked = lastSkipApps, VerticalAlignment = VerticalAlignment.Center };
            skipApps.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            filters.Children.Add(FilterLabel("Art"));
            filters.Children.Add(artBox);
            filters.Children.Add(FilterLabel("Status"));
            filters.Children.Add(statusBox);
            filters.Children.Add(FilterLabel("Sort"));
            filters.Children.Add(sortBox);
            filters.Children.Add(FilterLabel("Search"));
            filters.Children.Add(search);
            filters.Children.Add(skipApps);

            // ---- left: the list
            var list = new ListBox { HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            list.SetValue(ItemsControl.ItemTemplateProperty, XamlReader.Parse(RowTemplate));
            // tick boxes like the Apps screen's: the search box's fill and a light outline
            // (the row template's boxes read the fill from the list's Tag)
            list.SetBinding(FrameworkElement.TagProperty, new System.Windows.Data.Binding("Background") { Source = search });
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            VirtualizingStackPanel.SetIsVirtualizing(list, true);
            VirtualizingStackPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            var countText = Text(string.Empty);
            countText.FontWeight = FontWeights.Bold;
            var selectAll = new Button { Content = "Select All", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
            var deselectAll = new Button { Content = "Deselect All", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
            var markTicked = new Button { Content = "Mark Ticked Done (0)", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = false };
            var listTop = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(deselectAll, Dock.Right);
            DockPanel.SetDock(selectAll, Dock.Right);
            listTop.Children.Add(deselectAll);
            listTop.Children.Add(selectAll);
            listTop.Children.Add(countText);
            var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            legend.Children.Add(Legend(DoneChip, "Done"));
            legend.Children.Add(Legend(UncheckedChip, "Has Art, Unchecked"));
            legend.Children.Add(Legend(MissingChip, "Missing"));
            var left = new DockPanel();
            DockPanel.SetDock(listTop, Dock.Top);
            DockPanel.SetDock(legend, Dock.Bottom);
            DockPanel.SetDock(markTicked, Dock.Bottom);
            left.Children.Add(listTop);
            left.Children.Add(legend);
            left.Children.Add(markTicked);
            left.Children.Add(list);

            // ---- right: the chosen game
            var title = Text(string.Empty);
            title.FontSize = 18;
            title.FontWeight = FontWeights.Bold;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.Margin = new Thickness(0, 0, 0, 12);
            Action<Slot, bool> setImage = null; // filled in below
            Action<Slot> markOne = null;
            var header = MakeSlot(ImageKind.Icon, 314, 147, 13, true, s => setImage(s, false), s => setImage(s, true), s => markOne(s));
            var cover = MakeSlot(ImageKind.Cover, 175, 262, 0, true, s => setImage(s, false), s => setImage(s, true), s => markOne(s));
            var background = MakeSlot(ImageKind.Background, 511, 165, 0, false, s => setImage(s, false), null, s => markOne(s));
            var slots = new[] { header.Item1, cover.Item1, background.Item1 };
            var topSlots = new WrapPanel();
            header.Item2.Margin = new Thickness(0, 0, 22, 12);
            topSlots.Children.Add(header.Item2);
            topSlots.Children.Add(cover.Item2);
            background.Item2.Margin = new Thickness(0, 4, 0, 0);

            var previous = new Button { Content = "◀ Previous", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
            var skip = new Button { Content = "Skip ▶", Padding = new Thickness(12, 5, 12, 5) };
            var approve = new Button { Content = "Mark Shown Images Done and Next", Padding = new Thickness(14, 5, 14, 5), FontWeight = FontWeights.Bold };
            approve.ToolTip = "Marks the header, cover and background this game has as done, then shows the next game. Missing images stay in the queue.";
            var nav = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
            DockPanel.SetDock(approve, Dock.Right);
            nav.Children.Add(approve);
            var navLeft = new StackPanel { Orientation = Orientation.Horizontal };
            navLeft.Children.Add(previous);
            navLeft.Children.Add(skip);
            nav.Children.Add(navLeft);

            var appBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
            var appArt = new Button { Content = "Create App Images...", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(appArt, Dock.Right);
            var appNote = Text("This is an app. Its header, cover and background are made together by Create App Images.");
            appNote.TextWrapping = TextWrapping.Wrap;
            appNote.Opacity = 0.8;
            appBar.Children.Add(appArt);
            appBar.Children.Add(appNote);
            var rightStack = new StackPanel();
            rightStack.Children.Add(title);
            rightStack.Children.Add(appBar);
            rightStack.Children.Add(topSlots);
            rightStack.Children.Add(background.Item2);
            var nothing = Text("Nothing left here. Change the filters above to see more.");
            nothing.Opacity = 0.7;
            nothing.Visibility = Visibility.Collapsed;
            var rightScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = rightStack };
            var right = new DockPanel();
            DockPanel.SetDock(nav, Dock.Bottom);
            DockPanel.SetDock(nothing, Dock.Top);
            right.Children.Add(nav);
            right.Children.Add(nothing);
            right.Children.Add(rightScroll);

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340), MinWidth = 240 });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var leftCard = Card(left);
            var rightCard = Card(right);
            var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(rightCard, 2);
            columns.Children.Add(leftCard);
            columns.Children.Add(splitter);
            columns.Children.Add(rightCard);

            var root = new DockPanel { Margin = new Thickness(16) };
            var statsCard = Card(stats);
            statsCard.Margin = new Thickness(0, 0, 0, 12);
            stats.Margin = new Thickness(0);
            filters.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(statsCard, Dock.Top);
            DockPanel.SetDock(filters, Dock.Top);
            root.Children.Add(statsCard);
            root.Children.Add(filters);
            root.Children.Add(columns);

            // ---- behaviour
            Func<List<ImageKind>> kinds = () => artBox.SelectedIndex <= 0
                ? AllKinds.ToList()
                : new List<ImageKind> { AllKinds[artBox.SelectedIndex - 1] };

            Func<ArtRow, bool> inScope = r => skipApps.IsChecked != true || !AppUpdates.IsApp(r.Game);

            Func<ArtRow, bool> matches = r =>
            {
                if (!inScope(r))
                {
                    return false;
                }

                var words = search.Text.Trim();
                if (words.Length > 0 && r.Name.IndexOf(words, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }

                var states = kinds().Select(k => State(r.Game, k)).ToList();
                switch (statusBox.SelectedIndex)
                {
                    case 0:
                        return states.Any(s => s != ArtState.Done);
                    case 1:
                        return states.Any(s => s == ArtState.Missing);
                    case 2:
                        return states.Any(s => s == ArtState.Unchecked);
                    case 3:
                        return states.All(s => s == ArtState.Done);
                    default:
                        return true;
                }
            };

            Action updateStats = () =>
            {
                var scope = rows.Where(inScope).ToList();
                for (var i = 0; i < 3; i++)
                {
                    var kind = AllKinds[i];
                    var done = scope.Count(r => ArtMarks.IsDone(r.Game.Id, kind));
                    statTexts[i].Text = Word(kind) + "s: " + done.ToString("N0") + " of " + scope.Count.ToString("N0") + " done";
                    statBars[i].Maximum = Math.Max(1, scope.Count);
                    statBars[i].Value = done;
                }
            };

            Action updateTicked = () =>
            {
                var on = shown.Count(r => r.Ticked);
                markTicked.Content = (statusBox.SelectedIndex == 3 ? "Mark Ticked Not Done (" : "Mark Ticked Done (") + on + ")";
                markTicked.IsEnabled = on > 0;
            };

            Action showGame = () =>
            {
                var has = current != null;
                rightScroll.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
                nothing.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
                approve.IsEnabled = has;
                var at = has ? shown.IndexOf(current) : -1;
                previous.IsEnabled = at > 0;
                skip.IsEnabled = has && at < shown.Count - 1;
                if (!has)
                {
                    return;
                }

                title.Text = current.Name;
                var isApp = AppUpdates.IsApp(current.Game);
                appBar.Visibility = isApp ? Visibility.Visible : Visibility.Collapsed;
                foreach (var slot in slots)
                {
                    ShowSlot(slot, current.Game);
                    slot.SetButton.Visibility = isApp ? Visibility.Collapsed : Visibility.Visible;
                    if (slot.BuildButton != null)
                    {
                        slot.BuildButton.Visibility = isApp ? Visibility.Collapsed : Visibility.Visible;
                    }
                }
            };

            Action<Guid?, int> refilter = (keep, fallback) =>
            {
                foreach (var r in shown)
                {
                    r.PropertyChanged -= TickedChanged;
                }

                var picked = rows.Where(matches);
                picked = sortBox.SelectedIndex == 1
                    ? picked.OrderBy(r => r.Game.SortingName ?? r.Name, StringComparer.CurrentCultureIgnoreCase)
                    : picked.OrderByDescending(r => r.Game.Added ?? DateTime.MinValue);
                shown = picked.ToList();
                foreach (var r in shown)
                {
                    r.Ticked = false;
                    r.PropertyChanged += TickedChanged;
                }

                list.ItemsSource = shown;
                countText.Text = shown.Count.ToString("N0") + " game" + (shown.Count == 1 ? string.Empty : "s") + " in this list";
                ArtRow pick = null;
                if (keep.HasValue)
                {
                    pick = shown.FirstOrDefault(r => r.Game.Id == keep.Value);
                }

                if (pick == null && shown.Count > 0)
                {
                    pick = shown[Math.Max(0, Math.Min(fallback, shown.Count - 1))];
                }

                list.SelectedItem = pick;
                if (pick != null)
                {
                    list.ScrollIntoView(pick);
                }

                current = pick;
                updateTicked();
                updateStats();
                showGame();
            };

            tickedChanged = updateTicked;

            Action reload = () =>
            {
                if (current == null)
                {
                    return;
                }

                var fresh = api.Database.Games.Get(current.Game.Id);
                if (fresh != null)
                {
                    current.Game = fresh;
                }

                Fill(current);
                updateStats();
                showGame();
            };

            setImage = (slot, build) =>
            {
                if (current == null)
                {
                    return;
                }

                Util.Log("Art Queue: " + (build ? "Build " : "Set Image ") + Word(slot.Kind) + " for " + current.Name);
                borders.SetImage(api.Database.Games.Get(current.Game.Id) ?? current.Game, slot.Kind, build);
                reload();
            };

            appArt.Click += delegate
            {
                if (current == null)
                {
                    return;
                }

                Util.Log("Art Queue: Create Artwork for " + current.Name);
                updates.CreateArt(new List<Game> { api.Database.Games.Get(current.Game.Id) ?? current.Game });
                reload();
            };

            markOne = slot =>
            {
                if (current == null)
                {
                    return;
                }

                var done = State(current.Game, slot.Kind) == ArtState.Done;
                ArtMarks.Set(current.Game.Id, slot.Kind, !done);
                Fill(current);
                updateStats();
                showGame();
            };

            Action<int> go = step =>
            {
                var at = shown.IndexOf(current) + step;
                if (at >= 0 && at < shown.Count)
                {
                    list.SelectedItem = shown[at];
                    list.ScrollIntoView(shown[at]);
                }
            };
            previous.Click += delegate { go(-1); };
            skip.Click += delegate { go(1); };

            approve.Click += delegate
            {
                if (current == null)
                {
                    return;
                }

                var at = shown.IndexOf(current);
                var have = AllKinds.Where(k => !string.IsNullOrEmpty(Value(current.Game, k))).ToList();
                ArtMarks.SetMany(new[] { current.Game.Id }, have, true);
                Util.Log("Art Queue: marked shown art done for " + current.Name);
                Fill(current);
                if (matches(current))
                {
                    // still in the list (something is missing): move past it
                    refilter(current.Game.Id, at);
                    go(1);
                }
                else
                {
                    refilter(null, at);
                }
            };

            markTicked.Click += delegate
            {
                var ticked = shown.Where(r => r.Ticked).ToList();
                var count = 0;
                if (statusBox.SelectedIndex == 3)
                {
                    // the Done list: take the marks off again
                    ArtMarks.SetMany(ticked.Select(r => r.Game.Id), kinds(), false);
                    foreach (var r in ticked)
                    {
                        Fill(r);
                    }

                    Util.Log("Art Queue: marked " + ticked.Count + " ticked games not done");
                    refilter(null, current == null ? 0 : shown.IndexOf(current));
                    Toast.Show(api, ticked.Count + " game" + (ticked.Count == 1 ? string.Empty : "s") + " marked not done.");
                    return;
                }

                foreach (var kind in kinds())
                {
                    var have = ticked.Where(r => !string.IsNullOrEmpty(Value(r.Game, kind))).Select(r => r.Game.Id).ToList();
                    ArtMarks.SetMany(have, new[] { kind }, true);
                    count += have.Count;
                }

                foreach (var r in ticked)
                {
                    Fill(r);
                }

                Util.Log("Art Queue: marked " + count + " pictures done on " + ticked.Count + " ticked games");
                var at = current == null ? 0 : shown.IndexOf(current);
                refilter(current == null ? (Guid?)null : current.Game.Id, at);
                Toast.Show(api, count + " picture" + (count == 1 ? string.Empty : "s") + " marked done. Missing images stay in the queue.");
            };

            selectAll.Click += delegate
            {
                foreach (var r in shown)
                {
                    r.Ticked = true;
                }
            };
            deselectAll.Click += delegate
            {
                foreach (var r in shown)
                {
                    r.Ticked = false;
                }
            };

            list.SelectionChanged += delegate
            {
                if (loading)
                {
                    return;
                }

                var chosen = list.SelectedItem as ArtRow;
                if (chosen != null && chosen != current)
                {
                    current = chosen;
                    showGame();
                }
            };

            Action changed = () =>
            {
                if (loading)
                {
                    return;
                }

                lastArt = artBox.SelectedIndex;
                lastStatus = statusBox.SelectedIndex;
                lastSort = sortBox.SelectedIndex;
                lastSkipApps = skipApps.IsChecked == true;
                refilter(current == null ? (Guid?)null : current.Game.Id, 0);
            };
            artBox.SelectionChanged += delegate { changed(); };
            statusBox.SelectionChanged += delegate { changed(); };
            sortBox.SelectionChanged += delegate { changed(); };
            skipApps.Click += delegate { changed(); };
            var typing = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            typing.Tick += delegate
            {
                typing.Stop();
                changed();
            };
            search.TextChanged += delegate
            {
                typing.Stop();
                typing.Start();
            };

            // ---- show it
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true, ShowCloseButton = true });
            Look.Apply(window);
            window.Title = "Image Queue";
            window.Content = root;
            window.ResizeMode = ResizeMode.CanResize;
            window.MinWidth = 900;
            window.MinHeight = 600;
            window.Width = 1200;
            window.Height = 880;
            WindowSize.Keep(window, "art-queue");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.Loaded += delegate
            {
                loading = false;
                refilter(first == null ? (Guid?)null : first.Id, 0);
            };
            window.Closing += delegate
            {
                typing.Stop();
            };
            window.ShowDialog();
            tickedChanged = null;
        }

        // the list's tick boxes report here; set while the window is open
        private Action tickedChanged;

        private void TickedChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "Ticked" && tickedChanged != null)
            {
                tickedChanged();
            }
        }

        // ------------------------------------------------------------ pieces

        private Tuple<Slot, FrameworkElement> MakeSlot(ImageKind kind, double width, double height, double radius, bool canBuild,
            Action<Slot> set, Action<Slot> build, Action<Slot> mark)
        {
            var slot = new Slot { Kind = kind, Width = width, Height = height };
            var name = Text(Word(kind));
            name.FontWeight = FontWeights.Bold;
            slot.Status = Text(string.Empty);
            slot.Status.Opacity = 0.7;
            slot.Status.Margin = new Thickness(8, 0, 0, 0);
            var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            labelRow.Children.Add(name);
            labelRow.Children.Add(slot.Status);

            var dashed = new System.Windows.Shapes.Rectangle
            {
                Stroke = new SolidColorBrush(Color.FromRgb(0x66, 0x6B, 0x77)),
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                RadiusX = radius,
                RadiusY = radius
            };
            var emptyText = Text("No " + Word(kind));
            emptyText.Opacity = 0.6;
            emptyText.HorizontalAlignment = HorizontalAlignment.Center;
            emptyText.VerticalAlignment = VerticalAlignment.Center;
            var empty = new Grid();
            empty.Children.Add(dashed);
            empty.Children.Add(emptyText);
            slot.Empty = empty;
            slot.Picture = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(slot.Picture, BitmapScalingMode.HighQuality);
            var frame = new Grid { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
            frame.Children.Add(empty);
            frame.Children.Add(slot.Picture);

            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), MaxWidth = Math.Max(width, 200), HorizontalAlignment = HorizontalAlignment.Left };
            var setButton = new Button { Content = "Set Image...", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 6) };
            setButton.Click += delegate { set(slot); };
            slot.SetButton = setButton;
            buttons.Children.Add(setButton);
            if (canBuild && build != null)
            {
                var buildButton = new Button { Content = "Build...", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 6) };
                buildButton.Click += delegate { build(slot); };
                slot.BuildButton = buildButton;
                buttons.Children.Add(buildButton);
            }

            slot.Mark = new Button { Content = "Mark Done", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 6) };
            slot.Mark.Click += delegate { mark(slot); };
            buttons.Children.Add(slot.Mark);

            var stack = new StackPanel();
            stack.Children.Add(labelRow);
            stack.Children.Add(frame);
            stack.Children.Add(buttons);
            return Tuple.Create(slot, (FrameworkElement)stack);
        }

        private void ShowSlot(Slot slot, Game game)
        {
            var state = State(game, slot.Kind);
            var value = Value(game, slot.Kind);
            BitmapImage picture = null;
            if (!string.IsNullOrEmpty(value))
            {
                try
                {
                    Uri uri;
                    if (Util.IsUrl(value))
                    {
                        uri = new Uri(value);
                    }
                    else
                    {
                        var path = System.IO.Path.IsPathRooted(value) ? value : api.Database.GetFullFilePath(value);
                        uri = System.IO.File.Exists(path) ? new Uri(path) : null;
                    }

                    if (uri != null)
                    {
                        picture = new BitmapImage();
                        picture.BeginInit();
                        picture.UriSource = uri;
                        picture.CacheOption = BitmapCacheOption.OnLoad;
                        picture.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                        picture.DecodePixelWidth = (int)(slot.Width * 2);
                        picture.EndInit();
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Art Queue: couldn't show the " + Word(slot.Kind) + " of " + game.Name + ": " + ex.Message);
                    picture = null;
                }
            }

            slot.Picture.Source = picture;
            slot.Empty.Visibility = picture == null ? Visibility.Visible : Visibility.Collapsed;

            var status = state == ArtState.Done ? "Done" : (state == ArtState.Unchecked ? "Unchecked" : "Missing");
            var size = FileSize(value);
            slot.Status.Text = size == null ? status : status + " · " + size;
            slot.Mark.Content = state == ArtState.Done ? "Mark Not Done" : "Mark Done";
            slot.Mark.IsEnabled = state != ArtState.Missing;
        }

        /// <summary>"1920 x 620" for a picture file, read from its header only.</summary>
        private string FileSize(string value)
        {
            if (string.IsNullOrEmpty(value) || Util.IsUrl(value))
            {
                return null;
            }

            try
            {
                var path = System.IO.Path.IsPathRooted(value) ? value : api.Database.GetFullFilePath(value);
                if (!System.IO.File.Exists(path))
                {
                    return null;
                }

                using (var stream = System.IO.File.OpenRead(path))
                {
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
                    return frame.PixelWidth + " x " + frame.PixelHeight;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static TextBlock Text(string text)
        {
            var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return block;
        }

        private static TextBlock FilterLabel(string text)
        {
            var block = Text(text);
            block.Margin = new Thickness(0, 0, 6, 0);
            return block;
        }

        private static ComboBox Combo(string[] items, int selected)
        {
            var box = new ComboBox { MinWidth = 120, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (var item in items)
            {
                box.Items.Add(item);
            }

            box.SelectedIndex = Math.Max(0, Math.Min(selected, items.Length - 1));
            return box;
        }

        private static FrameworkElement Legend(ArtChip chip, string text)
        {
            var mark = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                Background = chip.Fill,
                BorderBrush = chip.Edge,
                Margin = new Thickness(0, 0, 5, 0)
            };
            var label = Text(text);
            label.FontSize = 12;
            label.Opacity = 0.8;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
            row.Children.Add(mark);
            row.Children.Add(label);
            return row;
        }

        private static Border Card(UIElement child)
        {
            return new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Child = child
            };
        }
    }
}
