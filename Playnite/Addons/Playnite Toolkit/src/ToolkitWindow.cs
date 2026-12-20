using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK;

namespace PlayniteToolkit
{
    internal class ToolEntry
    {
        public string Page;
        public string Section; // a small title above this tool when several share a page
        public string Name;
        public string Help;
        public Action Run;
        public bool StayClosed; // the window closes after this one and doesn't come back

        public ToolEntry(string page, string name, string help, Action run)
        {
            Page = page;
            Name = name;
            Help = help;
            Run = run;
        }

        public ToolEntry In(string section)
        {
            Section = section;
            return this;
        }
    }

    /// <summary>One line of the side list: a heading in capitals, or a page with its icon.</summary>
    internal class PageDef
    {
        public string Name;
        public string Glyph;
        public bool IsHeading;

        public static PageDef Head(string name)
        {
            return new PageDef { Name = name, IsHeading = true };
        }

        public static PageDef Page(string name, string glyph)
        {
            return new PageDef { Name = name, Glyph = glyph };
        }
    }

    internal class CardAction
    {
        public string Label;
        public ToolEntry Tool;
        public bool Enabled = true;
    }

    /// <summary>A card on the Home page: a value that wants attention and the tools that deal with it.</summary>
    internal class HomeCard
    {
        public string Value;
        public Color Color;
        public bool Dim;
        public bool Alert;
        public string Title;
        public string Help;
        public List<CardAction> Actions = new List<CardAction>();
    }

    internal class ProgressItem
    {
        public string Title;
        public string Text;
        public double Fraction;
    }

    internal class HomeData
    {
        public List<HomeCard> Cards = new List<HomeCard>();
        public string ProgressTitle;
        public List<ProgressItem> Progress = new List<ProgressItem>();
        public CardAction Footer;
        public string FooterNote;
    }

    /// <summary>
    /// The Toolkit window: pages in groups down the side, a Home dashboard and a search over every tool.
    /// A tool opens on top of the window and the window stays where it is.
    /// </summary>
    internal static class ToolkitWindow
    {
        public const string Home = "Dashboard";

        // remembered until Playnite closes
        internal static string lastPage = Home;
        private static double lastWidth = 1180;
        private static double lastHeight = 740;
        private static bool open;
        private static bool sizeLoaded;
        private static Action showAgain; // brings the open window to lastPage

        /// <summary>Where the window size is kept between Playnite sessions (set by the plugin).</summary>
        public static string SizeFile;

