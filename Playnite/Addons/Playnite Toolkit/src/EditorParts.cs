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

            var all = new StackPanel();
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
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(358) });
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
