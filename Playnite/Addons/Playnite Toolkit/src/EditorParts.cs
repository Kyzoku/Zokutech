using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PlayniteToolkit
{
    /// <summary>Pieces the Set Image window and the header and cover builder share, so both look the same.</summary>
    internal static class EditorParts
    {
        private const string PlaceXaml = @"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""Button"">
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Template"">
        <Setter.Value>
            <ControlTemplate TargetType=""Button"">
                <Border x:Name=""bd"" CornerRadius=""3"" Background=""@CONTROL@"" BorderBrush=""@MUTED@"" BorderThickness=""1""/>
                <ControlTemplate.Triggers>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter TargetName=""bd"" Property=""Background"" Value=""@MENUHOVER@""/>
                    </Trigger>
                    <Trigger Property=""Tag"" Value=""Selected"">
                        <Setter TargetName=""bd"" Property=""Background"" Value=""@MENUHOVER@""/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>";

        private const string ThumbXaml = @"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""Button"">
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""BorderBrush"" Value=""@TILEBORDER@""/>
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""Template"">
        <Setter.Value>
            <ControlTemplate TargetType=""Button"">
                <Border CornerRadius=""4"" Background=""{TemplateBinding Background}""
                        BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""2"">
                    <ContentPresenter/>
                </Border>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
    <Style.Triggers>
        <Trigger Property=""IsMouseOver"" Value=""True"">
            <Setter Property=""BorderBrush"" Value=""@MUTED@""/>
        </Trigger>
        <Trigger Property=""Tag"" Value=""Selected"">
            <Setter Property=""BorderBrush"" Value=""@ACCENT@""/>
        </Trigger>
    </Style.Triggers>
</Style>";

        private const string TileXaml = @"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""RadioButton"">
    <Setter Property=""Margin"" Value=""0,0,14,0""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Template"">
        <Setter.Value>
            <ControlTemplate TargetType=""RadioButton"">
                <Border x:Name=""frame"" BorderThickness=""2"" CornerRadius=""10"" Padding=""8,6"" BorderBrush=""@TILEBORDER@"" Background=""@TILE@"">
                    <ContentPresenter/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property=""IsChecked"" Value=""True"">
                        <Setter TargetName=""frame"" Property=""BorderBrush"" Value=""@ACCENT@""/>
                        <Setter TargetName=""frame"" Property=""Background"" Value=""@TINT@""/>
                    </Trigger>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter TargetName=""frame"" Property=""Background"" Value=""@TILEHOVER@""/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>";

        private const string GameRowXaml = @"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""ListBoxItem"">
    <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
    <Setter Property=""Margin"" Value=""0,0,4,4""/>
    <Setter Property=""Template"">
        <Setter.Value>
            <ControlTemplate TargetType=""ListBoxItem"">
                <Border x:Name=""bd"" CornerRadius=""8"" Background=""Transparent"" SnapsToDevicePixels=""True"">
                    <DockPanel>
                        <Border x:Name=""bar"" DockPanel.Dock=""Left"" Width=""3"" CornerRadius=""1.5"" Margin=""2,6,0,6"" Background=""Transparent""/>
                        <ContentPresenter Margin=""8,8,8,9""/>
                    </DockPanel>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter TargetName=""bd"" Property=""Background"" Value=""@TILEHOVER@""/>
                    </Trigger>
                    <Trigger Property=""IsSelected"" Value=""True"">
                        <Setter TargetName=""bd"" Property=""Background"" Value=""@TILEHOVER@""/>
                        <Setter TargetName=""bar"" Property=""Background"" Value=""@ACCENT@""/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>";

        /// <summary>
        /// Lets a list be dragged with the left button, also when the drag starts on a picture. A press that hardly
        /// moves is still a click; once the list moves, the picture under the pointer isn't clicked any more.
        /// </summary>
        public static void DragScroll(ScrollViewer scroll, bool sideways)
        {
            var pressed = false;
            var dragging = false;
            var from = new Point();
            var start = 0.0;
            Action end = () =>
            {
                pressed = false;
                dragging = false;
                scroll.ForceCursor = false;
                scroll.Cursor = null;
            };
            scroll.PreviewMouseLeftButtonDown += (s, e) =>
            {
                end();
                for (var at = e.OriginalSource as DependencyObject; at != null && at != scroll; at = at is Visual ? VisualTreeHelper.GetParent(at) : null)
                {
                    if (at is System.Windows.Controls.Primitives.ScrollBar)
                    {
                        return; // the scroll bar works as always
                    }
                }

                pressed = (sideways ? scroll.ScrollableWidth : scroll.ScrollableHeight) > 0;
                from = e.GetPosition(scroll);
                start = sideways ? scroll.HorizontalOffset : scroll.VerticalOffset;
            };
            scroll.PreviewMouseMove += (s, e) =>
            {
                if (!pressed)
                {
                    return;
                }

                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    end();
                    return;
                }

                var moved = e.GetPosition(scroll) - from;
                var way = sideways ? moved.X : moved.Y;
                if (!dragging)
                {
                    if (Math.Abs(way) < 6)
                    {
                        return;
                    }

                    if (!scroll.CaptureMouse()) // takes the mouse from the picture, so letting go doesn't click it
                    {
                        pressed = false;
                        return;
                    }

                    dragging = true;
                    scroll.Cursor = sideways ? Cursors.SizeWE : Cursors.SizeNS;
                    scroll.ForceCursor = true;
                }

                if (sideways)
                {
                    scroll.ScrollToHorizontalOffset(start - way);
                }
                else
                {
                    scroll.ScrollToVerticalOffset(start - way);
                }

                e.Handled = true;
            };
            scroll.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (dragging)
                {
                    e.Handled = true;
                    scroll.ReleaseMouseCapture();
                }

                end();
            };
            scroll.LostMouseCapture += (s, e) =>
            {
                if (e.OriginalSource == scroll) // also raised when a picture gives the mouse up
                {
                    end();
                }
            };
        }

        /// <summary>A clickable tile for a header, cover or background, as in the Set Image window.</summary>
        public static Style TileStyle()
        {
            return (Style)XamlReader.Parse(Tk.Fill(TileXaml));
        }

        /// <summary>A game with its tick boxes in a list; the open one gets an accent bar.</summary>
        public static Style GameRowStyle()
        {
            return (Style)XamlReader.Parse(Tk.Fill(GameRowXaml));
        }

        /// <summary>A small rounded status word: 1 good, 2 needs a look, 0 neutral.</summary>
        public static Border Pill(string text, int tone)
        {
            var color = tone == 1 ? Color.FromRgb(46, 125, 79) : tone == 2 ? Color.FromRgb(201, 106, 18) : Color.FromArgb(64, 255, 255, 255);
            return new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 1, 8, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(color),
                Child = new TextBlock { Text = text, FontSize = 11, Foreground = Brushes.White }
            };
        }

        /// <summary>The line above a ticked list: the count on the left, All and None on the right.</summary>
        public static FrameworkElement TickBar(TextBlock count, IList<CheckBox> boxes)
        {
            var all = new Button { Content = "All", ToolTip = "Select All", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            var none = new Button { Content = "None", ToolTip = "Deselect All", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            all.Click += delegate
            {
                foreach (var box in boxes.Where(b => b.IsEnabled))
                {
                    box.IsChecked = true;
                }
            };
            none.Click += delegate
            {
                foreach (var box in boxes)
                {
                    box.IsChecked = false;
                }
            };
            var row = new DockPanel { Margin = new Thickness(6, 0, 6, 8) };
            DockPanel.SetDock(none, Dock.Right);
            DockPanel.SetDock(all, Dock.Right);
            row.Children.Add(none);
            row.Children.Add(all);
            row.Children.Add(count);
            return row;
        }

        /// <summary>A square of the placement grid: filled and outlined like the Toolkit's check boxes.</summary>
        public static Style PlaceStyle()
        {
            return (Style)XamlReader.Parse(Tk.Fill(PlaceXaml));
        }

        /// <summary>A small picture in the strip; the chosen one gets the accent outline.</summary>
        public static Style ThumbStyle()
        {
            return (Style)XamlReader.Parse(Tk.Fill(ThumbXaml));
        }

        /// <summary>The buttons of a joined row made with Ui.Segmented, with tighter sides so long rows fit.</summary>
        public static List<Button> Buttons(FrameworkElement segmented)
        {
            var row = (Panel)((Border)segmented).Child;
            var buttons = row.Children.OfType<Button>().ToList();
            foreach (var button in buttons)
            {
                button.Padding = new Thickness(10, 4, 10, 4);
            }

            return buttons;
        }

        /// <summary>Shows one button of a joined row as the chosen one.</summary>
        public static void Mark(IList<Button> buttons, int index)
        {
            for (var i = 0; i < buttons.Count; i++)
            {
                buttons[i].Tag = i == index ? Look.Selected : null;
            }
        }

        /// <summary>The size Playnite shows this kind of picture at (a background is made to fit the side panel).</summary>
        public static Size RealSize(ImageKind kind)
        {
            return kind == ImageKind.Cover ? new Size(175, 262) : kind == ImageKind.Background ? new Size(314, 101) : new Size(314, 147);
        }

        /// <summary>The new picture and the one the game has now, at the size Playnite shows them. "toggle" shows one at a time.</summary>
        public static FrameworkElement Real(ImageKind kind, FrameworkElement fresh, BitmapSource current, bool toggle)
        {
            var size = RealSize(kind);
            var now = new Grid { Width = size.Width, Height = size.Height, HorizontalAlignment = HorizontalAlignment.Left };
            if (current == null)
            {
                var none = Ui.Muted("No Picture Yet");
                none.HorizontalAlignment = HorizontalAlignment.Center;
                none.VerticalAlignment = VerticalAlignment.Center;
                now.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = Tk.TileBorderBrush, Child = none });
            }
            else
            {
                var picture = new Image { Source = current, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                now.Children.Add(picture);
            }

            fresh.Width = size.Width;
            fresh.Height = size.Height;
            fresh.HorizontalAlignment = HorizontalAlignment.Left;

            var title = Ui.Bold(kind == ImageKind.Background ? "Preview" : "Real Size");
            title.VerticalAlignment = VerticalAlignment.Center;
            var nowTitle = Ui.Muted("Current");
            if (kind == ImageKind.Cover)
            {
                var left = new StackPanel();
                title.Margin = new Thickness(0, 0, 0, 8);
                left.Children.Add(title);
                left.Children.Add(fresh);
                var right = new StackPanel();
                nowTitle.Margin = new Thickness(0, 0, 0, 8);
                right.Children.Add(nowTitle);
                right.Children.Add(now);
                var both = new DockPanel { LastChildFill = false };
                DockPanel.SetDock(right, Dock.Right);
                both.Children.Add(left);
                both.Children.Add(right);
                return both;
            }

            var all = new StackPanel { Width = size.Width, HorizontalAlignment = HorizontalAlignment.Left };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 9), LastChildFill = false };
            head.Children.Add(title);
            all.Children.Add(head);
            if (toggle && current == null)
            {
                all.Children.Add(fresh);
                return all; // nothing to compare with
            }

            if (toggle)
            {
                now.Visibility = Visibility.Collapsed;
                var choice = Ui.Segmented(new[] { "New", "Current" }, 0, i =>
                {
                    fresh.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                    now.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
                });
                Buttons(choice);
                DockPanel.SetDock(choice, Dock.Right);
                head.Children.Add(choice);
                all.Children.Add(fresh);
                all.Children.Add(now);
                return all;
            }

            all.Children.Add(fresh);
            nowTitle.Margin = new Thickness(0, 14, 0, 8);
            all.Children.Add(nowTitle);
            all.Children.Add(now);
            return all;
        }

        /// <summary>
        /// The body of the editor: the big picture, the strip and the controls. Wide pictures have the strip below them;
        /// a cover has its real size and the strip beside it.
        /// </summary>
        public static Grid Arrange(bool tall, FrameworkElement stage, FrameworkElement real, FrameworkElement strip, FrameworkElement controls)
        {
            var grid = new Grid();
            var stageTile = Dlg.Tile(stage, new Thickness(12));
            var side = new DockPanel();
            var sideTile = Dlg.Tile(side, new Thickness(14, 12, 14, 12));
            sideTile.Margin = new Thickness(14, 0, 0, 0);

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = tall ? new GridLength(411) : new GridLength(0) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(386) });
            Grid.SetColumn(sideTile, 2);
            Grid.SetRowSpan(sideTile, 2);
            if (tall)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                Grid.SetRowSpan(stageTile, 2);
                var realTile = Dlg.Tile(real, new Thickness(14, 10, 14, 12));
                realTile.Margin = new Thickness(14, 0, 0, 14);
                Grid.SetColumn(realTile, 1);
                grid.Children.Add(realTile);
                strip.Margin = new Thickness(14, 0, 0, 0);
                Grid.SetColumn(strip, 1);
                Grid.SetRow(strip, 1);
            }
            else
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                real.Margin = new Thickness(0, 0, 0, 14);
                DockPanel.SetDock(real, Dock.Top);
                side.Children.Add(real);
                strip.Margin = new Thickness(0, 14, 0, 0);
                Grid.SetRow(strip, 1);
            }

            side.Children.Add(controls);
            grid.Children.Add(stageTile);
            grid.Children.Add(strip);
            grid.Children.Add(sideTile);
            return grid;
        }

        /// <summary>Four corner handles on a canvas, in the order top left, top right, bottom left, bottom right.</summary>
        public static Rectangle[] Grips(Canvas canvas)
        {
            var grips = new Rectangle[4];
            for (var i = 0; i < 4; i++)
            {
                grips[i] = new Rectangle
                {
                    Width = 12,
                    Height = 12,
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = Brushes.White,
                    Stroke = Tk.AccentBrush,
                    StrokeThickness = 1.5,
                    Cursor = i == 0 || i == 3 ? Cursors.SizeNWSE : Cursors.SizeNESW
                };
                canvas.Children.Add(grips[i]);
            }

            return grips;
        }

        /// <summary>Puts the handles on the corners of "r" (in the canvas's own units).</summary>
        public static void PlaceGrips(Rectangle[] grips, Rect r)
        {
            for (var i = 0; i < 4; i++)
            {
                Canvas.SetLeft(grips[i], (i % 2 == 0 ? r.Left : r.Right) - grips[i].Width / 2);
                Canvas.SetTop(grips[i], (i < 2 ? r.Top : r.Bottom) - grips[i].Height / 2);
            }
        }

        /// <summary>A drop-down menu button; the menu opens below it.</summary>
        public static Button MenuButton(string text, IEnumerable<Tuple<string, Action>> entries)
        {
            var button = new Button { Content = text + " \u25BE", Padding = new Thickness(10, 4, 10, 4) };
            var menu = new ContextMenu();
            foreach (var entry in entries)
            {
                var run = entry.Item2;
                var item = new MenuItem { Header = entry.Item1 };
                item.Click += delegate { run(); };
                menu.Items.Add(item);
            }

            Look.Dress(menu);
            button.Click += delegate
            {
                menu.PlacementTarget = button;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            return button;
        }
    }
}