        private static void LoadSize()
        {
            if (sizeLoaded)
            {
                return;
            }

            sizeLoaded = true;
            try
            {
                if (SizeFile != null && System.IO.File.Exists(SizeFile))
                {
                    var parts = System.IO.File.ReadAllText(SizeFile).Split(',');
                    double w, h;
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (parts.Length == 2 && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, inv, out w)
                        && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out h) && w >= 800 && h >= 500)
                    {
                        lastWidth = w;
                        lastHeight = h;
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static void SaveSize()
        {
            try
            {
                if (SizeFile != null)
                {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    System.IO.File.WriteAllText(SizeFile, Math.Round(lastWidth).ToString(inv) + "," + Math.Round(lastHeight).ToString(inv));
                }
            }
            catch (Exception)
            {
            }
        }

        /// <param name="pages">The side list in order.</param>
        /// <param name="custom">Pages that draw themselves (their own lists and scrolling).</param>
        public static void Show(IPlayniteAPI api, PageDef[] pages, ToolEntry[] entries, Func<HomeData> home, Action<Action> run,
            Dictionary<string, Func<Action<ToolEntry>, UIElement>> custom)
        {
            if (open)
            {
                // asked for again from inside the window (a notification, a menu item): go to the page asked for
                if (showAgain != null)
                {
                    showAgain();
                }

                return;
            }

            open = true;
            try
            {
                Display(api, pages, entries, home, run, custom);
            }
            finally
            {
                open = false;
                showAgain = null;
            }
        }

        private static void Display(IPlayniteAPI api, PageDef[] pages, ToolEntry[] entries, Func<HomeData> home, Action<Action> run,
            Dictionary<string, Func<Action<ToolEntry>, UIElement>> custom)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);

            var side = new ListBox { Width = 200, Margin = new Thickness(0, 0, 14, 0) };
            TextBlock fontSample = null;
            foreach (var page in pages)
            {
                var text = Ui.Text(page.Name);
                if (fontSample == null)
                {
                    fontSample = text;
                }

                object itemContent = text;
                if (page.IsHeading)
                {
                    text.FontSize = 11;
                    text.FontWeight = FontWeights.Bold;
                    text.Opacity = 0.55;
                }
                else
                {
                    var line = new StackPanel { Orientation = Orientation.Horizontal };
                    var icon = new TextBlock
                    {
                        Text = page.Glyph ?? string.Empty,
                        FontFamily = new FontFamily(Ui.IconFont),
                        FontSize = 15,
                        Width = 24,
                        VerticalAlignment = VerticalAlignment.Center,
                        Opacity = 0.85
                    };
                    icon.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    line.Children.Add(icon);
                    text.VerticalAlignment = VerticalAlignment.Center;
                    line.Children.Add(text);
                    itemContent = line;
                }

                side.Items.Add(new ListBoxItem
                {
                    Content = itemContent,
                    Tag = page.IsHeading ? null : page.Name,
                    IsEnabled = !page.IsHeading,
                    Padding = page.IsHeading ? new Thickness(8, 14, 8, 2) : new Thickness(8, 7, 8, 7)
                });
            }

            var title = Ui.Text(string.Empty);
            title.FontSize = 20;
            title.FontWeight = FontWeights.Bold;
            title.VerticalAlignment = VerticalAlignment.Center;

            var search = new TextBox { Padding = new Thickness(8, 5, 8, 5), FontSize = 12, Width = 270 };
            var hint = Ui.Text("Search all tools...");
            hint.Opacity = 0.5;
            hint.FontSize = 12;
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(12, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.HorizontalAlignment = HorizontalAlignment.Left;
            var searchBox = new Grid { VerticalAlignment = VerticalAlignment.Center };
            searchBox.Children.Add(search);
            searchBox.Children.Add(hint);

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            DockPanel.SetDock(searchBox, Dock.Right);
            header.Children.Add(searchBox);
            header.Children.Add(title);

            var body = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            Action draw = null;
            Action<ToolEntry> pick = chosen =>
            {
                Util.Log("Tool: " + chosen.Name);
                run(chosen.Run);
                if (chosen.StayClosed)
                {
                    window.Close();
                    return;
                }

                draw(); // the numbers may have changed
            };

            draw = () =>
            {
                var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                var wanted = search.Text.Trim();
                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (wanted.Length > 0)
                {
                    title.Text = "Search";
                    var matches = entries.Where(t => Has(t.Name, wanted) || Has(t.Help, wanted) || Has(t.Page, wanted)).ToList();
                    panel.Children.Add(Ui.Subheading(matches.Count + (matches.Count == 1 ? " tool found" : " tools found")));
                    foreach (var match in matches)
                    {
                        panel.Children.Add(Row(match, match.Page + ": " + match.Help, pick));
                    }
                }
                else
                {
                    title.Text = lastPage;
                    if (custom.ContainsKey(lastPage))
                    {
                        // a page with its own list and scrolling
                        body.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                        body.Content = custom[lastPage](pick);
                        return;
                    }

                    if (lastPage == Home)
                    {
                        DrawHome(panel, home(), pick);
                    }
                    else
                    {
                        string section = null;
                        foreach (var tool in entries.Where(t => t.Page == lastPage))
                        {
                            if (tool.Section != null && tool.Section != section)
                            {
                                section = tool.Section;
                                panel.Children.Add(Ui.Subheading(section));
                            }

                            panel.Children.Add(Row(tool, tool.Help, pick));
                        }
                    }
                }

                body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                body.Content = panel;
                body.ScrollToTop();
            };

            Func<ListBoxItem> wantedItem = () => side.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == lastPage)
                ?? side.Items.Cast<ListBoxItem>().First(i => i.Tag != null);
            side.SelectedItem = wantedItem();
            side.SelectionChanged += delegate
            {
                var selected = side.SelectedItem as ListBoxItem;
                if (selected == null || selected.Tag == null)
                {
                    return;
                }

                lastPage = (string)selected.Tag;
                if (search.Text.Length > 0)
                {
                    search.Text = string.Empty; // draws the page
                }
                else
                {
                    draw();
                }
            };
            search.TextChanged += delegate { draw(); };
            showAgain = () =>
            {
                if (search.Text.Length > 0)
                {
                    search.Text = string.Empty;
                }

                var target = wantedItem();
                if (side.SelectedItem == target)
                {
                    draw();
                }
                else
                {
                    side.SelectedItem = target;
                }

                window.Activate();
            };
            window.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.Escape && search.Text.Length > 0)
                {
                    search.Text = string.Empty;
                    args.Handled = true;
                }
                else if (args.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    search.Focus();
                    args.Handled = true;
                }
            };
            draw();

