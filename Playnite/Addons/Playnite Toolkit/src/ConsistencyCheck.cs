using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>A report on release dates and series. Changes nothing; ticked games can be exported for Claude.</summary>
    internal class ConsistencyCheck
    {
        private readonly IPlayniteAPI api;
        private readonly ClaudeEdits claude;

        private readonly string dismissedFile;

        public ConsistencyCheck(IPlayniteAPI api, ClaudeEdits claude, string dataFolder)
        {
            dismissedFile = Path.Combine(dataFolder, "check-dismissed.json");
            this.api = api;
            this.claude = claude;
        }

        private static CheckGame Read(Game g)
        {
            var item = new CheckGame { Id = g.Id, Name = g.Name, Source = g.Source != null ? g.Source.Name : "no source" };
            if (g.ReleaseDate.HasValue)
            {
                var d = g.ReleaseDate.Value;
                item.Date = d.Year.ToString("0000");
                if (d.Month.HasValue)
                {
                    item.Date += "-" + d.Month.Value.ToString("00");
                    if (d.Day.HasValue)
                    {
                        item.Date += "-" + d.Day.Value.ToString("00");
                    }
                }
            }

            if (g.Series != null)
            {
                item.Series = g.Series.Select(s => s.Name).ToList();
            }

            return item;
        }

        private static Grid Columns(bool middle)
        {
            var grid = new Grid();
            var widths = new[] { new GridLength(34), new GridLength(3, GridUnitType.Star), new GridLength(middle ? 120 : 0), new GridLength(2, GridUnitType.Star) };
            foreach (var width in widths)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            }

            return grid;
        }

        private static void Put(Grid grid, FrameworkElement element, int column)
        {
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        private static Border Header(string[] titles)
        {
            var grid = Columns(titles[1] != null);
            for (var i = 0; i < titles.Length; i++)
            {
                if (titles[i] != null)
                {
                    var title = Ui.Muted(titles[i]);
                    title.FontWeight = FontWeights.Bold;
                    Put(grid, title, i + 1);
                }
            }

            // the extra room on the right stands in for the list's scroll bar
            return new Border { BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(12, 5, 22, 6), Child = grid };
        }

        private static TextBlock Cell(string text)
        {
            var block = Ui.Text(text);
            block.VerticalAlignment = VerticalAlignment.Center;
            block.Margin = new Thickness(0, 0, 10, 0);
            return block;
        }

        /// <summary>One entry: tick box, name, what is wrong, and the values. A click anywhere on it ticks it.</summary>
        private static Border Row(Finding finding, CheckBox box, bool middle, string kindText)
        {
            var grid = Columns(middle);
            Put(grid, box, 0);
            var name = Cell(finding.Title);
            name.FontWeight = FontWeights.Bold;
            Put(grid, name, 1);

            if (middle)
            {
                var kind = Ui.Muted(kindText);
                kind.FontSize = 11;
                Put(grid, new Border
                {
                    BorderBrush = Tk.TileBorderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(9, 1, 9, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = kind
                }, 2);
            }

            var values = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var line in finding.Lines)
            {
                var value = Ui.Text(line.Value);
                if (line.Missing)
                {
                    value.Foreground = Tk.MutedBrush;
                    value.FontStyle = FontStyles.Italic;
                }

                var row = new DockPanel();
                if (line.Label != null)
                {
                    var label = Ui.Muted(line.Label);
                    label.Width = 100;
                    label.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(label, Dock.Left);
                    row.Children.Add(label);
                }

                row.Children.Add(value);
                values.Children.Add(row);
            }

            Put(grid, values, 3);

            var plain = Brushes.Transparent;
            var fill = new Border { Padding = new Thickness(12, 7, 12, 7), MinHeight = 46, Background = plain, Child = grid };
            box.Checked += delegate { fill.Background = Tk.TintBrush; };
            box.Unchecked += delegate { fill.Background = plain; };
            fill.MouseLeftButtonDown += (s, e) => e.Handled = true; // the list must not also "select" the row
            fill.MouseLeftButtonUp += delegate { box.IsChecked = box.IsChecked != true; };

            return new Border { Tag = box, BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = fill };
        }

        /// <summary>Stays the same until the entry's games, dates or series change.</summary>
        private static string Signature(Finding finding)
        {
            var ids = finding.Ids.Select(id => id.ToString()).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var lines = finding.Text.Split('\n').OrderBy(x => x, StringComparer.Ordinal).ToArray();
            return string.Join(",", ids) + "\n" + string.Join("\n", lines);
        }

        private HashSet<string> LoadDismissed()
        {
            try
            {
                if (File.Exists(dismissedFile))
                {
                    return new HashSet<string>(JArray.Parse(File.ReadAllText(dismissedFile)).Select(t => t.ToString()));
                }
            }
            catch (Exception)
            {
                // an unreadable file only means nothing is dismissed
            }

            return new HashSet<string>();
        }

        private void SaveDismissed(HashSet<string> dismissed)
        {
            try
            {
                Util.WriteText(dismissedFile, new JArray(dismissed.ToArray()).ToString());
            }
            catch (Exception e)
            {
                Dlg.Say(api, "Not Saved", "The dismissed list could not be saved: " + e.Message);
            }
        }

        private static void Shade(ListBox list)
        {
            var text = Tk.Text;
            var shade = new SolidColorBrush(Color.FromArgb(0x0A, text.R, text.G, text.B));
            for (var n = 0; n < list.Items.Count; n++)
            {
                ((Border)list.Items[n]).Background = n % 2 == 1 ? (Brush)shade : Brushes.Transparent;
            }
        }

        private static List<CheckBox> Boxes(ListBox list)
        {
            return list.Items.Cast<Border>().Select(row => (CheckBox)row.Tag).ToList();
        }

        public void Show()
        {
            var games = api.Database.Games.ToList().Select(Read).ToList();
            var titles = new[] { "Copies Disagree", "Series Missing?", "No Release Date", "Dismissed" };
            var found = new[] { SeriesDates.Copies(games), SeriesDates.MissingSeries(games), SeriesDates.NoDate(games) };
            var dismissed = LoadDismissed();
            var columns = new[]
            {
                new[] { "Game", "Differs", "Each Copy" },
                new[] { "Game", "Why", "Series or Related Games" },
                new[] { "Game", null, "Source" },
                new[] { "Game", "Was Listed For", "Details" }
            };

            var lists = new ListBox[4];
            var panels = new DockPanel[4];
            for (var i = 0; i < 4; i++)
            {
                lists[i] = Dlg.Rows(new ListBox());
                var itemStyle = new Style(typeof(ListBoxItem), lists[i].ItemContainerStyle);
                itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
                itemStyle.Setters.Add(new Setter(UIElement.FocusableProperty, false));
                lists[i].ItemContainerStyle = itemStyle;

                var header = Header(columns[i]);
                DockPanel.SetDock(header, Dock.Top);
                panels[i] = new DockPanel { Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed };
                panels[i].Children.Add(header);
                panels[i].Children.Add(lists[i]);
            }

            var shown = 0;
            var count = Ui.Muted(string.Empty);
            count.VerticalAlignment = VerticalAlignment.Center;
            var move = new Button { Content = "Not a Problem" };
            Action recount = () =>
            {
                // the three problem lists are counted together; Dismissed is counted on its own
                var boxes = shown == 3 ? Boxes(lists[3]) : lists.Take(3).SelectMany(Boxes).ToList();
                count.Text = boxes.Count(b => b.IsChecked == true) + " of " + boxes.Count + " ticked";
                move.Content = shown == 3 ? "Bring Back" : "Not a Problem";
                move.IsEnabled = Boxes(lists[shown]).Any(b => b.IsChecked == true);
            };

            // puts an entry on list "to" at the given place
            Action<Finding, int, int> add = (finding, to, at) =>
            {
                var box = new CheckBox { Tag = finding, VerticalAlignment = VerticalAlignment.Center };
                box.Checked += delegate { recount(); };
                box.Unchecked += delegate { recount(); };
                var middle = columns[to][1] != null;
                lists[to].Items.Insert(at, Row(finding, box, middle, finding.Kind ?? "No Release Date"));
            };

            for (var i = 0; i < 3; i++)
            {
                foreach (var finding in found[i])
                {
                    var to = dismissed.Contains(Signature(finding)) ? 3 : i;
                    add(finding, to, lists[to].Items.Count);
                }
            }

            var tabHost = new ContentControl { Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
            Action drawTabs = () =>
            {
                tabHost.Content = Ui.Segmented(titles.Select((t, i) => t + " (" + lists[i].Items.Count + ")").ToList(), shown, index =>
                {
                    shown = index;
                    for (var i = 0; i < 4; i++)
                    {
                        panels[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
                    }

                    recount();
                });
            };

            move.Click += delegate
            {
                // rows are moved one at a time, so the list you are looking at keeps its place
                foreach (var row in lists[shown].Items.Cast<Border>().Where(r => ((CheckBox)r.Tag).IsChecked == true).ToList())
                {
                    var finding = (Finding)((CheckBox)row.Tag).Tag;
                    var home = Array.FindIndex(found, f => f.Contains(finding));
                    lists[shown].Items.Remove(row);
                    if (shown == 3)
                    {
                        dismissed.Remove(Signature(finding));
                        var before = found[home].Take(found[home].IndexOf(finding)).Count(f => !dismissed.Contains(Signature(f)));
                        add(finding, home, Math.Min(before, lists[home].Items.Count));
                    }
                    else
                    {
                        dismissed.Add(Signature(finding));
                        add(finding, 3, lists[3].Items.Count);
                    }
                }

                SaveDismissed(dismissed);
                foreach (var list in lists)
                {
                    Shade(list);
                }

                drawTabs();
                recount();
            };

            foreach (var list in lists)
            {
                Shade(list);
            }

            drawTabs();
            recount();

            var note = Ui.Muted("Games are matched by name, so two different games with one name can show up. Hidden games are included. "
                + "A dismissed entry comes back if its dates or series change.");
            note.MaxWidth = double.PositiveInfinity;
            note.Margin = new Thickness(0, 8, 0, 0);

            var stack = new Grid();
            foreach (var panel in panels)
            {
                stack.Children.Add(panel);
            }

            var body = new DockPanel();
            DockPanel.SetDock(tabHost, Dock.Top);
            DockPanel.SetDock(note, Dock.Bottom);
            body.Children.Add(tabHost);
            body.Children.Add(note);
            body.Children.Add(Dlg.Tile(stack, new Thickness(4)));

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            // Select All and Deselect All act on the list you are looking at
            Action<bool> tick = value =>
            {
                foreach (var box in Boxes(lists[shown]))
                {
                    box.IsChecked = value;
                }
            };
            left.Children.Add(Ui.Button("Select All", () => tick(true)));
            left.Children.Add(Ui.Button("Deselect All", () => tick(false)));
            move.Margin = new Thickness(0, 0, 8, 0);
            left.Children.Add(move);
            left.Children.Add(count);

            var export = new Button { Content = "Export for Claude...", Tag = Look.Primary };
            var window = Dlg.Shell(api, "Release Dates and Series",
                "Changes no games. Tick entries to export them for Claude, or dismiss the ones that are fine.",
                body, left, new Button { Content = "Close", IsCancel = true }, export);
            window.Width = 760;
            window.Height = 700;
            export.Click += delegate
            {
                var reasons = new Dictionary<Guid, string>();
                foreach (var box in lists.Take(3).SelectMany(Boxes).Where(b => b.IsChecked == true))
                {
                    var finding = (Finding)box.Tag;
                    foreach (var id in finding.Ids)
                    {
                        string old;
                        reasons[id] = reasons.TryGetValue(id, out old) ? old + " " + finding.Reason : finding.Reason;
                    }
                }

                if (reasons.Count == 0)
                {
                    Dlg.Say(api, "Nothing Ticked", "Tick at least one entry first.");
                    return;
                }

                claude.ExportSelected(reasons.Keys.Select(id => api.Database.Games.Get(id)).Where(g => g != null).ToList(), reasons);
            };

            window.ShowDialog();
        }
    }
}
