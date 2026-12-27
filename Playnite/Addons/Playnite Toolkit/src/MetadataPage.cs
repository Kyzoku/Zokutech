using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace PlayniteToolkit
{
    /// <summary>The Metadata page: a tile each for Claude Edits, Steam Guides, and Release Dates and Series.</summary>
    internal static class MetadataPage
    {
        private class Stat
        {
            public string Value;
            public string Label;
            public bool Warn;
        }

        public static UIElement View(Action<ToolEntry> pick, ToolEntry[] tools, ClaudeEdits claude, SteamGuides guides)
        {
            Func<string, string, Button> button = (label, name) =>
            {
                var tool = tools.First(t => t.Name == name);
                var b = new Button { Content = label, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 8), ToolTip = tool.Help };
                b.Click += delegate { pick(tool); };
                return b;
            };

            // name on the menu, then the tool's own name; null = a line
            Func<string[], Button> more = names =>
            {
                var b = PageParts.More(names.Select(n =>
                {
                    if (n == null)
                    {
                        return Tuple.Create((string)null, (Action)null, (string)null);
                    }

                    var parts = n.Split('|');
                    var tool = tools.First(t => t.Name == parts[parts.Length - 1]);
                    return Tuple.Create(parts[0], (Action)(() => pick(tool)), tool.Help);
                }));
                b.Margin = new Thickness(0, 0, 8, 8);
                return b;
            };

            var panel = new StackPanel();

            int exported;
            var lastExport = claude.LastExport(out exported);
            var export = button("Export Unfinished Games...", "Export Unfinished Games...");
            export.Tag = Look.Primary;
            var edits = new StackPanel();
            edits.Children.Add(Title("Claude Edits", "Export games, let Claude fill them in, then review."));
            edits.Children.Add(Stats(
                new Stat { Value = claude.UnfinishedCount().ToString("N0"), Label = "Games Not Finished" },
                new Stat { Value = lastExport, Label = exported > 0 ? "Last Export (" + exported + (exported == 1 ? " game)" : " games)") : "Last Export" },
                new Stat { Value = claude.LastApply(), Label = "Last Apply" }));
            edits.Children.Add(Buttons(
                export, button("Apply Edits...", "Apply Edits from Claude..."),
                more(new[] { "Undo Last Apply|Undo Last Claude Edits", "Edit Dropped Links", "Change Export Folder...|Change Export Folder for Claude..." })));
            edits.Children.Add(Note("Folder: " + (claude.CurrentFolder() ?? "not chosen yet")));
            panel.Children.Add(Tile(edits));

            var toRecheck = guides.MissingCount();
            var steam = new StackPanel();
            steam.Children.Add(Title("Steam Guides", "Checked monthly on the first Playnite start."));
            steam.Children.Add(Stats(
                new Stat { Value = toRecheck.ToString("N0"), Label = "Guides to Recheck", Warn = toRecheck > 0 },
                new Stat { Value = guides.NextCheck(), Label = "Next Automatic Check" },
                new Stat { Value = guides.KeptCount().ToString("N0"), Label = "Kept as Steam Guides" }));
            steam.Children.Add(Buttons(
                button("Recheck Now", "Recheck Missing Guides"),
                more(new[] { "Check All Links|Check All Guide Links", "Add Missing Links...|Add Missing Guide Links...", null, "Kept Games...", "Turned-Down Matches...", "Last Report|Show Last Report" })));
            steam.Children.Add(Note("Check All takes a while. You can cancel and carry on later."));
            panel.Children.Add(Tile(steam));

            var dates = new StackPanel();
            dates.Children.Add(Title("Release Dates and Series", "Finds copies that disagree and missing values. Changes nothing."));
            dates.Children.Add(Buttons(button("Check Library...", "Check Release Dates and Series...")));
            panel.Children.Add(Tile(dates));

            var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.ScrollChanged += delegate
            {
                panel.Margin = new Thickness(0, 0, scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 10 : 0, 0); // a gap only while a scroll bar shows
            };
            return scroll;
        }

        private static FrameworkElement Tile(UIElement content)
        {
            var tile = Dlg.Tile(content, new Thickness(16, 14, 16, 8));
            tile.Margin = new Thickness(0, 0, 0, 14);
            return tile;
        }

        private static FrameworkElement Title(string name, string about)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var title = Ui.Text(name);
            title.FontSize = 15;
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(title);
            row.Children.Add(new TextBlock { Text = about, FontSize = 12, Foreground = Tk.MutedBrush, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) });
            return row;
        }

        private static FrameworkElement Stats(params Stat[] stats)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var stat in stats)
            {
                var cell = new StackPanel { Margin = new Thickness(0, 0, 28, 0) };
                var value = Ui.Text(stat.Value);
                value.FontSize = 22;
                value.FontWeight = FontWeights.SemiBold;
                if (stat.Warn)
                {
                    value.Foreground = new System.Windows.Media.SolidColorBrush(Ui.Warn);
                }

                cell.Children.Add(value);
                cell.Children.Add(new TextBlock { Text = stat.Label, FontSize = 12, Foreground = Tk.MutedBrush });
                row.Children.Add(cell);
            }

            return row;
        }

        private static FrameworkElement Buttons(params Button[] buttons)
        {
            var row = new WrapPanel();
            foreach (var b in buttons)
            {
                row.Children.Add(b);
            }

            return row;
        }

        private static FrameworkElement Note(string text)
        {
            return new TextBlock { Text = text, FontSize = 12, Foreground = Tk.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
        }
    }
}