            var right = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            right.Children.Add(header);
            right.Children.Add(body);

            var frame = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(side, Dock.Left);
            frame.Children.Add(side);
            frame.Children.Add(right);

            window.Title = ToolkitPlugin.Title;
            window.Content = frame;
            LoadSize();
            window.Width = Math.Min(lastWidth, SystemParameters.WorkArea.Width);
            window.Height = Math.Min(lastHeight, SystemParameters.WorkArea.Height);
            window.MinWidth = 800;
            window.MinHeight = 500;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "toolkit");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.Loaded += delegate
            {
                // the search box and its hint take the same font as the side list
                search.FontFamily = fontSample.FontFamily;
                hint.FontFamily = fontSample.FontFamily;
            };
            window.Closing += delegate
            {
                if (window.WindowState == WindowState.Normal)
                {
                    lastWidth = window.ActualWidth;
                    lastHeight = window.ActualHeight;
                    SaveSize();
                }
            };
            window.ShowDialog();
        }

        private static void DrawHome(Panel panel, HomeData home, Action<ToolEntry> pick)
        {
            var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
            foreach (var card in home.Cards)
            {
                var buttons = new List<UIElement>();
                foreach (var action in card.Actions)
                {
                    var tool = action.Tool;
                    var button = Ui.Button(action.Label, () => pick(tool));
                    button.IsEnabled = action.Enabled;
                    buttons.Add(button);
                }

                cards.Children.Add(Ui.StatCard(card.Value, card.Color, card.Dim, card.Title, card.Help, card.Alert, buttons));
            }

            panel.Children.Add(cards);

            if (home.Progress.Count > 0)
            {
                panel.Children.Add(Ui.Subheading(home.ProgressTitle ?? "Progress"));
                var bars = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
                foreach (var item in home.Progress)
                {
                    var inside = new StackPanel();
                    inside.Children.Add(Ui.Bold(item.Title));
                    inside.Children.Add(Ui.Muted(item.Text));
                    inside.Children.Add(Ui.Bar(item.Fraction));
                    var box = Ui.Card(inside, false);
                    box.Margin = new Thickness(0, 0, 10, 10);
                    bars.Children.Add(box);
                }

                panel.Children.Add(bars);
            }

            if (home.Footer != null)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                var footTool = home.Footer.Tool;
                line.Children.Add(Ui.Button(home.Footer.Label, () => pick(footTool)));
                if (!string.IsNullOrEmpty(home.FooterNote))
                {
                    var note = Ui.Muted(home.FooterNote);
                    note.VerticalAlignment = VerticalAlignment.Center;
                    note.Margin = new Thickness(6, 0, 0, 0);
                    line.Children.Add(note);
                }

                panel.Children.Add(line);
            }
        }

        private static FrameworkElement Row(ToolEntry entry, string help, Action<ToolEntry> pick)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var button = new Button { Content = entry.Name, Padding = new Thickness(15, 6, 15, 6), Width = 260 };
            button.Margin = new Thickness(0, 0, 16, 0);
            button.VerticalAlignment = VerticalAlignment.Top;
            button.Click += delegate { pick(entry); };
            DockPanel.SetDock(button, Dock.Left);
            row.Children.Add(button);

            var text = Ui.Text(help);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            return row;
        }

        private static bool Has(string text, string wanted)
        {
            return text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
