using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    internal enum PartState
    {
        Searching,
        Shown,
        Nothing, // no game or no pictures
        OtherGames, // only games with another name
        Hidden, // by the user
        NeedsKey,
        Failed
    }

    /// <summary>One search in the strip: a site, the kind of picture, and what it found.</summary>
    internal class StripPart
    {
        public ImageSite Site;
        public ImageKind Kind;
        public string Title;
        public string Style; // SteamGridDB only; null = all
        public bool OwnGroupOnly; // not shown under All
        public bool Community; // screenshots that players posted on Steam

        // filled in by the strip
        public readonly WrapPanel Panel = new WrapPanel();
        public List<RemoteGame> Found;
        public RemoteGame Match;
        public int Version;
        public int Page;
        public bool Started;
        public PartState State;
        public string Problem;
        public bool More; // the source has another page
        public readonly List<Panel> Later = new List<Panel>(); // the pictures of the pages after the first
        public readonly HashSet<string> Seen = new HashSet<string>(); // community pictures already shown: its pages can overlap
    }

    /// <summary>What the strip shows on one tab (Backgrounds, Logos), and what happens with a chosen picture.</summary>
    internal class StripTab
    {
        public string Name; // null when the strip has no tabs
        public ImageKind Kind; // for the web search
        public int[] Target; // the size the picture is used at; null = don't mark small ones
        public List<StripPart> Steam = new List<StripPart>();
        public List<StripPart> Sgdb = new List<StripPart>();
        public Func<List<ImageSite>, List<StripPart>> FindOthers; // gets a list for the sites that were skipped
        public List<StripPart> Others; // null until opened
        public List<ImageSite> Skipped = new List<ImageSite>();
        public List<Tuple<string, Action>> Extras = new List<Tuple<string, Action>>();
        public Action<string, string> Use; // the saved file, and where it came from
        public Button Chosen;

        // a tab with the user's own pictures instead of sources
        public Func<List<string>> Files; // null = an ordinary tab
        public Func<string, bool> InUse;
        public Action<string> Delete;
        public Action Paste;
        public Action Opened;
    }

    /// <summary>
    /// Pictures from Steam, SteamGridDB and the other sources inside the Set Image window and the builder.
    /// Steam and SteamGridDB load by themselves; the other sources when they are opened. A click uses a picture at once.
    /// </summary>
    internal class PictureStrip
    {
        private readonly IPlayniteAPI api;
        private readonly ImageSources sources;
        private readonly Game game;
        private readonly string folder;
        private readonly bool tall; // the narrow one beside a cover
        private readonly bool wrap; // pictures in rows below each other instead of one long row
        private readonly List<StripTab> tabs;
        private readonly StackPanel host;
        private bool loadingMore;
        private readonly ScrollViewer scroll;
        private readonly ComboBox styles = new ComboBox { Width = 130, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        private readonly Panel tail;
        private readonly FrameworkElement groupPicker;
        private readonly List<Button> tabButtons = new List<Button>();
        private readonly SemaphoreSlim gate = new SemaphoreSlim(6);
        private readonly SemaphoreSlim probeGate = new SemaphoreSlim(4);
        private readonly Dictionary<string, byte[]> full = new Dictionary<string, byte[]>(); // full pictures already downloaded for a thumbnail
        private readonly WrapPanel notes = new WrapPanel(); // behind the pictures: the sources that have none
        private List<StripPart> open = new List<StripPart>(); // the searches of the group that is shown

        /// <summary>What the user said about a source's match: another game, or none of them.</summary>
        private class Choices
        {
            public readonly Dictionary<ImageSite, string> Matches = new Dictionary<ImageSite, string>();
            public readonly HashSet<ImageSite> Hidden = new HashSet<ImageSite>();
        }

        // kept until Playnite closes, so the header, cover and background of a game share them
        private static readonly Dictionary<Guid, Choices> remembered = new Dictionary<Guid, Choices>();
        private Choices choices;
        private readonly Style thumbStyle = EditorParts.ThumbStyle();
        private readonly Popup search;
        private readonly StackPanel searchBody = new StackPanel { Width = 330 };
        private static readonly string[] GroupNames = { "All", "Steam", "SteamGridDB", "Other Sources" };
        private string name;
        private int tab;
        private int group;
        private int clicks;
        private bool filling;
        private bool started;
        private bool closed;

        private const double LogoTall = 100; // logos and extras beside a cover: all frames the same height

        public readonly Border Root;

        public PictureStrip(IPlayniteAPI api, ImageSources sources, Game game, string folder, bool tall, List<StripTab> tabs, bool rows = false)
        {
            this.api = api;
            this.sources = sources;
            this.game = game;
            this.folder = folder;
            this.tall = tall;
            wrap = tall || rows;
            this.tabs = tabs;
            name = game.Name;
            choices = Remembered();

            host = new StackPanel { Orientation = wrap ? Orientation.Vertical : Orientation.Horizontal, Background = Brushes.Transparent };
            scroll = new ScrollViewer
            {
                Content = host,
                Focusable = false,
                HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = wrap ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 8, 0, 0)
            };
            if (!wrap)
            {
                scroll.Height = 150; // one row, so the big picture doesn't jump while pictures load
                scroll.PreviewMouseWheel += (s, e) =>
                {
                    scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
                    e.Handled = true;
                };
            }

            EditorParts.DragScroll(scroll, !wrap);

            styles.ToolTip = "Only SteamGridDB pictures in this style.";
            styles.SelectionChanged += async delegate
            {
                var part = tabs[tab].Sgdb.FirstOrDefault();
                if (!filling && part != null && styles.SelectedIndex >= 0)
                {
                    part.Style = ImageParsing.SgdbStyles(part.Kind)[styles.SelectedIndex].Item2;
                    await Load(tabs[tab], part);
                }
            };

            var left = new WrapPanel();
            if (tabs.Count > 1)
            {
                var names = Ui.Segmented(tabs.Select(t => t.Name).ToList(), 0, i => Open(i));
                tabButtons = EditorParts.Buttons(names);
                names.Margin = new Thickness(0, 0, 8, 0);
                left.Children.Add(names);
            }

            tail = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var top = new DockPanel();
            DockPanel.SetDock(tail, Dock.Right);
            top.Children.Add(tail);
            var head = new StackPanel();
            head.Children.Add(top);
            if (tall)
            {
                // less room here: the sources are a drop-down on their own line
                var pick = new ComboBox { Width = 160, ItemsSource = GroupNames, SelectedIndex = 0 };
                pick.SelectionChanged += delegate { OpenGroup(pick.SelectedIndex); };
                groupPicker = pick;
                var second = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                second.Children.Add(pick);
                second.Children.Add(styles);
                if (tabs.Count > 1)
                {
                    top.Children.Add(left);
                    head.Children.Add(second);
                }
                else
                {
                    second.Margin = new Thickness(0);
                    styles.Width = 100;
                    pick.Width = 130;
                    top.Children.Add(second);
                }
            }
            else
            {
                var groups = Ui.Segmented(GroupNames, 0, OpenGroup);
                EditorParts.Buttons(groups);
                groupPicker = groups;
                left.Children.Add(groups);
                left.Children.Add(styles);
                top.Children.Add(left);
            }

            search = new Popup
            {
                StaysOpen = false,
                AllowsTransparency = true,
                Placement = PlacementMode.Bottom,
                Child = new Border
                {
                    Background = new SolidColorBrush(Tk.Popup),
                    BorderBrush = Tk.TileBorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14),
                    Child = searchBody
                }
            };
            head.Children.Add(search); // inside the window's tree, so it gets the window's styles

            var all = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            all.Children.Add(head);
            all.Children.Add(scroll);
            Root = Dlg.Tile(all, new Thickness(12, 10, 12, 8));
        }

        private Choices Remembered()
        {
            Choices got;
            if (!remembered.TryGetValue(game.Id, out got))
            {
                got = new Choices();
                remembered[game.Id] = got;
            }

            return got;
        }

        /// <summary>Stops everything that is still loading. Call when the window closes.</summary>
        public void Close()
        {
            closed = true;
        }

        /// <summary>Opens a tab for the first time and starts loading.</summary>
        public void Start(int first)
        {
            if (!started)
            {
                started = true;
                Open(first);
            }
        }

        /// <summary>The tab that is open.</summary>
        public int Tab
        {
            get { return tab; }
        }

        /// <summary>Takes the accent outline off, when a picture came from somewhere else.</summary>
        public void Unmark(int which)
        {
            clicks++; // a download that is still running no longer counts
            if (tabs[which].Chosen != null)
            {
                tabs[which].Chosen.Tag = null;
                tabs[which].Chosen = null;
            }
        }

        private void Open(int which)
        {
            tab = which;
            EditorParts.Mark(tabButtons, which);
            var now = tabs[which];
            tail.Children.Clear();
            var file = new Button { Content = "File...", Padding = new Thickness(10, 4, 10, 4) };
            file.Click += delegate { FromFile(); };
            groupPicker.Visibility = now.Files == null ? Visibility.Visible : Visibility.Collapsed;
            if (now.Files != null)
            {
                var paste = new Button { Content = "Paste", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
                paste.Click += delegate { now.Paste(); };
                tail.Children.Add(paste);
                tail.Children.Add(file);
            }
            else if (tall)
            {
                Button more = null;
                var entries = new List<Tuple<string, Action>> { Tuple.Create("Search...", (Action)(() => OpenSearch(more))) };
                tail.Children.Add(file);
                entries.AddRange(now.Extras);
                more = EditorParts.MenuButton("More", entries);
                more.Margin = new Thickness(6, 0, 0, 0);
                tail.Children.Add(more);
            }
            else
            {
                var find = new Button { Content = "Search...", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
                find.Click += delegate { OpenSearch(find); };
                tail.Children.Add(find);
                tail.Children.Add(file);
                foreach (var extra in now.Extras)
                {
                    var run = extra.Item2;
                    var button = new Button { Content = extra.Item1, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 0, 0, 0) };
                    button.Click += delegate { run(); };
                    tail.Children.Add(button);
                }
            }

            OpenGroup(group);
            if (now.Opened != null)
            {
                now.Opened();
            }
        }

        /// <summary>Shows the user's own pictures again, after one was added, removed or taken into the picture.</summary>
        public void RefreshFiles()
        {
            if (tabs[tab].Files != null)
            {
                ShowFiles(tabs[tab]);
            }
        }

        private void ShowFiles(StripTab now)
        {
            open = new List<StripPart>();
            styles.Visibility = Visibility.Collapsed;
            host.Children.Clear();
            var row = new WrapPanel();
            host.Children.Add(row);
            var tallest = tall ? LogoTall : 98.0;
            foreach (var one in now.Files())
            {
                var path = one;
                BitmapSource small = null;
                try
                {
                    small = ImagePicker.Thumb(File.ReadAllBytes(path));
                }
                catch (Exception ex)
                {
                    Util.Log("Extras: couldn't read " + path + ": " + ex.Message);
                }

                if (small == null)
                {
                    continue;
                }

                var picture = new Image { Stretch = Stretch.Uniform, Source = small };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                var fit = Math.Min((tall ? 160.0 : 310.0) / small.PixelWidth, tallest / small.PixelHeight);
                var button = new Button
                {
                    Style = thumbStyle,
                    Content = picture,
                    Background = Checks(),
                    Width = Math.Max(40, Math.Round(small.PixelWidth * fit) + 4),
                    Height = tallest + 4, // the frame always fills the row; the picture sits in its middle
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Tag = now.InUse(path) ? Look.Selected : null
                };
                button.Click += delegate { now.Use(path, Path.GetFileName(path)); };
                var caption = Ui.Muted(Path.GetFileName(path));
                caption.FontSize = 11;
                caption.TextWrapping = TextWrapping.NoWrap;
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                caption.Margin = new Thickness(0, 3, 0, 0);
                var item = new StackPanel { Width = Math.Max(button.Width, 86), Margin = new Thickness(0, 0, 10, 8), VerticalAlignment = VerticalAlignment.Top };
                item.Children.Add(button);
                item.Children.Add(caption);
                item.ToolTip = Path.GetFileName(path) + "\nRight-click to delete it.";
                item.MouseRightButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    var menu = new ContextMenu();
                    var line = new MenuItem { Header = "Delete This Picture..." };
                    line.Click += delegate { now.Delete(path); };
                    menu.Items.Add(line);
                    Look.Dress(menu);
                    menu.PlacementTarget = item;
                    menu.Placement = PlacementMode.Bottom;
                    menu.IsOpen = true;
                };
                row.Children.Add(item);
            }

            row.Children.Add(Note(row.Children.Count == 0
                ? "Add your own see-through pictures here. They are kept with this game, for its header and cover."
                : "Kept with this game, for its header and cover."));
        }

        private void OpenGroup(int which)
        {
            if (which < 0)
            {
                return;
            }

            group = which;
            var now = tabs[tab];
            if (now.Files != null)
            {
                ShowFiles(now);
                return;
            }

            if (which == 3 && (now.Others == null || now.Skipped.Count > 0))
            {
                // looked up again while something is missing, in case a key was added meanwhile
                var skipped = new List<ImageSite>();
                var fresh = now.FindOthers(skipped);
                if (now.Others == null || fresh.Count != now.Others.Count)
                {
                    now.Others = fresh;
                }

                now.Skipped = skipped;
            }

            filling = true;
            var first = now.Sgdb.FirstOrDefault();
            styles.Visibility = which == 2 && first != null ? Visibility.Visible : Visibility.Collapsed;
            if (first != null)
            {
                var list = ImageParsing.SgdbStyles(first.Kind);
                styles.ItemsSource = list.Select(s => s.Item1).ToList(); // plain names: the drop-down's look shows nothing else well
                styles.SelectedIndex = Math.Max(0, list.FindIndex(s => s.Item2 == first.Style));
            }

            filling = false;

            var parts = new List<StripPart>();
            if (which == 0 || which == 1)
            {
                parts.AddRange(now.Steam.Where(p => which == 1 || !p.OwnGroupOnly));
            }

            if (which == 0 || which == 2)
            {
                parts.AddRange(now.Sgdb.Where(p => which == 2 || !p.OwnGroupOnly));
            }

            if (now.Others != null && (which == 0 || which == 3))
            {
                parts.AddRange(now.Others);
            }

            open = parts;
            host.Children.Clear();
            Arrange();
            ShowNotes();
            scroll.ScrollToHome();
            scroll.ScrollToLeftEnd();
            foreach (var part in parts.Where(p => !p.Started).ToList())
            {
                Begin(now, part);
            }
        }

        /// <summary>
        /// Puts the open sources in the list: the first page of each, then their later pages, so new pictures always
        /// come last, and one button for more behind everything.
        /// </summary>
        private void Arrange()
        {
            host.Children.Clear();
            foreach (var part in open)
            {
                host.Children.Add(part.Panel);
            }

            for (var page = 0; page < open.Select(p => p.Later.Count).DefaultIfEmpty(0).Max(); page++)
            {
                foreach (var part in open.Where(p => p.Later.Count > page))
                {
                    host.Children.Add(part.Later[page]);
                }
            }

            var having = open.Where(p => p.More).ToList();
            if (having.Count > 0)
            {
                var more = new Button
                {
                    Content = having.All(p => p.Community) ? "More Screenshots" : "Load More",
                    Padding = new Thickness(12, 4, 12, 4),
                    Margin = new Thickness(4, 4, 12, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                if (loadingMore)
                {
                    more.IsEnabled = false; // the list was arranged again while a page is on its way
                    more.Content = "Loading...";
                }

                more.Click += delegate { LoadMore(tabs[tab], having, more); };
                host.Children.Add(more);
            }

            host.Children.Add(notes);
        }

        /// <summary>The next page of every open source that has one.</summary>
        private async void LoadMore(StripTab owner, List<StripPart> parts, Button more)
        {
            loadingMore = true;
            more.IsEnabled = false;
            more.Content = "Loading...";
            string problem = null;
            foreach (var one in parts)
            {
                var part = one;
                var version = part.Version;
                try
                {
                    var next = await PageOf(part, part.Page + 1);
                    if (closed || part.Version != version)
                    {
                        continue;
                    }

                    part.Page++;
                    var panel = new WrapPanel();
                    part.Later.Add(panel);
                    var shown = Add(owner, part, panel, next, () => !closed && part.Version == version); // the thumbnails fill in by themselves
                }
                catch (Exception ex)
                {
                    Util.Log("Picture strip: more from " + part.Title + " failed for " + game.Name + ": " + ex.Message);
                    problem = ex.Message;
                }
            }

            loadingMore = false;
            if (closed)
            {
                return;
            }

            Arrange();
            if (problem == null)
            {
                return;
            }

            var again = host.Children.OfType<Button>().FirstOrDefault();
            if (again != null)
            {
                again.Content = "Try Again";
                again.ToolTip = problem;
            }
        }

        /// <summary>Takes a source's pictures out of the list.</summary>
        private void Empty(StripPart part)
        {
            part.Panel.Children.Clear();
            part.Later.Clear();
            part.More = false;
            if (open.Contains(part))
            {
                Arrange();
            }
        }

        private async void Begin(StripTab owner, StripPart part)
        {
            await Load(owner, part); // never throws
        }

        private static TextBlock Note(string text)
        {
            var note = Ui.Muted(text);
            note.TextWrapping = TextWrapping.Wrap;
            note.MaxWidth = 230;
            note.Margin = new Thickness(6, 8, 12, 8);
            note.VerticalAlignment = VerticalAlignment.Top;
            return note;
        }

        /// <summary>A search changed: anything but pictures is told behind the pictures, so it takes no room in front of them.</summary>
        private void Set(StripPart part, PartState state, string problem = null)
        {
            part.State = state;
            part.Problem = problem;
            if (state != PartState.Shown)
            {
                Empty(part);
            }

            ShowNotes();
        }

        private void AddNote(string text, string button, Action<Button> click)
        {
            var box = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            var note = Note(text);
            box.Children.Add(note);
            if (button != null)
            {
                note.Margin = new Thickness(6, 8, 12, 4);
                var press = new Button { Content = button, Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 12, 8) };
                press.Click += delegate { click(press); };
                box.Children.Add(press);
            }

            notes.Children.Add(box);
        }

        private static string Titles(IEnumerable<StripPart> parts)
        {
            return string.Join(", ", parts.Select(p => p.Title).Distinct().ToArray());
        }

        private void ShowNotes()
        {
            notes.Children.Clear();
            var now = tabs[tab];
            var waiting = open.Where(p => p.State == PartState.Searching).ToList();
            if (waiting.Count > 0)
            {
                AddNote("Searching " + Titles(waiting) + "...", null, null);
            }

            // one entry for a site, also when it has two searches (Steam and its screenshots)
            foreach (var one in open.Where(p => p.State == PartState.OtherGames).GroupBy(p => p.Site))
            {
                var part = one.First();
                AddNote(ImageSources.SiteName(part.Site) + " only has games with other names.", "Show Them...", at => MatchMenu(part, at));
            }

            foreach (var one in open.Where(p => p.State == PartState.Hidden).GroupBy(p => p.Site))
            {
                var site = one.Key;
                AddNote(ImageSources.SiteName(site) + " is hidden for this game.", "Show", delegate { Show(site); });
            }

            foreach (var one in open.Where(p => p.State == PartState.NeedsKey).GroupBy(p => p.Site))
            {
                var site = one.Key;
                AddNote(ImageSources.SiteName(site) + " needs a key first.", "Set Up...", delegate
                {
                    sources.Setup(site);
                    if (sources.IsReady(site))
                    {
                        Again(p => p.Site == site, false);
                    }
                });
            }

            foreach (var one in open.Where(p => p.State == PartState.Failed))
            {
                var part = one;
                AddNote(part.Title + ": " + part.Problem, "Try Again", delegate { Again(p => p == part, true); });
            }

            var empty = open.Where(p => p.State == PartState.Nothing).ToList();
            if (empty.Count > 0)
            {
                var all = empty.Count == open.Count;
                AddNote((all ? "Nothing found" : "Nothing from " + Titles(empty)) + (empty.All(p => p.Style != null && p.Style != "no_logo") ? " in this style." : ".") +
                    (all ? " Search... tries another name." : string.Empty), null, null);
            }

            if (group == 3 && now.Skipped.Count > 0)
            {
                AddNote("Not searched (no key or database): " + string.Join(", ", now.Skipped.Select(p => ImageSources.SiteName(p)).ToArray()) +
                    ". Keys are in the Toolkit's Settings.", null, null);
            }
        }

        // ------------------------------------------------------------ the wrong game

        private void Hide(ImageSite site)
        {
            choices.Hidden.Add(site);
            Util.Log("Picture strip: " + ImageSources.SiteName(site) + " hidden for " + game.Name);
            Again(p => p.Site == site, false);
        }

        private void Show(ImageSite site)
        {
            choices.Hidden.Remove(site);
            Again(p => p.Site == site, false);
        }

        private void Use(ImageSite site, RemoteGame match)
        {
            choices.Hidden.Remove(site);
            choices.Matches[site] = match.Id;
            Util.Log("Picture strip: " + ImageSources.SiteName(site) + " match for " + game.Name + " set to " + match.Name);
            Again(p => p.Site == site, false);
        }

        /// <summary>The games a source found, to choose the right one, and a way to hide the source.</summary>
        private void MatchMenu(StripPart part, UIElement at)
        {
            var site = part.Site;
            var menu = new ContextMenu();
            Action<string, bool, Action> add = (text, ticked, run) =>
            {
                var line = new MenuItem { Header = new TextBlock { Text = (ticked ? "\u2713  " : string.Empty) + text } }; // a text block, so "_" stays as it is
                line.Click += delegate { run(); };
                menu.Items.Add(line);
            };
            if (part.State != PartState.Hidden)
            {
                add("Hide " + ImageSources.SiteName(site) + " for This Game", false, () => Hide(site));
            }

            var found = (part.Found ?? new List<RemoteGame>()).Take(15).ToList();
            if (found.Count > 0)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(new MenuItem { Header = "Show Pictures Of", IsEnabled = false });
                foreach (var one in found)
                {
                    var match = one;
                    add(match.Name, part.State == PartState.Shown && match == part.Match, () => Use(site, match));
                }
            }

            Look.Dress(menu);
            menu.PlacementTarget = at;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        /// <summary>Searches a source and shows its pictures. Problems are shown in the strip.</summary>
        private async Task Load(StripTab owner, StripPart part)
        {
            part.Started = true;
            var mine = ++part.Version;
            Func<bool> current = () => !closed && part.Version == mine;
            try
            {
                if (choices.Hidden.Contains(part.Site))
                {
                    Set(part, PartState.Hidden);
                    return;
                }

                if (!sources.IsReady(part.Site))
                {
                    Set(part, PartState.NeedsKey);
                    return;
                }

                Set(part, PartState.Searching);
                if (part.Found == null)
                {
                    var found = await sources.Search(part.Site, game, name, part.Kind);
                    if (!current())
                    {
                        return;
                    }

                    part.Found = found;
                }

                if (part.Found.Count == 0)
                {
                    Set(part, PartState.Nothing);
                    return;
                }

                string wanted;
                choices.Matches.TryGetValue(part.Site, out wanted);
                part.Match = part.Found.FirstOrDefault(g => g.Id == wanted) ?? ImageParsing.Matching(part.Found, name);
                if (part.Match == null)
                {
                    Set(part, PartState.OtherGames);
                    return;
                }

                part.Page = 0;
                part.Seen.Clear();
                var images = part.Site == ImageSite.SteamGridDb || part.Community
                    ? await PageOf(part, 0)
                    : await sources.Images(part.Site, part.Match, part.Kind);
                if (!current())
                {
                    return;
                }

                if (images == null || images.Count == 0)
                {
                    Set(part, PartState.Nothing);
                    return;
                }

                Empty(part);
                Set(part, PartState.Shown);
                var adding = Add(owner, part, part.Panel, images, current);
                if (part.More && open.Contains(part))
                {
                    Arrange(); // for the button
                }

                var any = await adding;
                if (current() && !any)
                {
                    Set(part, PartState.Nothing);
                }
            }
            catch (Exception ex)
            {
                if (current())
                {
                    Util.Log("Picture strip: " + part.Title + " failed for " + game.Name + ": " + ex.Message);
                    Set(part, PartState.Failed, ex.Message);
                }
            }
        }

        /// <summary>A page (from 0) of a source that has pages.</summary>
        private async Task<List<RemoteImage>> PageOf(StripPart part, int page)
        {
            if (!part.Community)
            {
                return await sources.SgdbPage(part.Match, part.Kind, part.Style, page);
            }

            var shots = await CommunityShots.Page(part.Match.Id, page + 1);
            return shots.Where(s => part.Seen.Add(s.Full)).ToList();
        }

        private async Task<bool> Add(StripTab owner, StripPart part, Panel into, List<RemoteImage> images, Func<bool> current)
        {
            part.More = part.Community ? images.Count > 0 : part.Site == ImageSite.SteamGridDb && images.Count >= ImageParsing.SgdbPageSize;
            var tasks = images.Select(i => AddOne(owner, part, into, i, current)).ToList();
            var results = await Task.WhenAll(tasks);
            return results.Any(r => r);
        }

        /// <summary>One small picture: an empty frame at first, filled when its thumbnail arrives, removed if it has none.</summary>
        private async Task<bool> AddOne(StripTab owner, StripPart part, Panel into, RemoteImage image, Func<bool> current)
        {
            var big = tall || (wrap && part.Kind == ImageKind.Cover);
            // beside a cover: two columns; under a wide picture: one row that fills the strip
            var logo = part.Kind == ImageKind.Logo;
            var tallest = tall ? (logo ? LogoTall : 240.0) : big ? 129.0 : wrap ? 68.0 : 98.0;
            var widest = tall ? 160.0 : big ? 168.0 : wrap ? 225.0 : 310.0;
            var picture = new Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            var button = new Button { Style = thumbStyle, Content = picture, Width = part.Kind == ImageKind.Cover ? tallest * 2 / 3 : 142, Height = tallest };
            if (part.Kind == ImageKind.Logo)
            {
                button.Background = Checks(); // shows both white and black logos
            }

            var caption = Ui.Muted(part.Title);
            caption.FontSize = 11;
            caption.TextWrapping = TextWrapping.NoWrap;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            caption.Margin = new Thickness(0, 3, 0, 0);
            var item = new StackPanel { Margin = new Thickness(0, 0, 10, 8), VerticalAlignment = VerticalAlignment.Top };
            item.Children.Add(button);
            item.Children.Add(caption);
            into.Children.Add(item);
            var about = "\nGame: " + part.Match.Name + "\nRight-click if it's the wrong game.";
            item.ToolTip = part.Title + about;
            item.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                MatchMenu(part, item);
            };

            Action<int, int> showSize = (w, h) =>
            {
                image.Width = w;
                image.Height = h;
                var small = owner.Target != null && ImageSize.TooSmall(w, h, owner.Target[0], owner.Target[1]);
                caption.Text = part.Title + " \u00B7 " + ImageSize.Text(w, h);
                if (small)
                {
                    caption.Foreground = new SolidColorBrush(Ui.Warn);
                }

                item.ToolTip = part.Title + ", " + ImageSize.Text(w, h) +
                    (string.IsNullOrEmpty(image.Label) ? string.Empty : "\n" + image.Label) +
                    (small ? "\nSmaller than where it's used, so it would look blurry." : string.Empty) +
                    (part.Site == ImageSite.Rawg ? "\nPictures from RAWG (rawg.io)." : string.Empty) + about;
            };

            button.Click += async delegate { await Choose(owner, part, image, button, caption); };

            BitmapSource thumb = null;
            int[] dims = null;
            await gate.WaitAsync();
            try
            {
                if (current())
                {
                    var bytes = await ImageSources.Download(image.Thumb);
                    if (bytes != null && image.Thumb == image.Full)
                    {
                        dims = ImageSize.Read(bytes);
                        full[image.Full] = bytes;
                    }

                    thumb = ImagePicker.Thumb(bytes);
                    if (thumb == null && image.Fallback != null && image.Fallback != image.Thumb)
                    {
                        thumb = ImagePicker.Thumb(await ImageSources.Download(image.Fallback));
                    }

                    if (thumb == null && image.Full != image.Thumb)
                    {
                        bytes = await ImageSources.Download(image.Full);
                        thumb = ImagePicker.Thumb(bytes);
                        if (thumb != null)
                        {
                            full[image.Full] = bytes;
                            dims = ImageSize.Read(bytes);
                        }
                    }
                }
            }
            finally
            {
                gate.Release();
            }

            if (thumb == null || !current())
            {
                into.Children.Remove(item);
                return false;
            }

            var fit = Math.Min(widest / thumb.PixelWidth, tallest / thumb.PixelHeight);
            button.Width = Math.Max(40, Math.Round(thumb.PixelWidth * fit) + 4);
            // a logo's frame always fills its row, however wide and low the logo is
            button.Height = logo && !(wrap && !tall) ? tallest + 4 : Math.Max(24, Math.Round(thumb.PixelHeight * fit) + 4);
            item.Width = Math.Max(button.Width, big ? 86 : 110);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            picture.Stretch = Stretch.Uniform;
            picture.Source = thumb;

            if (image.Width > 0 && image.Height > 0)
            {
                showSize(image.Width, image.Height);
                return true;
            }

            if (dims == null)
            {
                // read the size from the start of the full file
                await probeGate.WaitAsync();
                try
                {
                    dims = current() ? await ImageSize.Probe(image.Full) : null;
                }
                finally
                {
                    probeGate.Release();
                }
            }

            if (dims != null)
            {
                showSize(dims[0], dims[1]);
            }

            return true;
        }

        /// <summary>Downloads the full picture and hands it over. Only the last click counts.</summary>
        private async Task Choose(StripTab owner, StripPart part, RemoteImage image, Button button, TextBlock caption)
        {
            var mine = ++clicks;
            var text = caption.Text;
            caption.Text = "Downloading...";
            string file = null;
            string problem = null;
            try
            {
                byte[] bytes;
                if (!full.TryGetValue(image.Full, out bytes))
                {
                    bytes = await ImageSources.Download(image.Full);
                    if (bytes == null && image.Fallback != null)
                    {
                        bytes = await ImageSources.Download(image.Fallback);
                    }
                }

                if (closed || mine != clicks)
                {
                    caption.Text = text;
                    return;
                }

                if (bytes == null)
                {
                    problem = "Couldn't download it";
                }
                else
                {
                    var into = Path.Combine(folder, part.Kind.ToString());
                    Directory.CreateDirectory(into);
                    var png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
                    file = Util.FreePath(into, Util.SafeFileName(part.Title), png ? ".png" : ".jpg");
                    File.WriteAllBytes(file, bytes);
                }
            }
            catch (Exception ex)
            {
                Util.Log("Picture strip: " + image.Full + " failed: " + ex.Message);
                problem = "Couldn't save it";
            }

            if (problem != null)
            {
                caption.Text = problem;
                return;
            }

            caption.Text = text;
            Unmark(tabs.IndexOf(owner));
            button.Tag = Look.Selected;
            owner.Chosen = button;
            Util.Log("Picked a " + part.Kind + " for " + game.Name + " from " + part.Title + ": " + image.Full);
            owner.Use(file, part.Title);
        }

        private void FromFile()
        {
            var chosen = api.Dialogs.SelectFile("Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.ico");
            if (!string.IsNullOrEmpty(chosen))
            {
                Unmark(tab);
                tabs[tab].Use(chosen, Path.GetFileName(chosen));
            }
        }

        private static Brush Checks()
        {
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brushes.Gray, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            var squares = new GeometryGroup();
            squares.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8)));
            squares.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
            group.Children.Add(new GeometryDrawing(Brushes.DimGray, null, squares));
            var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
            brush.Freeze();
            return brush;
        }

        // ------------------------------------------------------------ another name, another match, the web

        private void OpenSearch(UIElement at)
        {
            searchBody.Children.Clear();
            searchBody.Children.Add(Ui.Bold("Game Name"));
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var go = new Button { Content = "Search", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0), Tag = Look.Primary };
            DockPanel.SetDock(go, Dock.Right);
            row.Children.Add(go);
            var box = Dlg.Field(new TextBox { Text = name });
            row.Children.Add(box);
            searchBody.Children.Add(row);
            Action run = () =>
            {
                search.IsOpen = false;
                NewName(box.Text.Trim());
            };
            go.Click += delegate { run(); };
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    run();
                }
            };

            // the games each source found: another one can be chosen, or none
            var seen = new HashSet<ImageSite>();
            var now = tabs[tab];
            foreach (var part in open)
            {
                if (part.Found == null || part.Found.Count == 0 || !seen.Add(part.Site))
                {
                    continue;
                }

                if (seen.Count == 1)
                {
                    var wrong = Ui.Bold("Wrong Game?");
                    wrong.Margin = new Thickness(0, 14, 0, 0);
                    searchBody.Children.Add(wrong);
                }

                var site = part.Site;
                var found = part.Found;
                var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                var label = Ui.Muted(ImageSources.SiteName(site));
                label.Width = 96;
                label.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(label);
                var rows = new List<string> { "None (Hidden)" };
                rows.AddRange(found.Select(g => g.Name));
                var shown = part.State == PartState.Hidden || part.State == PartState.OtherGames ? 0 : found.IndexOf(part.Match) + 1;
                var list = new ComboBox { ItemsSource = rows, SelectedIndex = shown };
                list.SelectionChanged += delegate
                {
                    if (list.SelectedIndex == 0)
                    {
                        Hide(site);
                    }
                    else if (list.SelectedIndex > 0)
                    {
                        Use(site, found[list.SelectedIndex - 1]);
                    }
                };
                line.Children.Add(list);
                searchBody.Children.Add(line);
            }

            var web = new Button { Content = "Search the Web", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            web.ToolTip = "Opens an image search in your browser. Copy or drag a picture back into this window.";
            web.Click += delegate
            {
                search.IsOpen = false;
                ImageInput.SearchWeb(box.Text.Trim().Length > 0 ? box.Text.Trim() : game.Name, now.Kind);
            };
            searchBody.Children.Add(web);

            search.PlacementTarget = at;
            search.IsOpen = true;
            box.Focus();
            box.SelectAll();
        }

        private void NewName(string text)
        {
            name = text.Length == 0 ? game.Name : text;
            choices = name == game.Name ? Remembered() : new Choices(); // a game's own choices don't fit another name
            Again(p => true, true);
        }

        /// <summary>Loads the opened parts again; the ones not on screen wait until they are shown.</summary>
        private void Again(Func<StripPart, bool> which, bool newSearch)
        {
            foreach (var one in tabs)
            {
                foreach (var part in one.Steam.Concat(one.Sgdb).Concat(one.Others ?? new List<StripPart>()).Where(which))
                {
                    part.Version++;
                    part.Started = false;
                    part.State = PartState.Searching;
                    if (newSearch)
                    {
                        part.Found = null;
                    }
                }
            }

            OpenGroup(group);
        }
    }
}
