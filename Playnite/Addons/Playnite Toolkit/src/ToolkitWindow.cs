using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;

namespace PlayniteToolkit
{
    internal class ToolEntry
    {
        public string Page;
        public string Name;
        public string Help;
        public Action Run;
        public bool StayClosed; // don't bring the window back after this one

        public ToolEntry(string page, string name, string help, Action run)
        {
            Page = page;
            Name = name;
            Help = help;
            Run = run;
        }
    }

    /// <summary>A number on the Home page that wants attention, with the tool that deals with it.</summary>
    internal class HomeCard
    {
        public int Count;
        public string Title;
        public string Help;
        public string Button;
        public Color Color;
        public ToolEntry Tool;
    }

    internal class QuickAction
    {
        public ToolEntry Tool;
        public string Note;
    }

    internal class HomeData
    {
        public List<HomeCard> Cards = new List<HomeCard>();
        public List<QuickAction> Quick = new List<QuickAction>();
    }

    /// <summary>
    /// The Toolkit window: groups down the side, a Home page, and a search over every tool.
    /// It comes back after a tool finishes, on the same page.
    /// </summary>
    internal static class ToolkitWindow
    {
        public const string Home = "Home";

        // remembered until Playnite closes
        internal static string lastPage = Home;
        private static double lastWidth = 1100;
        private static double lastHeight = 700;
        private static bool open;
        private static bool sizeLoaded;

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
                        && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out h) && w >= 720 && h >= 460)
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

        /// <param name="groups">Side list in order: a heading (in capitals) or a page name.</param>
        public static void Show(IPlayniteAPI api, string[] groups, ToolEntry[] entries, Func<HomeData> home, Action<Action> run,
            Dictionary<string, Func<Action<ToolEntry>, UIElement>> custom)
        {
            if (open)
            {
                return; // a tool opened from here asked for the window again
            }

            open = true;
            try
            {
                while (true)
                {
                    var chosen = Choose(api, groups, entries, home(), custom);
                    if (chosen == null)
                    {
                        return;
                    }

                    // run after the window is gone, so the tool's own dialogs sit on Playnite
                    Util.Log("Tool: " + chosen.Name);
                    run(chosen.Run);
                    if (chosen.StayClosed)
                    {
                        return;
                    }
                }
            }
            finally
            {
                open = false;
            }
        }

        /// <summary>Shows the window until a tool is clicked (returned) or it is closed (null).</summary>
        private static ToolEntry Choose(IPlayniteAPI api, string[] groups, ToolEntry[] entries, HomeData home,
            Dictionary<string, Func<Action<ToolEntry>, UIElement>> custom)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            ToolEntry chosen = null;
            Action<ToolEntry> pick = entry =>
            {
                chosen = entry;
                window.Close();
            };

            var side = new ListBox { Width = 190, Margin = new Thickness(0, 0, 12, 0) };
            TextBlock fontSample = null;
            foreach (var name in groups)
            {
                var heading = name != Home && name == name.ToUpperInvariant();
                var text = Label(name);
                if (fontSample == null)
                {
                    fontSample = text;
                }

                if (heading)
                {
                    text.FontSize = 11;
                    text.FontWeight = FontWeights.Bold;
                    text.Opacity = 0.6;
                }

                side.Items.Add(new ListBoxItem
                {
                    Content = text,
                    Tag = heading ? null : name,
                    IsEnabled = !heading,
                    Padding = heading ? new Thickness(8, 12, 8, 2) : new Thickness(8, 6, 8, 6)
                });
            }

            var search = new TextBox { Padding = new Thickness(6, 4, 6, 4), FontSize = 12 };
            var hint = Label("Search all tools...");
            hint.Opacity = 0.5;
            hint.FontSize = 12;
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(10, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            var searchBox = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            searchBox.Children.Add(search);
            searchBox.Children.Add(hint);

            var body = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            Action draw = () =>
            {
                var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                var wanted = search.Text.Trim();
                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (wanted.Length > 0)
                {
                    var matches = entries.Where(e => Has(e.Name, wanted) || Has(e.Help, wanted) || Has(e.Page, wanted)).ToList();
                    panel.Children.Add(Heading(matches.Count + (matches.Count == 1 ? " tool found" : " tools found")));
                    foreach (var entry in matches)
                    {
                        panel.Children.Add(Row(entry, entry.Page + ": " + entry.Help, pick));
                    }
                }
                else if (lastPage == Home)
                {
                    DrawHome(panel, home, pick);
                }
                else
                {
                    panel.Children.Add(Heading(lastPage));
                    foreach (var entry in entries.Where(e => e.Page == lastPage))
                    {
                        panel.Children.Add(Row(entry, entry.Help, pick));
                    }
                }

                if (wanted.Length == 0 && custom.ContainsKey(lastPage))
                {
                    // a page with its own list and scrolling
                    body.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    body.Content = custom[lastPage](pick);
                    return;
                }

                body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                body.Content = panel;
                body.ScrollToTop();
            };

            side.SelectedItem = side.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == lastPage) ?? side.Items[0];
            side.SelectionChanged += delegate
            {
                var item = side.SelectedItem as ListBoxItem;
                if (item == null || item.Tag == null)
                {
                    return;
                }

                lastPage = (string)item.Tag;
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
            draw();

            var right = new DockPanel();
            DockPanel.SetDock(searchBox, Dock.Top);
            right.Children.Add(searchBox);
            right.Children.Add(body);

            var content = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(side, Dock.Left);
            content.Children.Add(side);
            content.Children.Add(right);

            window.Title = ToolkitPlugin.Title;
            window.Content = content;
            LoadSize();
            window.Width = Math.Min(lastWidth, SystemParameters.WorkArea.Width);
            window.Height = Math.Min(lastHeight, SystemParameters.WorkArea.Height);
            window.MinWidth = 720;
            window.MinHeight = 460;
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
            return chosen;
        }

        private static void DrawHome(Panel panel, HomeData home, Action<ToolEntry> pick)
        {
            panel.Children.Add(Heading("Needs Your Attention"));
            var cards = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            foreach (var card in home.Cards)
            {
                var inside = new StackPanel();
                var number = new TextBlock
                {
                    Text = card.Count.ToString(),
                    FontSize = 30,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(card.Color)
                };
                if (card.Count == 0)
                {
                    number.Opacity = 0.45;
                }

                inside.Children.Add(number);
                var title = Label(card.Title);
                title.FontWeight = FontWeights.Bold;
                inside.Children.Add(title);
                var help = Label(card.Help);
                help.Opacity = 0.7;
                help.MinHeight = 36;
                help.Margin = new Thickness(0, 4, 0, 8);
                inside.Children.Add(help);
                var button = MakeButton(card.Button);
                button.IsEnabled = card.Count > 0;
                var tool = card.Tool;
                button.Click += delegate { pick(tool); };
                inside.Children.Add(button);

                cards.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(34, 128, 128, 128)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12),
                    Margin = new Thickness(0, 0, 10, 0),
                    Child = inside
                });
            }

            panel.Children.Add(cards);
            var quick = Heading("Quick Actions");
            quick.Margin = new Thickness(0, 20, 0, 4);
            panel.Children.Add(quick);
            foreach (var action in home.Quick)
            {
                panel.Children.Add(Row(action.Tool, action.Note, pick));
            }
        }

        private static FrameworkElement Row(ToolEntry entry, string help, Action<ToolEntry> pick)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            var button = MakeButton(entry.Name);
            button.Width = 250;
            button.Margin = new Thickness(0, 0, 14, 0);
            button.VerticalAlignment = VerticalAlignment.Top;
            button.Click += delegate { pick(entry); };
            DockPanel.SetDock(button, Dock.Left);
            row.Children.Add(button);

            var text = Label(help);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            return row;
        }

        private static Button MakeButton(string text)
        {
            return new Button { Content = text, Padding = new Thickness(15, 5, 15, 5) };
        }

        private static TextBlock Label(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return block;
        }

        private static TextBlock Heading(string text)
        {
            var block = Label(text);
            block.FontSize = 18;
            block.FontWeight = FontWeights.Bold;
            block.Margin = new Thickness(0, 0, 0, 10);
            return block;
        }

        private static bool Has(string text, string wanted)
        {
            return text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
