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
    /// <summary>One search in the strip: a site, the kind of picture, and what it found.</summary>
    internal class StripPart
    {
        public ImageSite Site;
        public ImageKind Kind;
        public string Title;
        public string Style; // SteamGridDB only; null = all
        public bool OwnGroupOnly; // not shown under All

        // filled in by the strip
        public readonly WrapPanel Panel = new WrapPanel();
        public List<RemoteGame> Found;
        public RemoteGame Match;
        public int Version;
        public int Page;
        public bool Started;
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
        private readonly bool tall;
        private readonly List<StripTab> tabs;
        private readonly StackPanel host;
        private readonly ScrollViewer scroll;
        private readonly ComboBox styles = new ComboBox { Width = 130, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        private readonly Panel tail;
        private readonly List<Button> tabButtons = new List<Button>();
        private readonly SemaphoreSlim gate = new SemaphoreSlim(6);
        private readonly SemaphoreSlim probeGate = new SemaphoreSlim(4);
        private readonly Dictionary<string, byte[]> full = new Dictionary<string, byte[]>(); // full pictures already downloaded for a thumbnail
        private readonly Dictionary<ImageSite, string> matches = new Dictionary<ImageSite, string>(); // another match chosen for a site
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

        public readonly Border Root;

        public PictureStrip(IPlayniteAPI api, ImageSources sources, Game game, string folder, bool tall, List<StripTab> tabs)
        {
            this.api = api;
            this.sources = sources;
            this.game = game;
            this.folder = folder;
            this.tall = tall;
            this.tabs = tabs;
            name = game.Name;

            host = new StackPanel { Orientation = tall ? Orientation.Vertical : Orientation.Horizontal };
            scroll = new ScrollViewer
            {
                Content = host,
                Focusable = false,
                HorizontalScrollBarVisibility = tall ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = tall ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 8, 0, 0)
            };
            if (!tall)
            {
                scroll.Height = 126; // one row, so the big picture doesn't jump while pictures load
                scroll.PreviewMouseWheel += (s, e) =>
                {
                    scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
                    e.Handled = true;
                };
            }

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
            if (tall)
            {
                tail.Children.Add(file);
                Button more = null;
                var entries = new List<Tuple<string, Action>> { Tuple.Create("Search...", (Action)(() => OpenSearch(more))) };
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
        }

        private void OpenGroup(int which)
        {
            if (which < 0)
            {
                return;
            }

            group = which;
            var now = tabs[tab];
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
                parts.AddRange(now.Steam);
            }

            if (which == 0 || which == 2)
            {
                parts.AddRange(now.Sgdb.Where(p => which == 2 || !p.OwnGroupOnly));
            }

            if (now.Others != null && (which == 0 || which == 3))
            {
                parts.AddRange(now.Others);
            }

            foreach (var old in host.Children.OfType<Panel>().ToList())
            {
                host.Children.Remove(old);
            }

            host.Children.Clear();
            foreach (var part in parts)
            {
                host.Children.Add(part.Panel);
            }

            if (which == 3 && now.Skipped.Count > 0)
            {
                host.Children.Add(Note("Not searched (no key or database): " +
                    string.Join(", ", now.Skipped.Select(s => ImageSources.SiteName(s)).ToArray()) + ". Keys are in the Toolkit's Settings."));
            }

            scroll.ScrollToHome();
            scroll.ScrollToLeftEnd();
            foreach (var part in parts.Where(p => !p.Started).ToList())
            {
                Begin(now, part);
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

        private static void Say(StripPart part, string text)
        {
            part.Panel.Children.Clear();
            part.Panel.Children.Add(Note(part.Title + ": " + text));
        }

        /// <summary>Searches a source and shows its pictures. Problems are shown in the strip.</summary>
        private async Task Load(StripTab owner, StripPart part)
        {
            part.Started = true;
            var mine = ++part.Version;
            Func<bool> current = () => !closed && part.Version == mine;
            try
            {
                if (!sources.IsReady(part.Site))
                {
                    Say(part, "needs a key first.");
                    var setup = new Button { Content = "Set Up...", Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 12, 0) };
                    setup.Click += delegate
                    {
                        sources.Setup(part.Site);
                        if (sources.IsReady(part.Site))
                        {
                            Begin(owner, part);
                        }
                    };
                    part.Panel.Children.Add(setup);
                    return;
                }

                Say(part, "searching...");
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
                    Say(part, "nothing found. Search... tries another name.");
                    return;
                }

                string wanted;
                matches.TryGetValue(part.Site, out wanted);
                part.Match = part.Found.FirstOrDefault(g => g.Id == wanted) ?? part.Found[0];
                part.Page = 0;
                var images = part.Site == ImageSite.SteamGridDb
                    ? await sources.SgdbPage(part.Match, part.Kind, part.Style, 0)
                    : await sources.Images(part.Site, part.Match, part.Kind);
                if (!current())
                {
                    return;
                }

                if (images == null || images.Count == 0)
                {
                    Say(part, "no pictures for " + part.Match.Name + (part.Style == null ? "." : " in this style."));
                    return;
                }

                part.Panel.Children.Clear();
                var any = await Add(owner, part, images, current);
                if (current() && !any)
                {
                    Say(part, "no pictures could be loaded.");
                }
            }
            catch (Exception ex)
            {
                if (current())
                {
                    Say(part, ex.Message);
                }
            }
        }

        private async Task<bool> Add(StripTab owner, StripPart part, List<RemoteImage> images, Func<bool> current)
        {
            var tasks = images.Select(i => AddOne(owner, part, i, current)).ToList();
            if (part.Site == ImageSite.SteamGridDb && images.Count >= ImageParsing.SgdbPageSize)
            {
                var more = new Button { Content = "Load More", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(4, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center };
                part.Panel.Children.Add(more);
                more.Click += async delegate
                {
                    more.IsEnabled = false;
                    try
                    {
                        var next = await sources.SgdbPage(part.Match, part.Kind, part.Style, part.Page + 1);
                        if (!current())
                        {
                            return;
                        }

                        part.Page++;
                        part.Panel.Children.Remove(more);
                        await Add(owner, part, next, current);
                    }
                    catch (Exception ex)
                    {
                        more.Content = "Try Again";
                        more.ToolTip = ex.Message;
                        more.IsEnabled = true;
                    }
                };
            }

            var results = await Task.WhenAll(tasks);
            return results.Any(r => r);
        }

        /// <summary>One small picture: an empty frame at first, filled when its thumbnail arrives, removed if it has none.</summary>
        private async Task<bool> AddOne(StripTab owner, StripPart part, RemoteImage image, Func<bool> current)
        {
            var tallest = tall ? 129.0 : 68.0;
            var widest = tall ? 168.0 : 225.0;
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
            part.Panel.Children.Add(item);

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
                    (part.Site == ImageSite.Rawg ? "\nPictures from RAWG (rawg.io)." : string.Empty);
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
                part.Panel.Children.Remove(item);
                return false;
            }

            var fit = Math.Min(widest / thumb.PixelWidth, tallest / thumb.PixelHeight);
            button.Width = Math.Max(40, Math.Round(thumb.PixelWidth * fit) + 4);
            button.Height = Math.Max(24, Math.Round(thumb.PixelHeight * fit) + 4);
            item.Width = Math.Max(button.Width, tall ? 86 : 110);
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

            // sources that found more than one game
            var seen = new HashSet<ImageSite>();
            var now = tabs[tab];
            foreach (var part in now.Steam.Concat(now.Sgdb).Concat(now.Others ?? new List<StripPart>()))
            {
                if (part.Found == null || part.Found.Count < 2 || !seen.Add(part.Site))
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
                var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                var label = Ui.Muted(ImageSources.SiteName(site));
                label.Width = 96;
                label.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(label);
                var list = new ComboBox { ItemsSource = part.Found, SelectedItem = part.Match };
                list.SelectionChanged += delegate
                {
                    var match = list.SelectedItem as RemoteGame;
                    if (match != null)
                    {
                        matches[site] = match.Id;
                        Again(p => p.Site == site, false);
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
            matches.Clear();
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
