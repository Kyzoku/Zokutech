using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>One website the Search page can open: its group, button name, search address (%s = the game's name), the domain that counts as "already linked" and an optional icon file.</summary>
    internal class SearchSite
    {
        public string Group;
        public string Name;
        public string Url;
        public string Match;
        public string Icon; // file name inside the SearchIcons folder
    }

    /// <summary>
    /// The Search page of the Toolkit window: site buttons that open a web search for a game. Click opens one site,
    /// Ctrl+click ticks several for Open Selected. Sites the picked game already links are hidden (Show Linked brings them back).
    /// The site list is editable and kept in search-sites.json; icons are copies kept in the SearchIcons folder, so no site is visited to get one.
    /// </summary>
    internal class SearchWindow
    {
        private readonly IPlayniteAPI api;
        private readonly string file;
        private readonly string iconDir;

        /// <summary>Set by the right-click menu: the game the page should open with.</summary>
        public Game Pending;

        private Game currentGame;
        private string currentName = string.Empty;
        private readonly HashSet<string> selected = new HashSet<string>();

        public SearchWindow(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
            file = Path.Combine(dataPath, "search-sites.json");
            iconDir = Path.Combine(dataPath, "SearchIcons");
        }

        private static SearchSite Site(string group, string name, string url, string match)
        {
            return new SearchSite { Group = group, Name = name, Url = url, Match = match, Icon = string.Empty };
        }

        public static List<SearchSite> Defaults()
        {
            return new List<SearchSite>
            {
                Site("Info", "IGDB", "https://www.igdb.com/search?utf8=%E2%9C%93&q=%s", "igdb.com"),
                Site("Info", "PCGamingWiki", "https://pcgamingwiki.com/w/index.php?search=%s", "pcgamingwiki.com"),
                Site("Info", "HowLongToBeat", "https://howlongtobeat.com/?q=%s", "howlongtobeat.com"),
                Site("Info", "Steam Store", "https://store.steampowered.com/search/?term=%s", "store.steampowered.com"),
                Site("Art", "SteamGridDB", "https://steamgriddb.com/search/grids?term=%s", "steamgriddb.com"),
                Site("Mods", "Nexus Mods", "https://www.nexusmods.com/games?keyword=%s&sort=downloads", "nexusmods.com"),
                Site("Mods", "ModDB", "https://www.moddb.com/search?q=%s", "moddb.com"),
                Site("Wiki", "Fandom", "https://community.fandom.com/wiki/Special:Search?query=%s&scope=cross-wiki", "fandom.com")
            };
        }

        private List<SearchSite> Load()
        {
            try
            {
                if (File.Exists(file))
                {
                    var list = JsonConvert.DeserializeObject<List<SearchSite>>(Util.ReadText(file));
                    if (list != null && list.Count > 0)
                    {
                        return list;
                    }
                }
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't read search-sites.json: " + ex.Message);
            }

            return Defaults();
        }

        private void Save(List<SearchSite> sites)
        {
            try
            {
                Util.WriteText(file, JsonConvert.SerializeObject(sites, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't save search-sites.json: " + ex.Message);
            }

            // icon copies no site uses any more
            try
            {
                if (Directory.Exists(iconDir))
                {
                    var used = new HashSet<string>(sites.Where(s => !string.IsNullOrEmpty(s.Icon)).Select(s => s.Icon), StringComparer.OrdinalIgnoreCase);
                    foreach (var path in Directory.GetFiles(iconDir))
                    {
                        if (!used.Contains(Path.GetFileName(path)))
                        {
                            File.Delete(path);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't tidy SearchIcons: " + ex.Message);
            }
        }

        private ImageSource IconImage(string iconFile)
        {
            if (string.IsNullOrEmpty(iconFile))
            {
                return null;
            }

            try
            {
                var path = Path.Combine(iconDir, iconFile);
                if (!File.Exists(path))
                {
                    return null;
                }

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad; // reads the file now, so it isn't left locked
                bitmap.DecodePixelHeight = 48;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't read icon " + iconFile + ": " + ex.Message);
                return null;
            }
        }

        private static string HostOf(string url)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Replace("%s", "x"), UriKind.Absolute, out uri) || string.IsNullOrEmpty(uri.Host))
            {
                return null;
            }

            var host = uri.Host.ToLowerInvariant();
            return host.StartsWith("www.") ? host.Substring(4) : host;
        }

        private static bool IsLinked(Game game, SearchSite site)
        {
            if (game == null || game.Links == null)
            {
                return false;
            }

            var match = string.IsNullOrWhiteSpace(site.Match) ? HostOf(site.Url) : site.Match.Trim().ToLowerInvariant();
            if (match == null)
            {
                return false;
            }

            foreach (var link in game.Links)
            {
                var host = link == null ? null : HostOf(link.Url);
                if (host != null && (host == match || host.EndsWith("." + match)))
                {
                    return true;
                }
            }

            return false;
        }

        private static string AddressFor(SearchSite site, string name)
        {
            name = Util.LookupName(name);
            if (site.Url.IndexOf("howlongtobeat.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // HowLongToBeat finds nothing when the name has a colon
                name = System.Text.RegularExpressions.Regex.Replace(name.Replace(":", " "), @"\s+", " ").Trim();
            }

            return site.Url.Replace("%s", Uri.EscapeDataString(name));
        }

        private static void OpenAddress(string address)
        {
            try
            {
                Util.Log("Search: " + address);
                System.Diagnostics.Process.Start(address);
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't open " + address + ": " + ex.Message);
            }
        }

        private object ButtonContent(SearchSite site, bool linked)
        {
            var image = IconImage(site.Icon);
            if (image == null && !linked)
            {
                return site.Name;
            }

            // a site the game already links is dimmer and ends with a green check mark
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (image != null)
            {
                row.Children.Add(new Image { Source = image, Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = linked ? 0.4 : 1 });
            }

            row.Children.Add(new TextBlock { Text = site.Name, VerticalAlignment = VerticalAlignment.Center, Opacity = linked ? 0.4 : 1 });
            if (linked)
            {
                row.Children.Add(new TextBlock { Text = "\u2713", Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80)), FontWeight = FontWeights.Bold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "This game already links this site." });
            }

            return row;
        }

        /// <summary>The Search page for the Toolkit window.</summary>
        public UIElement Page()
        {
            var sites = Load();
            if (Pending != null)
            {
                currentGame = Pending;
                currentName = Pending.Name ?? string.Empty;
                Pending = null;
                selected.Clear();
            }

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- the top tile: which game
            var top = new DockPanel();
            var pickBtn = new Button { Content = "Pick Game...", Margin = new Thickness(8, 0, 0, 0), Focusable = false };
            var clearBtn = new Button { Content = "Clear", Margin = new Thickness(8, 0, 0, 0), Focusable = false };
            var nameBox = Dlg.Field(new TextBox { Text = currentName });
            DockPanel.SetDock(pickBtn, Dock.Right);
            DockPanel.SetDock(clearBtn, Dock.Right);
            top.Children.Add(pickBtn);
            top.Children.Add(clearBtn);
            top.Children.Add(nameBox);
            var topTile = Dlg.Tile(top, new Thickness(14, 12, 14, 12));
            topTile.Margin = new Thickness(0, 0, 0, 14);
            Grid.SetRow(topTile, 0);
            root.Children.Add(topTile);

            // ---- the sites tile
            var list = new StackPanel();
            var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var sitesTile = Dlg.Tile(scroll, new Thickness(16, 6, 8, 6));
            Grid.SetRow(sitesTile, 1);
            root.Children.Add(sitesTile);

            // ---- the bottom tile: edit, hint, open
            var note = Ui.Muted(string.Empty);
            note.MaxWidth = double.PositiveInfinity;
            note.VerticalAlignment = VerticalAlignment.Center;
            note.TextWrapping = TextWrapping.NoWrap;
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            note.Margin = new Thickness(12, 0, 12, 0);
            var bar = new DockPanel { LastChildFill = false };
            var openBtn = new Button { Content = "Open Selected (0)", Padding = new Thickness(14, 6, 14, 6), Tag = Look.Primary };
            var editBtn = new Button { Content = "Edit Sites...", HorizontalAlignment = HorizontalAlignment.Left };
            DockPanel.SetDock(openBtn, Dock.Right);
            DockPanel.SetDock(note, Dock.Right);
            DockPanel.SetDock(editBtn, Dock.Left);
            bar.Children.Add(openBtn);
            bar.Children.Add(note);
            bar.Children.Add(editBtn);
            var barTile = Dlg.Tile(bar, new Thickness(14, 10, 14, 10));
            barTile.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(barTile, 2);
            root.Children.Add(barTile);

            // the picked game counts only while the name box still shows its name
            Func<Game> game = () => currentGame != null && string.Equals((currentGame.Name ?? string.Empty).Trim(), nameBox.Text.Trim(), StringComparison.OrdinalIgnoreCase) ? currentGame : null;

            Action rebuild = null;
            rebuild = () =>
            {
                list.Children.Clear();
                var picked = game();
                var visible = new HashSet<string>();
                foreach (var groupName in sites.Select(s => s.Group).Distinct())
                {
                    var members = sites.Where(s => s.Group == groupName).ToList();

                    var header = new TextBlock { Text = groupName.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Tk.MutedBrush, Margin = new Thickness(0, 10, 0, 7) };
                    list.Children.Add(header);
                    var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                    foreach (var site in members)
                    {
                        var current = site;
                        visible.Add(current.Name);
                        var button = new Button
                        {
                            Content = ButtonContent(current, IsLinked(picked, current)),
                            Margin = new Thickness(0, 0, 8, 8),
                            Focusable = false, // so Enter keeps working in the name box after clicking sites
                            ToolTip = "Click to tick. Right-click to open now.",
                            Tag = selected.Contains(current.Name) ? Look.Selected : null
                        };
                        button.Click += delegate
                        {
                            if (!selected.Remove(current.Name))
                            {
                                selected.Add(current.Name);
                            }

                            button.Tag = selected.Contains(current.Name) ? Look.Selected : null;
                            openBtn.Content = "Open Selected (" + selected.Count + ")";
                            openBtn.IsEnabled = selected.Count > 0;
                        };
                        button.PreviewMouseUp += (sender, args) =>
                        {
                            // right-click opens the site at once, with no key held
                            if (args.ChangedButton == MouseButton.Right)
                            {
                                args.Handled = true;
                                OpenAddress(AddressFor(current, nameBox.Text.Trim()));
                            }
                        };
                        wrap.Children.Add(button);
                    }

                    list.Children.Add(wrap);
                }

                selected.IntersectWith(visible);
                openBtn.Content = "Open Selected (" + selected.Count + ")";
                openBtn.IsEnabled = selected.Count > 0;
                note.Text = "Click (Multi-Search)\u2003\u2022\u2003Right-Click (Single Search)\u2003\u2022\u2003\u2713 (Already Linked)";
            };

            nameBox.TextChanged += delegate
            {
                currentName = nameBox.Text;
                rebuild();
            };
            clearBtn.Click += delegate
            {
                currentGame = null;
                nameBox.Text = string.Empty; // redraws through TextChanged
                nameBox.Focus();
            };
            pickBtn.Click += delegate
            {
                var chosen = ChooseGame(Window.GetWindow(root), nameBox.Text.Trim());
                if (chosen != null)
                {
                    currentGame = chosen;
                    nameBox.Text = chosen.Name ?? string.Empty; // redraws through TextChanged
                    rebuild();
                }

                nameBox.Focus();
            };
            Action openTicked = () =>
            {
                var ticked = sites.Where(s => selected.Contains(s.Name)).ToList();
                if (ticked.Count == 0 && sites.Count > 0)
                {
                    ticked.Add(sites[0]); // nothing ticked: the first site in the list is the default
                }

                foreach (var site in ticked)
                {
                    OpenAddress(AddressFor(site, nameBox.Text.Trim()));
                }

                selected.Clear();
                rebuild();
            };
            openBtn.Click += delegate { openTicked(); };
            nameBox.KeyDown += (sender, args) =>
            {
                if (args.Key == Key.Enter)
                {
                    args.Handled = true;
                    openTicked();
                }
            };
            editBtn.Click += delegate
            {
                var edited = Edit(Window.GetWindow(root), sites);
                if (edited != null)
                {
                    sites = edited;
                    Save(sites);
                    selected.Clear();
                    rebuild();
                }
            };

            rebuild();
            root.Loaded += delegate { nameBox.Focus(); }; // Enter works as soon as the page opens
            return root;
        }

        /// <summary>A small window to pick a game from the library by typing part of its name.</summary>
        private Game ChooseGame(Window owner, string start)
        {
            var all = api.Database.Games.OrderBy(g => g.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase).ToList();
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            Look.Apply(window);
            window.Title = "Pick Game";
            window.Width = 460;
            window.Height = 480;
            window.MinWidth = 340;
            window.MinHeight = 300;
            window.ResizeMode = ResizeMode.CanResizeWithGrip;
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowSize.Keep(window, "search-pick-game");

            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var filter = Dlg.Field(new TextBox { Text = start ?? string.Empty, Margin = new Thickness(0, 0, 0, 12) });
            Grid.SetRow(filter, 0);
            root.Children.Add(filter);

            var games = Dlg.Rows(new ListBox { DisplayMemberPath = "Name" });
            var gamesTile = Dlg.Tile(games, new Thickness(4));
            Grid.SetRow(gamesTile, 1);
            root.Children.Add(gamesTile);

            var bar = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            var ok = new Button { Content = "Pick", Tag = Look.Primary, Padding = new Thickness(18, 6, 18, 6) };
            var cancel = new Button { Content = "Cancel", Margin = new Thickness(0, 0, 8, 0) };
            var count = ListTools.CountText();
            DockPanel.SetDock(ok, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            DockPanel.SetDock(count, Dock.Left);
            bar.Children.Add(ok);
            bar.Children.Add(cancel);
            bar.Children.Add(count);
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);

            Action refresh = () =>
            {
                var wanted = filter.Text.Trim();
                var found = all.Where(g => wanted.Length == 0 || (g.Name ?? string.Empty).IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                games.ItemsSource = found.Take(500).ToList();
                count.Text = found.Count > 500 ? "Showing 500 of " + found.Count + ". Type more to narrow it." : found.Count + (found.Count == 1 ? " game" : " games");
                if (found.Count > 0)
                {
                    games.SelectedIndex = 0;
                }
            };

            Game result = null;
            Action accept = () =>
            {
                var g = games.SelectedItem as Game;
                if (g != null)
                {
                    result = g;
                    window.DialogResult = true;
                }
            };
            filter.TextChanged += delegate { refresh(); };
            window.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.OriginalSource is Button)
                {
                    return;
                }

                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    accept();
                }
                else if (e.OriginalSource == filter || filter.IsKeyboardFocusWithin)
                {
                    if (e.Key == Key.Down && games.SelectedIndex < games.Items.Count - 1)
                    {
                        e.Handled = true;
                        games.SelectedIndex++;
                        games.ScrollIntoView(games.SelectedItem);
                    }
                    else if (e.Key == Key.Up && games.SelectedIndex > 0)
                    {
                        e.Handled = true;
                        games.SelectedIndex--;
                        games.ScrollIntoView(games.SelectedItem);
                    }
                }
            };
            games.MouseDoubleClick += delegate { accept(); };
            ok.Click += delegate { accept(); };
            cancel.Click += delegate { window.DialogResult = false; };
            window.Loaded += delegate
            {
                filter.Focus();
                filter.SelectAll();
            };

            refresh();
            window.Content = root;
            window.ShowDialog();
            return result;
        }

        private class EditRow
        {
            public Grid Line;
            public TextBox Group, Name, Url, Match;
            public string Icon = string.Empty;
        }

        private List<SearchSite> Validate(List<EditRow> rows)
        {
            var result = new List<SearchSite>();
            var problems = new List<string>();
            var number = 0;
            foreach (var r in rows)
            {
                number++;
                string group = r.Group.Text.Trim(), name = r.Name.Text.Trim(), url = r.Url.Text.Trim(), match = r.Match.Text.Trim();
                if (group.Length == 0 && name.Length == 0 && url.Length == 0 && match.Length == 0)
                {
                    continue; // an empty line is ignored
                }

                if (group.Length == 0 || name.Length == 0)
                {
                    problems.Add("Line " + number + ": needs a Group and a Name.");
                }
                else if (!Util.IsUrl(url) || !url.Contains("%s"))
                {
                    problems.Add("Line " + number + ": the address must start with http:// or https:// and contain %s.");
                }
                else if (result.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    problems.Add("Line " + number + ": the name " + name + " is used twice.");
                }
                else
                {
                    var site = Site(group, name, url, match);
                    site.Icon = r.Icon ?? string.Empty;
                    result.Add(site);
                }
            }

            if (problems.Count > 0)
            {
                api.Dialogs.ShowErrorMessage(string.Join("\n", problems.ToArray()), "Search Sites");
                return null;
            }

            if (result.Count == 0)
            {
                api.Dialogs.ShowErrorMessage("Add at least one site.", "Search Sites");
                return null;
            }

            return result;
        }

        /// <summary>The Edit Sites dialog: one line of fields per site. Returns the new list, or null if cancelled.</summary>
        private List<SearchSite> Edit(Window owner, List<SearchSite> sites)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            Look.Apply(window);
            window.Title = "Edit Search Sites";
            window.Width = 1240;
            window.Height = 460;
            window.MinWidth = 1000;
            window.MinHeight = 280;
            window.ResizeMode = ResizeMode.CanResizeWithGrip;
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowSize.Keep(window, "search-sites-edit");

            var root = new Grid { Margin = new Thickness(16) };
            Grid.SetIsSharedSizeScope(root, true); // the Icon column is as wide as its buttons need, the same on every line
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var note = Ui.Muted("Use the arrows to reorder buttons. Put %s in an address where the game's name goes. Leave Domain To Match empty to use the address's own domain.");
            note.MaxWidth = double.PositiveInfinity;
            note.Margin = new Thickness(0, 0, 0, 12);
            Grid.SetRow(note, 0);
            root.Children.Add(note);

            // the address column fits the longest address plus a couple of characters; a longer one gets a tooltip
            Func<string, double> textWidth = text => new FormattedText(text ?? string.Empty, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(window.FontFamily, window.FontStyle, window.FontWeight, window.FontStretch), window.FontSize, Brushes.Black).Width;
            var longest = sites.Count == 0 ? 300.0 : sites.Max(site => textWidth(site.Url));
            var addressWidth = Math.Max(300.0, Math.Min(longest + 50 + textWidth("mm"), 560.0));

            Func<Grid> newGrid = () =>
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(212) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(addressWidth) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(215) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "IconCol" });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "MoveCol" });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
                return g;
            };

            var head = newGrid();
            var labels = new[] { "Group", "Name", "Search Address", "Domain To Match", "Icon" };
            for (var i = 0; i < labels.Length; i++)
            {
                var l = Dlg.ColumnTitle(labels[i]);
                if (i == 4)
                {
                    l.Margin = new Thickness(4, 0, 0, 0);
                }

                Grid.SetColumn(l, i);
                head.Children.Add(l);
            }

            var headLine = new Border { BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 8), Margin = new Thickness(0, 0, 0, 8), Child = head };

            var rows = new List<EditRow>();
            var panel = new StackPanel();
            var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            // the titles keep in line with the fields, with or without a scroll bar
            scroll.ScrollChanged += delegate
            {
                head.Margin = new Thickness(0, 0, scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? SystemParameters.VerticalScrollBarWidth : 0, 0);
            };
            var inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(headLine, 0);
            Grid.SetRow(scroll, 1);
            inner.Children.Add(headLine);
            inner.Children.Add(scroll);
            var tableTile = Dlg.Tile(inner, new Thickness(12, 10, 0, 6));
            Grid.SetRow(tableTile, 1);
            Grid.SetRowSpan(tableTile, 2);
            root.Children.Add(tableTile);

            Action<SearchSite> addRow = site =>
            {
                var row = new EditRow { Line = newGrid() };
                row.Line.Margin = new Thickness(0, 0, 0, 6);
                Func<string, int, TextBox> field = (text, col) =>
                {
                    var b = Dlg.Field(new TextBox { Text = text ?? string.Empty, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 6, 0) });
                    Grid.SetColumn(b, col);
                    row.Line.Children.Add(b);
                    if (col == 2 || col == 3)
                    {
                        // the full text shows as a tooltip only when the box is too narrow for it
                        b.ToolTip = b.Text;
                        b.TextChanged += delegate { b.ToolTip = b.Text; };
                        b.ToolTipOpening += delegate(object tipSender, ToolTipEventArgs tipArgs)
                        {
                            var wide = new FormattedText(b.Text ?? string.Empty, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                                new Typeface(b.FontFamily, b.FontStyle, b.FontWeight, b.FontStretch), b.FontSize, Brushes.Black).Width;
                            if (b.ActualWidth <= 0 || wide <= b.ActualWidth - 38)
                            {
                                tipArgs.Handled = true;
                            }
                        };
                    }

                    return b;
                };
                row.Group = field(site == null ? null : site.Group, 0);
                row.Name = field(site == null ? null : site.Name, 1);
                row.Url = field(site == null ? null : site.Url, 2);
                row.Match = field(site == null ? null : site.Match, 3);
                row.Icon = site == null || site.Icon == null ? string.Empty : site.Icon;

                var iconCell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 0) };
                var preview = new Image { Width = 22, Height = 22, Margin = new Thickness(6, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Source = IconImage(row.Icon) };
                var browse = new Button { Content = "Browse...", Padding = new Thickness(12, 3, 12, 3), MinWidth = 86, Margin = new Thickness(0, 0, 4, 0), ToolTip = "The picture is copied into the Toolkit's folder." };
                var clear = new Button { Content = "Clear", Padding = new Thickness(12, 3, 12, 3), MinWidth = 60, Margin = new Thickness(0, 0, 30, 0) };
                iconCell.Children.Add(preview);
                iconCell.Children.Add(browse);
                iconCell.Children.Add(clear);
                Grid.SetColumn(iconCell, 4);
                row.Line.Children.Add(iconCell);
                browse.Click += delegate
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Pick an icon", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico" };
                    if (dialog.ShowDialog(window) != true)
                    {
                        return;
                    }

                    try
                    {
                        Directory.CreateDirectory(iconDir);
                        var baseName = Util.SafeFileName(row.Name.Text.Trim().Length > 0 ? row.Name.Text.Trim() : "Icon");
                        var target = Util.FreePath(iconDir, baseName, Path.GetExtension(dialog.FileName).ToLowerInvariant());
                        File.Copy(dialog.FileName, target);
                        var image = IconImage(Path.GetFileName(target));
                        if (image == null)
                        {
                            File.Delete(target);
                            api.Dialogs.ShowErrorMessage("That picture couldn't be read. Try a PNG, JPG, GIF, BMP or ICO file.", "Search Sites");
                            return;
                        }

                        row.Icon = Path.GetFileName(target);
                        preview.Source = image;
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Couldn't copy icon: " + ex.Message);
                        api.Dialogs.ShowErrorMessage("Couldn't copy that picture:\n" + ex.Message, "Search Sites");
                    }
                };
                clear.Click += delegate
                {
                    row.Icon = string.Empty;
                    preview.Source = null;
                };

                // move the line up or down; the order here is the order of the buttons (and groups) on the Search page
                var moves = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 0) };
                var up = new Button { Content = "\u25B2", Padding = new Thickness(0, 3, 0, 3), Width = 32, Margin = new Thickness(0, 0, 4, 0), ToolTip = "Move up" };
                var down = new Button { Content = "\u25BC", Padding = new Thickness(0, 3, 0, 3), Width = 32, ToolTip = "Move down" };
                moves.Children.Add(up);
                moves.Children.Add(down);
                Grid.SetColumn(moves, 6);
                row.Line.Children.Add(moves);
                Action<int> move = step =>
                {
                    var at = rows.IndexOf(row);
                    var to = at + step;
                    if (at < 0 || to < 0 || to >= rows.Count)
                    {
                        return;
                    }

                    rows.RemoveAt(at);
                    rows.Insert(to, row);
                    panel.Children.Remove(row.Line);
                    panel.Children.Insert(to, row.Line);
                };
                up.Click += delegate { move(-1); };
                down.Click += delegate { move(1); };

                var x = new Button { Content = "X", Padding = new Thickness(0, 3, 0, 3), Width = 32, Margin = new Thickness(18, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Delete this site" };
                Dlg.Danger(x);
                Grid.SetColumn(x, 7);
                row.Line.Children.Add(x);
                x.Click += delegate
                {
                    var label = row.Name.Text.Trim().Length > 0 ? row.Name.Text.Trim() : "this empty line";
                    if (api.Dialogs.ShowMessage("Delete " + label + " from your search sites?", "Search Sites", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    {
                        panel.Children.Remove(row.Line);
                        rows.Remove(row);
                    }
                };
                rows.Add(row);
                panel.Children.Add(row.Line);
            };

            Action<IEnumerable<SearchSite>> fill = list =>
            {
                panel.Children.Clear();
                rows.Clear();
                foreach (var s in list)
                {
                    addRow(s);
                }
            };
            fill(sites);

            var bar = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            var save = new Button { Content = "Save", Tag = Look.Primary, Padding = new Thickness(18, 6, 18, 6) };
            var cancel = new Button { Content = "Cancel", Margin = new Thickness(0, 0, 8, 0) };
            var add = new Button { Content = "Add Site", HorizontalAlignment = HorizontalAlignment.Left };
            var reset = new Button { Content = "Reset to Defaults", Margin = new Thickness(8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            DockPanel.SetDock(save, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            DockPanel.SetDock(add, Dock.Left);
            DockPanel.SetDock(reset, Dock.Left);
            bar.Children.Add(save);
            bar.Children.Add(cancel);
            bar.Children.Add(add);
            bar.Children.Add(reset);
            Grid.SetRow(bar, 3);
            root.Children.Add(bar);

            List<SearchSite> result = null;
            add.Click += delegate
            {
                addRow(null);
                scroll.ScrollToBottom();
                rows[rows.Count - 1].Group.Focus();
            };
            save.Click += delegate
            {
                var parsed = Validate(rows);
                if (parsed != null)
                {
                    result = parsed;
                    window.DialogResult = true;
                }
            };
            cancel.Click += delegate { window.DialogResult = false; };
            reset.Click += delegate
            {
                if (api.Dialogs.ShowMessage("Replace your list with the default sites? Their icons are cleared.", "Search Sites", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    fill(Defaults());
                }
            };

            window.Content = root;
            window.ShowDialog();
            return result;
        }
    }
}
