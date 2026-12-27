using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlayniteToolkit
{
    /// <summary>Pieces shared by the Cleanup and Owned Games pages.</summary>
    internal static class PageParts
    {
        public static StackPanel Stat(string value, string label, Color? color)
        {
            var number = Ui.Text(value);
            number.FontSize = 22;
            number.FontWeight = FontWeights.SemiBold;
            if (color.HasValue)
            {
                number.Foreground = new SolidColorBrush(color.Value);
            }

            var panel = new StackPanel { Margin = new Thickness(0, 0, 36, 0) };
            panel.Children.Add(number);
            panel.Children.Add(Ui.Muted(label));
            return panel;
        }

        public static WrapPanel Stats(params UIElement[] stats)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var stat in stats)
            {
                row.Children.Add(stat);
            }

            return row;
        }

        public static Border Card(string title, string subtitle, UIElement body)
        {
            var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var name = Ui.Bold(title);
            name.FontSize = 15;
            name.Margin = new Thickness(0, 0, 12, 0);
            head.Children.Add(name);
            var note = Ui.Muted(subtitle);
            note.VerticalAlignment = VerticalAlignment.Bottom;
            head.Children.Add(note);

            var panel = new StackPanel();
            panel.Children.Add(head);
            panel.Children.Add(body);
            var tile = Dlg.Tile(panel, new Thickness(16, 14, 16, 14));
            tile.Margin = new Thickness(0, 0, 0, 14);
            return tile;
        }

        /// <summary>A wide button with its one-line note beside it.</summary>
        /// <summary>A "More" button with a menu. Each entry: its text, what it does, and a tooltip; an entry without a text is a line.</summary>
        public static Button More(IEnumerable<Tuple<string, Action, string>> entries)
        {
            var menu = new ContextMenu();
            foreach (var each in entries)
            {
                var entry = each;
                if (entry.Item1 == null)
                {
                    menu.Items.Add(new Separator());
                    continue;
                }

                var item = new MenuItem { Header = entry.Item1, ToolTip = entry.Item3 };
                item.Click += delegate { entry.Item2(); };
                menu.Items.Add(item);
            }

            Look.Dress(menu);
            var more = new Button { Content = "More \u25BE", Padding = new Thickness(14, 6, 14, 6) };
            more.Click += delegate
            {
                menu.PlacementTarget = more;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            return more;
        }

        public static UIElement ToolLine(string label, string note, Action click)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var button = Ui.Button(label, click);
            button.Width = 250;
            button.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(button, Dock.Left);
            row.Children.Add(button);
            var text = Ui.Muted(note);
            text.MaxWidth = double.PositiveInfinity;
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            return row;
        }

        public static ScrollViewer Scroll(FrameworkElement page)
        {
            var scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.ScrollChanged += delegate
            {
                page.Margin = new Thickness(0, 0, scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 10 : 0, 0);
            };
            return scroll;
        }
    }
}
