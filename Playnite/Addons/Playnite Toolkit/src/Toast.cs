using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>
    /// A note at the top center of Playnite for "it's done" messages. It closes itself,
    /// stays while the mouse is over it, and a click closes it (opening a folder first if it has one).
    /// Errors and questions still use real message boxes.
    /// </summary>
    internal static class Toast
    {
        private const int Shadow = 24;
        private static Window current;

        public static void Show(IPlayniteAPI api, string message, string folder = null)
        {
            // Waits until Playnite is idle: if the Toolkit window is coming back after a tool, the notice
            // is then made after it, so it sits on top and can still be clicked.
            Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    Open(api, message, folder);
                }
                catch (Exception ex)
                {
                    LogManager.GetLogger().Error(ex, "Playnite Toolkit: couldn't show a notice");
                    api.Dialogs.ShowMessage(message, ToolkitPlugin.Title);
                }
            }));
        }

        private static void Open(IPlayniteAPI api, string message, string folder)
        {
            if (current != null)
            {
                current.Close();
            }

            var canOpen = !string.IsNullOrEmpty(folder) && Directory.Exists(folder);
            // A solid accent strip with the title, so the notice stands out from the page behind it.
            var heading = new DockPanel();
            var icon = Line("\uE946", 18);
            icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 10, 0);
            icon.Foreground = Brushes.White;
            heading.Children.Add(icon);
            var title = Line(ToolkitPlugin.Title, 16);
            title.FontWeight = FontWeights.Bold;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Foreground = Brushes.White;
            heading.Children.Add(title);
            var strip = new Border { Child = heading, Padding = new Thickness(18, 9, 18, 9) };

            var stack = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
            var body = Line(message, 19);
            body.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            stack.Children.Add(body);
            if (canOpen)
            {
                var hint = Line("Click to Open the Folder", 14);
                hint.Margin = new Thickness(0, 10, 0, 0);
                hint.SetResourceReference(TextBlock.ForegroundProperty, "GlyphBrush");
                stack.Children.Add(hint);
            }

            var whole = new StackPanel();
            whole.Children.Add(strip);
            whole.Children.Add(stack);
            var frame = new Border
            {
                Child = whole,
                Width = 520,
                BorderThickness = new Thickness(2),
                Cursor = Cursors.Hand,
                // Room around the box for its shadow.
                Margin = new Thickness(Shadow),
                Effect = new DropShadowEffect { BlurRadius = Shadow, ShadowDepth = 4, Direction = 270, Opacity = 0.7 }
            };
            var window = new Window
            {
                Content = frame,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                ShowInTaskbar = false,
                ShowActivated = false,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Opacity = 0
            };
            // No Owner on purpose: Playnite darkens a window that owns another one, and it never
            // notices a plain window like this closing, so the darkening would stay until a restart.
            var app = Application.Current;
            var main = app.MainWindow;
            if (main != null)
            {
                window.FontFamily = main.FontFamily;
            }

            // On top of Playnite's windows, but not of other programs.
            window.Topmost = app.Windows.Cast<Window>().Any(w => w.IsActive);
            EventHandler activated = delegate { window.Topmost = true; };
            EventHandler deactivated = delegate { window.Topmost = false; };
            app.Activated += activated;
            app.Deactivated += deactivated;
            window.Closed += delegate
            {
                app.Activated -= activated;
                app.Deactivated -= deactivated;
            };

            frame.Background = frame.TryFindResource("PopupBackgroundBrush") as Brush
                ?? Application.Current.TryFindResource("PopupBackgroundBrush") as Brush
                ?? new SolidColorBrush(Color.FromRgb(32, 33, 36));
            var accent = frame.TryFindResource("GlyphBrush") as Brush
                ?? Application.Current.TryFindResource("GlyphBrush") as Brush
                ?? new SolidColorBrush(Color.FromRgb(30, 144, 255));
            frame.BorderBrush = accent;
            strip.Background = accent;

            // Longer messages stay longer: 6 to 16 seconds.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Min(16, 6 + message.Length / 40)) };
            timer.Tick += delegate { window.Close(); };
            frame.MouseEnter += delegate { timer.Stop(); };
            frame.MouseLeave += delegate { timer.Start(); };
            frame.MouseLeftButtonUp += delegate
            {
                if (canOpen)
                {
                    Process.Start(folder);
                }

                window.Close();
            };
            window.Loaded += delegate
            {
                Place(window, main);
                // Fades in while dropping into place; the movement is what catches the eye.
                var time = new Duration(TimeSpan.FromMilliseconds(350));
                window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, time));
                window.BeginAnimation(Window.TopProperty,
                    new DoubleAnimation(window.Top - 30, window.Top, time) { EasingFunction = new CubicEase() });
            };
            window.Closed += delegate
            {
                timer.Stop();
                if (current == window)
                {
                    current = null;
                }
            };
            current = window;
            window.Show();
            timer.Start();
        }

        /// <summary>Top center of the Playnite window, under its toolbar (of the screen if that can't be worked out).</summary>
        private static void Place(Window window, Window owner)
        {
            var area = SystemParameters.WorkArea;
            var top = new Point(area.Left + (area.Width / 2), area.Top);
            var content = owner == null ? null : owner.Content as FrameworkElement;
            var source = owner == null ? null : PresentationSource.FromVisual(owner);
            if (content != null && source != null && owner.WindowState != WindowState.Minimized && content.ActualWidth > 500)
            {
                var pixels = content.PointToScreen(new Point(content.ActualWidth / 2, 0));
                top = source.CompositionTarget.TransformFromDevice.Transform(pixels);
            }

            window.Left = top.X - (window.ActualWidth / 2);
            window.Top = top.Y + 60 - Shadow;
        }

        private static TextBlock Line(string text, double size)
        {
            var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return block;
        }
    }
}
