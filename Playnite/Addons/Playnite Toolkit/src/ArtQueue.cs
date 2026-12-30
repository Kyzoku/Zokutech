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
            NeedsWork,
            Done
        }

        private static readonly ImageKind[] AllKinds = { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
        private static readonly string[] ArtChoices = { "All Images", "Header", "Cover", "Background" };
        private static readonly string[] StatusChoices = { "Not Done (All)", "Missing", "Unchecked", "Needs Work", "Done", "Everything" };
        private static readonly string[] SortChoices = { "Recently Added", "Name" };

        // the window remembers its filters while Playnite runs
        private static int lastArt; // All Images, so Not Done means any of the three
        private static int lastStatus;
        private static int lastSort = 1; // by Name
        private static bool lastShowApps; // apps stay out of the queue until switched on

        private readonly IPlayniteAPI api;
        private readonly MediaBorders borders;
        private readonly AppUpdates updates;

        private const string RowTemplate = @"
<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
    <DockPanel Margin=""2,3"">
        <CheckBox DockPanel.Dock=""Left"" IsChecked=""{Binding Ticked, Mode=TwoWay}"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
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
        <TextBlock Text=""{Binding Name}"" ToolTip=""{Binding Name}"" Foreground=""{DynamicResource TextBrush}"" TextTrimming=""CharacterEllipsis"" VerticalAlignment=""Center""/>
    </DockPanel>
</DataTemplate>";

        private static readonly ArtChip DoneChip = Chip("#96CD78", "#96CD78", "#15220E");
        private static readonly ArtChip UncheckedChip = Chip("#BE96EB", "#BE96EB", "#180E22");
        // the outline of the list's tick boxes (also used on the Apps screen)
        internal static readonly Brush BoxEdge = Frozen(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF));

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static readonly ArtChip NeedsWorkChip = Chip("#F89B68", "#F89B68", "#26140A");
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
            var games = api.Database.Games.ToList(); // apps too: their images are marked done as well
            return new[]
            {
                games.Count(g => ArtMarks.IsDone(g.Id, ImageKind.Icon)),
                games.Count(g => ArtMarks.IsDone(g.Id, ImageKind.Cover)),
                games.Count(g => ArtMarks.IsDone(g.Id, ImageKind.Background)),
                games.Count
            };
        }

        /// <summary>The Images page in the Toolkit window: a card per picture type, then Get Images for All Missing and the Image Queue.</summary>
        public UIElement ArtView(Action<ToolEntry> pick, ToolEntry queue, ToolEntry[] extras)
        {
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Action rebuild = null;
            rebuild = () => { scroll.Content = ImagesPanel(pick, queue, extras, rebuild); };
            rebuild();
            return scroll;
        }

        private UIElement ImagesPanel(Action<ToolEntry> pick, ToolEntry queue, ToolEntry[] extras, Action rebuild)
        {
            var games = api.Database.Games.ToList();
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            var heading = Text("Images");
            heading.Visibility = Visibility.Collapsed; // the window header shows the page name
            heading.FontSize = 20;
            heading.FontWeight = FontWeights.Bold;
            heading.Margin = new Thickness(0, 0, 0, 4);
            panel.Children.Add(heading);
            heading.Margin = new Thickness(0, 0, 0, 14);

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
                var of = Text("of " + games.Count.ToString("N0") + " Done (" + (games.Count == 0 ? 0 : done * 100 / games.Count) + "%)");
                of.Opacity = 0.8;
                var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = Math.Max(1, games.Count), Value = done, Margin = new Thickness(0, 8, 0, 8), Foreground = DoneChip.Fill };
                var rest = new StackPanel { Orientation = Orientation.Horizontal };
                rest.Children.Add(Legend(UncheckedChip, unchecked_.ToString("N0") + " Unchecked"));
                rest.Children.Add(Legend(MissingChip, missing.ToString("N0") + " Missing"));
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

            panel.Children.Add(JobStrip(pick, queue, extras, rebuild));
            panel.Children.Add(AppImageStrip(pick, rebuild));
            var webp = borders.WebpTile(pick, rebuild) as FrameworkElement;
            webp.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(webp);
            return panel;
        }

        // ------------------------------------------------------------ Get Images for All Missing

        private void RunSafely(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Util.Log("ERROR: " + ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? string.Empty).Split('\n').FirstOrDefault());
                Dlg.Say(api, "Something Went Wrong", ex.Message);
            }
        }

        private static StackPanel Field(string label, FrameworkElement control, HorizontalAlignment align)
        {
            var holder = new StackPanel();
            var small = Text(label);
            small.FontSize = 12;
            small.Foreground = Tk.MutedBrush; // was Opacity = 0.7;
            small.Margin = new Thickness(0, 0, 0, 4);
            small.HorizontalAlignment = align;
            control.HorizontalAlignment = align;
            holder.Children.Add(small);
            holder.Children.Add(control);
            return holder;
        }

        private UIElement JobStrip(Action<ToolEntry> pick, ToolEntry queue, ToolEntry[] extras, Action rebuild)
        {
            var status = borders.JobStatusNow();
            var inside = new StackPanel();
            var title = Text("Find Images");
            title.FontSize = 15;
            title.FontWeight = FontWeights.Bold;
            inside.Children.Add(title);
            var note = Text("Find and review images a batch at a time.");
            note.Foreground = Tk.MutedBrush; // was Opacity = 0.7;
            note.FontSize = 12;
            note.Margin = new Thickness(0, 2, 0, 0);
            inside.Children.Add(note);

            var filterLabels = new List<string>();
            for (var i = 0; i < MediaBorders.JobFilters.Length; i++)
            {
                filterLabels.Add(MediaBorders.JobFilters[i] + " (" + status.Counts[i].ToString("N0") + ")");
            }

            var filterBar = Ui.Segmented(filterLabels, status.Filter, index =>
            {
                borders.SetJobFilter(index);
                inside.Dispatcher.BeginInvoke(rebuild);
            });
            var typeBar = Ui.Segmented(MediaBorders.JobTypes, status.Type, index =>
            {
                borders.SetJobType(index);
                inside.Dispatcher.BeginInvoke(rebuild);
            });
            var sizeLabels = MediaBorders.JobSizes.Select(count => count.ToString()).ToList();
            var sizeBar = Ui.Segmented(sizeLabels, Array.IndexOf(MediaBorders.JobSizes, status.Size), index =>
            {
                borders.SetJobSize(MediaBorders.JobSizes[index]);
                inside.Dispatcher.BeginInvoke(rebuild);
            });
            // the three switches sit together on the left and wrap if the window is narrow
            var pickers = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var whichField = Field("Which Games", filterBar, HorizontalAlignment.Left);
            var typeField = Field("Image Type", typeBar, HorizontalAlignment.Left);
            var sizeField = Field("Games per Batch", sizeBar, HorizontalAlignment.Left);
            whichField.Margin = new Thickness(0, 0, 28, 8);
            typeField.Margin = new Thickness(0, 0, 28, 8);
            sizeField.Margin = new Thickness(0, 0, 0, 8);
            pickers.Children.Add(whichField);
            pickers.Children.Add(typeField);
            pickers.Children.Add(sizeField);
            inside.Children.Add(pickers);

            var finished = status.Matching > 0 && status.Pending.Count == 0;
            var head = Text(status.Matching == 0 ? "Nothing to Do" : status.Percent + "% Complete");
            head.FontSize = 22;
            head.FontWeight = FontWeights.Bold;
            head.Margin = new Thickness(0, 16, 0, 0);
            inside.Children.Add(head);
            var sub = Text(status.Matching == 0
                ? "No games match this filter."
                : finished
                    ? "All " + status.Total.ToString("N0") + " Games Checked"
                    : "Batch " + status.Batch + " of " + status.Batches + " \u00B7 " + status.Pending.Count.ToString("N0") + " Games Left");
            sub.Foreground = Tk.MutedBrush; // was Opacity = 0.75;
            inside.Children.Add(sub);
            var bar = Ui.Bar(status.Percent / 100.0);
            bar.Margin = new Thickness(0, 8, 0, 0);
            inside.Children.Add(bar);

            var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            var start = Ui.Button(finished ? "Start New Job" : "Start Next Batch", () =>
            {
                RunSafely(borders.RunJob);
                rebuild();
            });
            start.Tag = Look.Primary;
            start.Padding = new Thickness(18, 6, 18, 6);
            start.IsEnabled = status.Matching > 0;
            buttons.Children.Add(start);
            var queueButton = Ui.Button(queue.Name, () => pick(queue));
            queueButton.Padding = new Thickness(14, 6, 14, 6);
            buttons.Children.Add(queueButton);

            var menu = new ContextMenu();
            Action<string, Action> add = (text, action) =>
            {
                var entry = new MenuItem { Header = text };
                entry.Click += delegate { action(); };
                menu.Items.Add(entry);
            };
            foreach (var extra in extras)
            {
                var tool = extra;
                add(tool.Name, () => pick(tool));
            }

            add("Add or Fix Image Borders...", () => { RunSafely(borders.FixAllBorders); rebuild(); });
            var skippedCount = borders.SkippedCount();
            if (skippedCount > 0)
            {
                add("Skipped Images (" + skippedCount + ")...", () => RunSafely(borders.ShowSkipped));
            }

            Look.Dress(menu);
            var more = Ui.Button("More \u25BE", null);
            more.Padding = new Thickness(14, 6, 14, 6);
            more.Click += delegate
            {
                menu.PlacementTarget = more;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            buttons.Children.Add(more);
            inside.Children.Add(buttons);

            var card = Card(inside);
            card.Margin = new Thickness(0, 20, 0, 0);
            return card;
        }

        /// <summary>The Create App Images strip: builds images for apps in batches, with no preview.</summary>
        private UIElement AppImageStrip(Action<ToolEntry> pick, Action rebuild)
        {
            var status = updates.AppImageNow();
            var inside = new StackPanel();
            var title = Text("Create App Images");
            title.FontSize = 15;
            title.FontWeight = FontWeights.Bold;
            inside.Children.Add(title);
            var note = Text("Builds the gradient header, cover and background for apps from their logos. Earlier images are backed up.");
            note.Foreground = Tk.MutedBrush;
            note.FontSize = 12;
            note.Margin = new Thickness(0, 2, 0, 0);
            inside.Children.Add(note);

            var whichBar = Ui.Segmented(new List<string> { "Missing (" + status.Missing.ToString("N0") + ")", "All Apps (" + status.Total.ToString("N0") + ")" }, status.All ? 1 : 0, index =>
            {
                updates.SetAppJob(index == 1, null);
                inside.Dispatcher.BeginInvoke(rebuild);
            });
            var sizeLabels = MediaBorders.JobSizes.Select(count => count.ToString()).ToList();
            var sizeBar = Ui.Segmented(sizeLabels, Array.IndexOf(MediaBorders.JobSizes, status.Size), index =>
            {
                updates.SetAppJob(null, MediaBorders.JobSizes[index]);
                inside.Dispatcher.BeginInvoke(rebuild);
            });
            var pickers = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var whichField = Field("Which Apps", whichBar, HorizontalAlignment.Left);
            var sizeField = Field("Apps per Batch", sizeBar, HorizontalAlignment.Left);
            whichField.Margin = new Thickness(0, 0, 28, 8);
            sizeField.Margin = new Thickness(0, 0, 0, 8);
            pickers.Children.Add(whichField);
            pickers.Children.Add(sizeField);
            inside.Children.Add(pickers);

            var percent = status.Total == 0 ? 100 : status.WithImages * 100 / status.Total;
            var head = Text(status.Total == 0 ? "No Apps Yet" : percent + "% Complete");
            head.FontSize = 22;
            head.FontWeight = FontWeights.Bold;
            head.Margin = new Thickness(0, 16, 0, 0);
            inside.Children.Add(head);
            var sub = Text(status.Total == 0 ? "No entries are in an \"Apps (...)\" category."
                : status.Left == 0 ? (status.All ? "Every App Done This Round" : "Every App With a Logo Has Images")
                : status.All ? "Batch " + status.Batch + " of " + status.Batches + " \u00B7 " + status.Left.ToString("N0") + " Apps Left"
                : status.Left.ToString("N0") + (status.Left == 1 ? " App Left" : " Apps Left"));
            sub.Foreground = Tk.MutedBrush;
            inside.Children.Add(sub);
            var bar = Ui.Bar(percent / 100.0);
            bar.Margin = new Thickness(0, 8, 0, 0);
            inside.Children.Add(bar);

            var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            var start = Ui.Button(status.All && status.Left == 0 ? "Start Again" : "Create Images", () =>
            {
                RunSafely(updates.RunAppImageBatch);
                rebuild();
            });
            start.Tag = Look.Primary;
            start.Padding = new Thickness(18, 6, 18, 6);
            start.IsEnabled = status.Total > 0 && (status.All || status.Missing > 0);
            buttons.Children.Add(start);
            var moreMenu = new ContextMenu();
            if (status.NoLogo.Count > 0)
            {
                var noLogo = new MenuItem { Header = "Apps Without a Logo (" + status.NoLogo.Count + ")..." };
                noLogo.Click += delegate { pick(new ToolEntry("Images", "Apps Without a Logo", string.Empty, updates.ShowAppsWithoutLogo)); };
                moreMenu.Items.Add(noLogo);
            }

            var restore = new MenuItem { Header = "Restore Last Batch" + (status.LastCount > 0 ? " (" + status.LastCount + ")" : string.Empty) + "...", IsEnabled = status.LastCount > 0 };
            restore.Click += delegate { pick(new ToolEntry("Images", "Restore Last Batch", string.Empty, updates.RestoreLastAppBatch)); };
            moreMenu.Items.Add(restore);
            var openLogos = new MenuItem { Header = "Open Logos Folder" };
            openLogos.Click += delegate { updates.OpenLogos(); };
            moreMenu.Items.Add(openLogos);
            Look.Dress(moreMenu);
            var moreButton = new Button { Content = "More \u25BE", Padding = new Thickness(14, 6, 14, 6) };
            moreButton.Click += delegate
            {
                moreMenu.PlacementTarget = moreButton;
                moreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                moreMenu.IsOpen = true;
            };
            buttons.Children.Add(moreButton);
            inside.Children.Add(buttons);
            if (status.NoLogo.Count > 0)
            {
                var warning = Text(status.NoLogo.Count + (status.NoLogo.Count == 1 ? " app has" : " apps have") + " no logo in the Logos folder, so no images can be built for " + (status.NoLogo.Count == 1 ? "it" : "them") + " yet.");
                warning.Foreground = new SolidColorBrush(Ui.Warn);
                warning.FontSize = 12;
                warning.Margin = new Thickness(0, 10, 0, 0);
                inside.Children.Add(warning);
            }

            var card = Card(inside);
            card.Margin = new Thickness(0, 14, 0, 0);
            return card;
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

            if (string.IsNullOrEmpty(Value(game, kind)))
            {
                return ArtState.Missing;
            }

            return ArtMarks.NeedsWork(game.Id, kind) ? ArtState.NeedsWork : ArtState.Unchecked;
        }

        private static readonly ArtChip PlainChip = Chip("#40FFFFFF", "#40FFFFFF", "#FFFFFF");

        /// <summary>The queue's colors for labels elsewhere: 1 done or good, 2 needs work or a look, 3 unchecked, 0 neutral.</summary>
        internal static ArtChip ToneChip(int tone)
        {
            return tone == 1 ? DoneChip : (tone == 2 ? NeedsWorkChip : (tone == 3 ? UncheckedChip : PlainChip));
        }

        private static ArtChip ChipFor(ArtState state)
        {
            return state == ArtState.Done ? DoneChip : (state == ArtState.NeedsWork ? NeedsWorkChip : (state == ArtState.Unchecked ? UncheckedChip : MissingChip));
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
            public Button NeedsWork;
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

            // marks also go to the other copies of a game (same name, e.g. from another store)
            var byId = rows.ToDictionary(r => r.Game.Id);
            var groups = rows.GroupBy(r => SeriesDates.Key(r.Game.Name ?? string.Empty) ?? string.Empty)
                .ToDictionary(g => g.Key, g => g.Select(r => r.Game).ToList());
            Func<Game, List<Game>> twinsOf = g =>
            {
                var key = SeriesDates.Key(g.Name ?? string.Empty) ?? string.Empty;
                List<Game> same;
                return key.Length > 0 && groups.TryGetValue(key, out same) ? same.Where(o => o.Id != g.Id).ToList() : new List<Game>();
            };
            Action<Game> refreshRows = g =>
            {
                ArtRow hit;
                if (byId.TryGetValue(g.Id, out hit))
                {
                    Fill(hit);
                }
            };

            // marks these pictures done (or not done) on the games and on their copies that have a picture; returns how many pictures of the games themselves
            Func<IEnumerable<Game>, IEnumerable<ImageKind>, bool, int> markMany = (games, kindList, on) =>
            {
                var gameList = games.ToList();
                var kindsList = kindList.ToList();
                var count = 0;
                foreach (var kind in kindsList)
                {
                    var ids = new HashSet<Guid>();
                    foreach (var g in gameList)
                    {
                        if (!on || !string.IsNullOrEmpty(Value(g, kind)))
                        {
                            ids.Add(g.Id);
                            count++;
                        }

                        foreach (var twin in twinsOf(g))
                        {
                            if (!on || !string.IsNullOrEmpty(Value(twin, kind)))
                            {
                                ids.Add(twin.Id);
                            }
                        }
                    }

                    ArtMarks.SetMany(ids.ToList(), new[] { kind }, on);
                }

                foreach (var g in gameList)
                {
                    refreshRows(g);
                    foreach (var twin in twinsOf(g))
                    {
                        refreshRows(twin);
                    }
                }

                return count;
            };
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
            var search = Dlg.Field(new TextBox { Width = 170, Height = 30, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
            var showApps = Dlg.Switch(new CheckBox { IsChecked = lastShowApps, VerticalAlignment = VerticalAlignment.Center });
            var showAppsLabel = Text("Show Apps");
            showAppsLabel.Margin = new Thickness(0, 0, 10, 0);
            showAppsLabel.Cursor = System.Windows.Input.Cursors.Hand;
            var showAppsRow = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = "On: Show Apps \u2022 Off: Hide Apps" };
            showAppsRow.Children.Add(showAppsLabel);
            showAppsRow.Children.Add(showApps);
            var filterRow = new StackPanel { Orientation = Orientation.Horizontal };
            filterRow.Children.Add(FilterLabel("Images"));
            filterRow.Children.Add(artBox);
            filterRow.Children.Add(FilterLabel("Status"));
            filterRow.Children.Add(statusBox);
            filterRow.Children.Add(FilterLabel("Sort"));
            filterRow.Children.Add(sortBox);
            filterRow.Children.Add(FilterLabel("Search"));
            filterRow.Children.Add(search);
            var filters = new DockPanel();
            DockPanel.SetDock(showAppsRow, Dock.Right);
            filters.Children.Add(showAppsRow);
            filters.Children.Add(filterRow);

            // ---- left: the list
            var list = new ListBox { HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            Dlg.Rows(list);
            // a name that fits has nothing more to show, so its tooltip stays away
            list.AddHandler(FrameworkElement.ToolTipOpeningEvent, new ToolTipEventHandler((sender, args) =>
            {
                var block = args.OriginalSource as TextBlock;
                if (block == null)
                {
                    return;
                }

                var full = new FormattedText(block.Text ?? string.Empty, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), block.FontSize, Brushes.Black).Width;
                if (full <= block.ActualWidth + 0.5)
                {
                    args.Handled = true;
                }
            }));
            list.SetValue(ItemsControl.ItemTemplateProperty, XamlReader.Parse(RowTemplate));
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
            var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            legend.Children.Add(Legend(DoneChip, "Done"));
            legend.Children.Add(Legend(UncheckedChip, "Unchecked"));
            legend.Children.Add(Legend(NeedsWorkChip, "Needs Work"));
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
            Action<Slot, bool> setImage = null; // filled in below
            Action<Slot> markOne = null;
            Action<Slot> needsOne = null;
            var header = MakeSlot(ImageKind.Icon, 700, 327, 29, true, s => setImage(s, false), s => setImage(s, true), s => markOne(s), s => needsOne(s));
            var cover = MakeSlot(ImageKind.Cover, 270, 405, 0, true, s => setImage(s, false), s => setImage(s, true), s => markOne(s), s => needsOne(s));
            var background = MakeSlot(ImageKind.Background, 740, 239, 0, false, s => setImage(s, false), null, s => markOne(s), s => needsOne(s));
            var slots = new[] { header.Item1, cover.Item1, background.Item1 };
            var slotViews = new[] { header.Item2, cover.Item2, background.Item2 };
            // one picture shows large at a time; the bar at the top right picks which
            var stage = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            foreach (var view in slotViews)
            {
                stage.Children.Add(view);
            }

            Button[] pickButtons;
            var pickBar = PickBar(out pickButtons);
            pickBar.Margin = new Thickness(12, 0, 0, 0);
            var dots = new System.Windows.Shapes.Ellipse[3];
            for (var i = 0; i < 3; i++)
            {
                dots[i] = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, StrokeThickness = 1, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                var pickRow = new StackPanel { Orientation = Orientation.Horizontal };
                pickRow.Children.Add(dots[i]);
                pickRow.Children.Add(new TextBlock { Text = Word(slots[i].Kind), VerticalAlignment = VerticalAlignment.Center });
                pickButtons[i].Content = pickRow;
                pickButtons[i].Padding = new Thickness(14, 6, 14, 6);
            }

            Action<int> selectSlot = which =>
            {
                for (var i = 0; i < 3; i++)
                {
                    slotViews[i].Visibility = i == which ? Visibility.Visible : Visibility.Collapsed;
                    pickButtons[i].Tag = i == which ? Look.Selected : null;
                }
            };
            for (var i = 0; i < 3; i++)
            {
                var which = i;
                pickButtons[i].Click += delegate { selectSlot(which); };
            }

            selectSlot(0);
            ArtRow shownGame = null;
            DockPanel.SetDock(pickBar, Dock.Right);
            var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            titleRow.Children.Add(pickBar);
            titleRow.Children.Add(title);

            var previous = new Button { Content = "◀ Previous", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            var skip = new Button { Content = "Skip ▶", Padding = new Thickness(14, 6, 14, 6) };
            var appArt = new Button { Content = "Create App Images...", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
            var approve = new Button { Content = "Mark All Done and Next", Padding = new Thickness(16, 6, 16, 6), Tag = Look.Primary };
            approve.ToolTip = "Marks the header, cover and background this game has as done, then shows the next game. Missing images stay in the queue.";
            var nav = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var navLeft = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            navLeft.Children.Add(previous);
            navLeft.Children.Add(skip);
            appArt.Margin = new Thickness(0);
            Grid.SetColumn(appArt, 1);
            approve.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(approve, 2);
            nav.Children.Add(navLeft);
            nav.Children.Add(appArt);
            nav.Children.Add(approve);

            var nothing = Text("Nothing left here. Change the filters above to see more.");
            nothing.Foreground = Tk.MutedBrush;
            nothing.Visibility = Visibility.Collapsed;
            var rightScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stage };
            var right = new DockPanel();
            DockPanel.SetDock(nav, Dock.Bottom);
            DockPanel.SetDock(titleRow, Dock.Top);
            DockPanel.SetDock(nothing, Dock.Top);
            right.Children.Add(nav);
            right.Children.Add(titleRow);
            right.Children.Add(nothing);
            right.Children.Add(rightScroll);

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340), MinWidth = 240 });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var leftCard = Dlg.Tile(left, new Thickness(12));
            var rightCard = Dlg.Tile(right, new Thickness(18, 16, 18, 14));
            var splitter = new GridSplitter { Width = 14, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(rightCard, 2);
            columns.Children.Add(leftCard);
            columns.Children.Add(splitter);
            columns.Children.Add(rightCard);

            var root = new DockPanel { Margin = new Thickness(16) };
            var statsCard = Dlg.Tile(stats, new Thickness(16, 12, 16, 12));
            statsCard.Margin = new Thickness(0, 0, 0, 14);
            stats.Margin = new Thickness(0);
            var filtersCard = Dlg.Tile(filters, new Thickness(14, 9, 16, 9));
            filtersCard.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(statsCard, Dock.Top);
            DockPanel.SetDock(filtersCard, Dock.Top);
            root.Children.Add(statsCard);
            root.Children.Add(filtersCard);
            root.Children.Add(columns);

            // ---- behaviour
            Func<List<ImageKind>> kinds = () => artBox.SelectedIndex <= 0
                ? AllKinds.ToList()
                : new List<ImageKind> { AllKinds[artBox.SelectedIndex - 1] };

            Func<ArtRow, bool> inScope = r => showApps.IsChecked == true || !AppUpdates.IsApp(r.Game);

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
                        return states.Any(s => s == ArtState.NeedsWork);
                    case 4:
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
                markTicked.Content = (statusBox.SelectedIndex == 4 ? "Mark Ticked Not Done (" : "Mark Ticked Done (") + on + ")";
                markTicked.IsEnabled = on > 0;
            };

            Action showGame = () =>
            {
                var has = current != null;
                rightScroll.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
                titleRow.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
                nothing.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
                approve.IsEnabled = has;
                var at = has ? shown.IndexOf(current) : -1;
                previous.IsEnabled = at > 0;
                skip.IsEnabled = has && at < shown.Count - 1;
                if (!has)
                {
                    appArt.Visibility = Visibility.Collapsed;
                    return;
                }

                if (current != shownGame)
                {
                    shownGame = current;
                    selectSlot(0); // each game starts on its header
                }

                for (var i = 0; i < 3; i++)
                {
                    var chip = ChipFor(State(current.Game, slots[i].Kind));
                    dots[i].Fill = chip.Fill;
                    dots[i].Stroke = chip.Edge;
                }

                title.Text = current.Name;
                var isApp = AppUpdates.IsApp(current.Game);
                appArt.Visibility = isApp ? Visibility.Visible : Visibility.Collapsed;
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
                countText.Text = shown.Count.ToString("N0") + (shown.Count == 1 ? " Game" : " Games");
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
                markMany(new[] { current.Game }, new[] { slot.Kind }, !done);
                Fill(current);
                updateStats();
                showGame();
            };

            needsOne = slot =>
            {
                if (current == null)
                {
                    return;
                }

                var flagged = State(current.Game, slot.Kind) == ArtState.NeedsWork;
                ArtMarks.SetNeedsWork(current.Game.Id, slot.Kind, !flagged);
                foreach (var twin in twinsOf(current.Game))
                {
                    if (flagged || !string.IsNullOrEmpty(Value(twin, slot.Kind)))
                    {
                        ArtMarks.SetNeedsWork(twin.Id, slot.Kind, !flagged);
                        refreshRows(twin);
                    }
                }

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
                markMany(new[] { current.Game }, AllKinds, true);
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
                if (statusBox.SelectedIndex == 4)
                {
                    // the Done list: take the marks off again (all three pictures)
                    markMany(ticked.Select(r => r.Game), AllKinds, false);
                    Util.Log("Art Queue: marked " + ticked.Count + " ticked games not done");
                    refilter(null, current == null ? 0 : shown.IndexOf(current));
                    Toast.Show(api, ticked.Count + " game" + (ticked.Count == 1 ? string.Empty : "s") + " marked not done.");
                    return;
                }

                count = markMany(ticked.Select(r => r.Game), AllKinds, true);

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

            // double-click a game: open Set Image on its first image that isn't done; the list stays where it was
            list.MouseDoubleClick += (sender, args) =>
            {
                var hit = args.OriginalSource as DependencyObject;
                if (current == null || AppUpdates.IsApp(current.Game) || hit == null || ItemsControl.ContainerFromElement(list, hit) == null)
                {
                    return;
                }

                var openKind = ImageKind.Icon;
                foreach (var candidate in AllKinds)
                {
                    if (State(current.Game, candidate) != ArtState.Done)
                    {
                        openKind = candidate;
                        break;
                    }
                }

                setImage(slots.First(x => x.Kind == openKind), false);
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
                lastShowApps = showApps.IsChecked == true;
                refilter(current == null ? (Guid?)null : current.Game.Id, 0);
            };
            artBox.SelectionChanged += delegate { changed(); };
            statusBox.SelectionChanged += delegate { changed(); };
            sortBox.SelectionChanged += delegate { changed(); };
            showApps.Click += delegate { changed(); };
            showAppsLabel.MouseLeftButtonUp += delegate
            {
                showApps.IsChecked = showApps.IsChecked != true;
                changed();
            };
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
            Dlg.Dress(root);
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

        // the joined Mark Done / Needs Work control: the state that is on shows in the highlight color
        private const string SegmentStyle = @"
<Style x:Key=""{{K}}"" TargetType=""Button"">
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
    <Setter Property=""Padding"" Value=""12,5""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Template"">
        <Setter.Value>
            <ControlTemplate TargetType=""Button"">
                <Border x:Name=""bd"" CornerRadius=""{{R}}"" Background=""{TemplateBinding Background}"">
                    <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter TargetName=""bd"" Property=""Background"" Value=""#26FFFFFF""/>
                    </Trigger>
                    <Trigger Property=""Tag"" Value=""Selected"">
                        <Setter TargetName=""bd"" Property=""Background"" Value=""@MENUHOVER@""/>
                        <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
                        <Setter Property=""FontWeight"" Value=""Bold""/>
                    </Trigger>
                    <Trigger Property=""IsEnabled"" Value=""False"">
                        <Setter Property=""Opacity"" Value=""0.4""/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>";

        private static FrameworkElement Segment(bool vertical, string firstText, string lastText, out Button first, out Button last)
        {
            var firstStyle = SegmentStyle.Replace("{{K}}", "First").Replace("{{R}}", vertical ? "7,7,0,0" : "7,0,0,7");
            var lastStyle = SegmentStyle.Replace("{{K}}", "Last").Replace("{{R}}", vertical ? "0,0,7,7" : "0,7,7,0");
            var defs = vertical
                ? "<Grid.RowDefinitions><RowDefinition Height=\"*\"/><RowDefinition Height=\"1\"/><RowDefinition Height=\"*\"/></Grid.RowDefinitions>"
                : "<Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"1\"/><ColumnDefinition Width=\"*\"/></Grid.ColumnDefinitions>";
            var at = vertical ? "Grid.Row" : "Grid.Column";
            var xaml = "<Border xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\""
                + " CornerRadius=\"8\" Background=\"@CONTROL@\" BorderBrush=\"@TILEBORDER@\" BorderThickness=\"1\">"
                + "<Border.Resources>" + firstStyle + lastStyle + "</Border.Resources>"
                + "<Grid>" + defs
                + "<Button x:Name=\"first\" " + at + "=\"0\" Style=\"{StaticResource First}\"/>"
                + "<Border " + at + "=\"1\" Background=\"@TILEBORDER@\"/>"
                + "<Button x:Name=\"last\" " + at + "=\"2\" Style=\"{StaticResource Last}\"/>"
                + "</Grid></Border>";
            var root = (FrameworkElement)XamlReader.Parse(Tk.Fill(xaml));
            first = (Button)root.FindName("first");
            last = (Button)root.FindName("last");
            first.Content = firstText;
            last.Content = lastText;
            return root;
        }

        // the bar that picks which picture shows large: three joined buttons
        private static FrameworkElement PickBar(out Button[] buttons)
        {
            var first = SegmentStyle.Replace("{{K}}", "First").Replace("{{R}}", "7,0,0,7");
            var middle = SegmentStyle.Replace("{{K}}", "Middle").Replace("{{R}}", "0");
            var last = SegmentStyle.Replace("{{K}}", "Last").Replace("{{R}}", "0,7,7,0");
            var xaml = "<Border xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\""
                + " CornerRadius=\"8\" Background=\"@CONTROL@\" BorderBrush=\"@TILEBORDER@\" BorderThickness=\"1\">"
                + "<Border.Resources>" + first + middle + last + "</Border.Resources>"
                + "<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"1\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"1\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>"
                + "<Button x:Name=\"b0\" Grid.Column=\"0\" Style=\"{StaticResource First}\"/>"
                + "<Border Grid.Column=\"1\" Background=\"@TILEBORDER@\"/>"
                + "<Button x:Name=\"b1\" Grid.Column=\"2\" Style=\"{StaticResource Middle}\"/>"
                + "<Border Grid.Column=\"3\" Background=\"@TILEBORDER@\"/>"
                + "<Button x:Name=\"b2\" Grid.Column=\"4\" Style=\"{StaticResource Last}\"/>"
                + "</Grid></Border>";
            var root = (FrameworkElement)XamlReader.Parse(Tk.Fill(xaml));
            buttons = new[] { (Button)root.FindName("b0"), (Button)root.FindName("b1"), (Button)root.FindName("b2") };
            root.VerticalAlignment = VerticalAlignment.Center;
            return root;
        }

        private Tuple<Slot, FrameworkElement> MakeSlot(ImageKind kind, double width, double height, double radius, bool canBuild,
            Action<Slot> set, Action<Slot> build, Action<Slot> mark, Action<Slot> needsWork)
        {
            var slot = new Slot { Kind = kind, Width = width, Height = height };
            var name = Text(Word(kind));
            name.FontWeight = FontWeights.Bold;
            slot.Status = Text(string.Empty);
            slot.Status.Foreground = Tk.MutedBrush;
            slot.Status.FontSize = 12;
            slot.Status.Margin = new Thickness(8, 0, 0, 0);
            var labelRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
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
            emptyText.Foreground = Tk.MutedBrush;
            emptyText.HorizontalAlignment = HorizontalAlignment.Center;
            emptyText.VerticalAlignment = VerticalAlignment.Center;
            var empty = new Grid();
            empty.Children.Add(dashed);
            empty.Children.Add(emptyText);
            slot.Empty = empty;
            slot.Picture = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(slot.Picture, BitmapScalingMode.HighQuality);
            var frame = new Grid { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Center };
            frame.Children.Add(empty);
            frame.Children.Add(slot.Picture);

            var setButton = new Button { Content = "Set Image...", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
            setButton.Click += delegate { set(slot); };
            slot.SetButton = setButton;
            Button buildButton = null;
            if (canBuild && build != null)
            {
                buildButton = new Button { Content = "Build...", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
                buildButton.Click += delegate { build(slot); };
                slot.BuildButton = buildButton;
            }

            Button markButton;
            Button needsButton;
            var segment = Segment(false, "Mark Done", "Needs Work", out markButton, out needsButton);
            segment.Width = 230;
            markButton.Click += delegate { mark(slot); };
            needsButton.Click += delegate { needsWork(slot); };
            markButton.ToolTip = "Click Again to Undo";
            needsButton.ToolTip = "Click Again to Undo";
            slot.Mark = markButton;
            slot.NeedsWork = needsButton;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(setButton);
            if (buildButton != null)
            {
                buttons.Children.Add(buildButton);
            }

            buttons.Children.Add(segment);

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(labelRow);
            stack.Children.Add(frame);
            stack.Children.Add(buttons);
            return Tuple.Create(slot, (FrameworkElement)stack);
        }

        private void ShowSlot(Slot slot, Game game)
        {
            var state = State(game, slot.Kind);
            var value = Value(game, slot.Kind);
            BitmapSource picture = null;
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

                    if (uri != null && uri.IsFile && Webp.Is(uri.LocalPath))
                    {
                        picture = MediaBorders.Shrink(Webp.Decode(System.IO.File.ReadAllBytes(uri.LocalPath)), slot.Width * 2);
                    }
                    else if (uri != null)
                    {
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.UriSource = uri;
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                        image.DecodePixelWidth = (int)(slot.Width * 2);
                        image.EndInit();
                        picture = image;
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

            var status = state == ArtState.Done ? "Done" : (state == ArtState.NeedsWork ? "Needs Work" : (state == ArtState.Unchecked ? "Unchecked" : "Missing"));
            var size = FileSize(value);
            slot.Status.Text = size == null ? status : status + " · " + size;
            slot.Mark.Tag = state == ArtState.Done ? Look.Selected : null;
            slot.Mark.IsEnabled = state != ArtState.Missing;
            slot.NeedsWork.Tag = state == ArtState.NeedsWork ? Look.Selected : null;
            slot.NeedsWork.IsEnabled = state != ArtState.Missing;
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

                if (Webp.Is(path))
                {
                    var known = MediaBorders.SizeOf(path);
                    return known == null ? null : known[0] + " x " + known[1];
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
            block.Foreground = Tk.MutedBrush;
            block.FontSize = 12;
            block.Margin = new Thickness(0, 0, 8, 0);
            return block;
        }

        private static ComboBox Combo(string[] items, int selected)
        {
            var box = new ComboBox { MinWidth = 120, Height = 30, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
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
            label.FontSize = 11;
            label.Foreground = Tk.MutedBrush;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0) };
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
