using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace PlayniteToolkit
{
    /// <summary>More parts for the Toolkit's pop-up windows: column tables, a text question, hints in boxes, windows from XAML.</summary>
    internal static partial class Dlg
    {
        /// <summary>Opens a XAML tile; close it with &lt;/Border&gt;. Needs Tk.Fill for its colors.</summary>
        public const string TileOpen = "<Border CornerRadius=\"10\" BorderThickness=\"1\" Background=\"@TILE@\" BorderBrush=\"@TILEBORDER@\" Padding=\"14,12\"";

        /// <summary>
        /// A tile with column titles that stay put and rows that scroll. A width of 0 means "the rest".
        /// </summary>
        public class Table
        {
            private readonly double[] widths;
            private readonly StackPanel rows = new StackPanel();

            public readonly Border Element;

            public Table(double[] widths, params string[] titles)
            {
                this.widths = widths;
                var head = Line(titles.Select(t => (UIElement)ColumnTitle(t)).ToArray());
                var top = new Border { Child = head, Padding = new Thickness(0, 4, 0, 7), BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1) };
                var scroll = PageParts.Scroll(rows);
                scroll.ScrollChanged += delegate
                {
                    // the titles keep clear of the scroll bar just as the rows do
                    var bar = scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible;
                    head.Margin = new Thickness(0, 0, bar ? Math.Max(0, scroll.ActualWidth - scroll.ViewportWidth) + 10 : 0, 0);
                };
                var panel = new DockPanel();
                DockPanel.SetDock(top, Dock.Top);
                panel.Children.Add(top);
                panel.Children.Add(scroll);
                Element = Tile(panel, new Thickness(14, 8, 14, 8));
            }

            /// <summary>Adds a row; a null cell stays empty.</summary>
            public void Add(params UIElement[] cells)
            {
                foreach (var cell in cells.OfType<FrameworkElement>())
                {
                    cell.VerticalAlignment = VerticalAlignment.Center;
                }

                rows.Children.Add(new Border
                {
                    Child = Line(cells),
                    Padding = new Thickness(0, 6, 0, 6),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)),
                    BorderThickness = new Thickness(0, rows.Children.Count == 0 ? 0 : 1, 0, 0)
                });
            }

            private Grid Line(UIElement[] cells)
            {
                var grid = new Grid();
                for (var i = 0; i < widths.Length; i++)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[i] > 0 ? new GridLength(widths[i]) : new GridLength(1, GridUnitType.Star) });
                    if (i >= cells.Length || cells[i] == null)
                    {
                        continue;
                    }

                    // the gap between columns
                    var cell = new Border { Child = cells[i], Margin = new Thickness(0, 0, i == widths.Length - 1 ? 0 : 12, 0) };
                    Grid.SetColumn(cell, i);
                    grid.Children.Add(cell);
                }

                return grid;
            }
        }

        /// <summary>One line of text that ends in "..." when it doesn't fit; the tooltip has all of it.</summary>
        public static TextBlock OneLine(string text, bool muted = false)
        {
            var block = muted ? Ui.Muted(text) : Ui.Text(text);
            block.MaxWidth = double.PositiveInfinity;
            block.TextWrapping = TextWrapping.NoWrap;
            block.TextTrimming = TextTrimming.CharacterEllipsis;
            block.ToolTip = text;
            return block;
        }

        /// <summary>A text box with grey text that shows while the box is empty.</summary>
        public static Grid Hint(TextBox box, string text)
        {
            var hint = new TextBlock
            {
                Text = text,
                Foreground = Tk.MutedBrush,
                IsHitTestVisible = false,
                Margin = new Thickness(11, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Action show = () => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += delegate { show(); };
            show();
            var cell = new Grid();
            cell.Children.Add(box);
            cell.Children.Add(hint);
            return cell;
        }

        /// <summary>Asks for one line of text; null if cancelled.</summary>
        public static string Input(Playnite.SDK.IPlayniteAPI api, string heading, string subtitle, string start, string ok = "Save")
        {
            if (!Application.Current.Dispatcher.CheckAccess())
            {
                return (string)Application.Current.Dispatcher.Invoke(new Func<string>(() => Input(api, heading, subtitle, start, ok)));
            }

            var box = Field(new TextBox { Text = start ?? string.Empty });
            var yes = new Button { Content = ok, IsDefault = true, Tag = Look.Primary };
            var window = Shell(api, heading, subtitle, box, null, yes, new Button { Content = "Cancel", IsCancel = true });
            window.Width = 560;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            window.Loaded += delegate
            {
                box.Focus();
                box.SelectAll();
            };
            yes.Click += delegate { window.DialogResult = true; };
            return window.ShowDialog() == true ? box.Text : null;
        }

        /// <summary>
        /// A window whose body is given as XAML; returns the body if the main button was clicked, else null.
        /// A width of NaN fits the window to its content.
        /// </summary>
        public static FrameworkElement FromXaml(Playnite.SDK.IPlayniteAPI api, string heading, string subtitle, string xaml, string ok, double width,
            bool enterIsOk, UIElement footerLeft, Action<FrameworkElement> setup)
        {
            var body = (FrameworkElement)XamlReader.Parse(Tk.Fill(xaml));
            var yes = new Button { Content = ok, IsDefault = enterIsOk, Tag = Look.Primary };
            var window = Shell(api, heading, subtitle, PageParts.Scroll(body), footerLeft, yes, new Button { Content = "Cancel", IsCancel = true });
            if (double.IsNaN(width))
            {
                window.SizeToContent = SizeToContent.WidthAndHeight;
            }
            else
            {
                window.Width = width;
                window.SizeToContent = SizeToContent.Height;
            }

            window.MaxHeight = SystemParameters.WorkArea.Height;
            window.ResizeMode = ResizeMode.NoResize;
            yes.Click += delegate { window.DialogResult = true; };
            setup(body);
            return window.ShowDialog() == true ? body : null;
        }

        /// <summary>A group in a result window: a colored title with its lines (name, detail) under it. Nothing when there are no lines.</summary>
        public static void AddGroup(Panel panel, string title, Brush color, IList<string[]> lines)
        {
            if (lines.Count == 0)
            {
                return;
            }

            var head = Ui.Bold(title);
            head.Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 12, 0, 4);
            if (color != null)
            {
                head.Foreground = color;
            }

            panel.Children.Add(head);
            foreach (var line in lines)
            {
                var text = Ui.Text(line[0]);
                text.Margin = new Thickness(0, 2, 0, 2);
                if (line.Length > 1 && !string.IsNullOrEmpty(line[1]))
                {
                    text.Inlines.Add(new System.Windows.Documents.Run("   " + line[1]) { Foreground = Tk.MutedBrush, FontSize = 12 });
                }

                panel.Children.Add(text);
            }
        }
    }
}
