using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace ScreenshotGallery
{
    /// <summary>
    /// Full-size viewer, opened by clicking the screenshot (so taking focus here is expected).
    ///  - ← → / wheel / arrow buttons / thumbnail strip: browse
    ///  - click the image: zoom to actual size at that spot; drag to pan; wheel zooms in and out; click again to fit
    ///  - Esc: leave zoom, then close. Right-click: close.
    /// </summary>
    public class FullscreenViewer : Window
    {
        private static readonly double[] ZoomSteps = { 1.0, 1.5, 2.0, 3.0, 4.0 };

        private readonly ScreenshotGalleryPlugin plugin;
        private readonly Game game;
        private readonly List<Shot> shots;

        private readonly ScrollViewer scroller;
        private readonly Image image;
        private readonly TextBlock counter;
        private readonly TextBlock status;
        private readonly ScrollViewer strip;
        private readonly StackPanel stripPanel;
        private readonly Grid bottomBar;
        private readonly Button prevButton;
        private readonly Button nextButton;

        private int index;
        private int loadVersion;
        private BitmapSource current;

        // zoom state
        private bool zoomed;
        private double zoom = 1.0;      // 1.0 = one image pixel per screen pixel
        private Point dragStart;
        private Point dragOffset;
        private bool dragging;
        private bool dragMoved;

        public FullscreenViewer(ScreenshotGalleryPlugin plugin, Game game, List<Shot> shots, int startIndex)
        {
            this.plugin = plugin;
            this.game = game;
            this.shots = shots;
            index = startIndex;

            Title = game.Name + " - Screenshots";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0, 0, 0));
            ShowInTaskbar = false;

            try
            {
                var owner = plugin.PlayniteApi.Dialogs.GetCurrentAppWindow();
                if (owner != null && owner.IsVisible)
                {
                    Owner = owner;
                    WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
            }
            catch
            {
            }

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- image area
            image = new Image { Stretch = Stretch.Uniform, Cursor = Cursors.Hand };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            scroller = new ScrollViewer
            {
                Content = image,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Focusable = false,
                Margin = new Thickness(20, 20, 20, 10)
            };
            scroller.SizeChanged += delegate { if (!zoomed) FitImage(); };
            scroller.PreviewMouseLeftButtonDown += OnImageMouseDown;
            scroller.PreviewMouseMove += OnImageMouseMove;
            scroller.PreviewMouseLeftButtonUp += OnImageMouseUp;
            scroller.PreviewMouseWheel += OnWheel;

            status = new TextBlock
            {
                Foreground = Brushes.White,
                Opacity = 0.75,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            prevButton = NavButton("‹", HorizontalAlignment.Left);
            nextButton = NavButton("›", HorizontalAlignment.Right);
            prevButton.Click += delegate { ShowAt(index - 1); };
            nextButton.Click += delegate { ShowAt(index + 1); };

            var close = TopButton("✕", "Close (Esc)", new Thickness(0, 10, 10, 0));
            close.Width = 48;
            close.Click += delegate { Close(); };
            var openFile = TopButton("Open file", "Open this image in your default image viewer", new Thickness(0, 10, 66, 0));
            openFile.Click += delegate { OpenCurrentFile(); };

            var imageArea = new Grid();
            imageArea.Children.Add(scroller);
            imageArea.Children.Add(status);
            imageArea.Children.Add(prevButton);
            imageArea.Children.Add(nextButton);
            imageArea.Children.Add(openFile);
            imageArea.Children.Add(close);
            Grid.SetRow(imageArea, 0);
            root.Children.Add(imageArea);

            // ---- bottom: counter + thumbnails
            bottomBar = new Grid { Margin = new Thickness(20, 0, 20, 14) };
            bottomBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bottomBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            counter = new TextBlock
            {
                Foreground = Brushes.White,
                Opacity = 0.85,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(counter, 0);
            bottomBar.Children.Add(counter);

            stripPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            strip = new ScrollViewer
            {
                Content = stripPanel,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false
            };
            strip.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                strip.ScrollToHorizontalOffset(strip.HorizontalOffset - e.Delta);
                e.Handled = true;
            };
            Grid.SetRow(strip, 1);
            bottomBar.Children.Add(strip);
            Grid.SetRow(bottomBar, 1);
            root.Children.Add(bottomBar);

            Content = root;
            BuildStrip();

            KeyDown += OnKeyDown;
            MouseRightButtonUp += delegate { Close(); };
            Loaded += delegate { ShowAt(index); };
        }

        public int CurrentIndex
        {
            get { return index; }
        }

        // ------------------------------------------------------------ browsing

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    if (zoomed)
                    {
                        FitImage();
                    }
                    else
                    {
                        Close();
                    }

                    break;
                case Key.Left:
                case Key.Up:
                case Key.PageUp:
                    ShowAt(index - 1);
                    break;
                case Key.Right:
                case Key.Down:
                case Key.PageDown:
                case Key.Space:
                    ShowAt(index + 1);
                    break;
                case Key.Home:
                    ShowAt(0);
                    break;
                case Key.End:
                    ShowAt(shots.Count - 1);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        private async void ShowAt(int i)
        {
            if (shots.Count == 0)
            {
                return;
            }

            if (i < 0)
            {
                i = shots.Count - 1;
            }
            else if (i >= shots.Count)
            {
                i = 0;
            }

            index = i;
            var my = ++loadVersion;
            var shot = shots[i];
            counter.Text = (i + 1) + " / " + shots.Count + "   ·   " + (shot.Source ?? string.Empty) +
                           "   ·   ← → browse   ·   click to zoom   ·   Esc close";
            HighlightThumb(i);

            current = null;
            image.Source = null;
            FitImage();
            status.Text = "Loading…";

            try
            {
                var path = await plugin.Service.GetLocalImageAsync(game.Id, shot.Full, ImageKind.Full);
                if (my != loadVersion)
                {
                    return;
                }

                if (path == null)
                {
                    status.Text = "Couldn't load image";
                    return;
                }

                var bmp = await Task.Run(() => ViewerControl.LoadBitmap(path, 0, false));
                if (my != loadVersion)
                {
                    return;
                }

                current = bmp;
                image.Source = bmp;
                FitImage();
                status.Text = bmp == null ? "Couldn't load image" : string.Empty;

                if (i + 1 < shots.Count)
                {
                    var ignored = plugin.Service.GetLocalImageAsync(game.Id, shots[i + 1].Full, ImageKind.Full);
                }
            }
            catch
            {
                if (my == loadVersion)
                {
                    status.Text = "Couldn't load image";
                }
            }
        }

        private void BuildStrip()
        {
            stripPanel.Children.Clear();
            if (shots.Count < 2)
            {
                strip.Visibility = Visibility.Collapsed;
                return;
            }

            for (var i = 0; i < shots.Count; i++)
            {
                var thumb = new Image { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(thumb, BitmapScalingMode.HighQuality);
                var border = new Border
                {
                    Width = 128,
                    Height = 72,
                    Margin = new Thickness(3, 0, 3, 0),
                    BorderThickness = new Thickness(2),
                    BorderBrush = Brushes.Transparent,
                    Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                    Child = thumb,
                    Cursor = Cursors.Hand,
                    Opacity = 0.6,
                    Tag = i
                };
                border.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    ShowAt((int)((Border)s).Tag);
                };
                stripPanel.Children.Add(border);
                LoadThumb(thumb, shots[i].Thumb ?? shots[i].Full);
            }
        }

        private async void LoadThumb(Image target, string url)
        {
            try
            {
                var path = await plugin.Service.GetLocalImageAsync(game.Id, url, ImageKind.Thumb);
                if (path == null)
                {
                    return;
                }

                var bmp = await Task.Run(() => ViewerControl.LoadBitmap(path, 110, true));
                if (bmp != null)
                {
                    target.Source = bmp;
                }
            }
            catch
            {
            }
        }

        private void HighlightThumb(int i)
        {
            Brush accent = TryFindResource("GlyphBrush") as Brush ?? Brushes.White;
            for (var n = 0; n < stripPanel.Children.Count; n++)
            {
                var b = stripPanel.Children[n] as Border;
                if (b == null)
                {
                    continue;
                }

                b.BorderBrush = n == i ? accent : Brushes.Transparent;
                b.Opacity = n == i ? 1.0 : 0.6;
            }

            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (i >= stripPanel.Children.Count)
                {
                    return;
                }

                var item = stripPanel.Children[i] as FrameworkElement;
                if (item == null || item.ActualWidth <= 0)
                {
                    return;
                }

                double left;
                try
                {
                    left = item.TransformToAncestor(stripPanel).Transform(new Point(0, 0)).X;
                }
                catch
                {
                    return;
                }

                // keep the current thumbnail centred when the strip is wider than the screen
                strip.ScrollToHorizontalOffset(Math.Max(0, left + item.ActualWidth / 2 - strip.ViewportWidth / 2));
            }), DispatcherPriority.Loaded);
        }

        // ------------------------------------------------------------ zoom

        /// <summary>Back to "whole image fits the screen".</summary>
        private void FitImage()
        {
            zoomed = false;
            zoom = 1.0;
            image.Stretch = Stretch.Uniform;
            image.Margin = new Thickness(0);
            image.Width = Math.Max(0, scroller.ActualWidth);
            image.Height = Math.Max(0, scroller.ActualHeight);
            image.Cursor = current == null ? Cursors.Arrow : Cursors.Hand;
            scroller.ScrollToHorizontalOffset(0);
            scroller.ScrollToVerticalOffset(0);
            bottomBar.Visibility = Visibility.Visible;
            SetNavVisible(true);
        }

        /// <summary>Zoom so one image pixel = `level` screen pixels, keeping the point under the mouse in place.</summary>
        private void ZoomTo(double level, Point mouseInScroller)
        {
            if (current == null)
            {
                return;
            }

            // Where in the image (0..1) is the mouse right now?
            var imgPos = Mouse.GetPosition(image);
            var fx = image.ActualWidth > 0 ? Clamp01(imgPos.X / image.ActualWidth) : 0.5;
            var fy = image.ActualHeight > 0 ? Clamp01(imgPos.Y / image.ActualHeight) : 0.5;
            if (!zoomed)
            {
                // In fit mode the picture is letterboxed inside the Image element; correct for that.
                var shown = FittedRect();
                fx = shown.Width > 0 ? Clamp01((imgPos.X - shown.X) / shown.Width) : 0.5;
                fy = shown.Height > 0 ? Clamp01((imgPos.Y - shown.Y) / shown.Height) : 0.5;
            }

            var dpi = DeviceScale();
            var w = current.PixelWidth / dpi * level;
            var h = current.PixelHeight / dpi * level;

            zoomed = true;
            zoom = level;
            image.Stretch = Stretch.Fill;
            image.Width = w;
            image.Height = h;
            image.Cursor = Cursors.SizeAll;
            bottomBar.Visibility = Visibility.Collapsed;
            SetNavVisible(false);
            scroller.UpdateLayout();

            // Small images can be smaller than the screen even when zoomed: centre them.
            image.Margin = new Thickness(
                Math.Max(0, (scroller.ViewportWidth - w) / 2),
                Math.Max(0, (scroller.ViewportHeight - h) / 2), 0, 0);
            scroller.UpdateLayout();
            scroller.ScrollToHorizontalOffset(fx * w - mouseInScroller.X);
            scroller.ScrollToVerticalOffset(fy * h - mouseInScroller.Y);
        }

        private Rect FittedRect()
        {
            if (current == null || image.ActualWidth <= 0 || image.ActualHeight <= 0)
            {
                return new Rect(0, 0, image.ActualWidth, image.ActualHeight);
            }

            var scale = Math.Min(image.ActualWidth / current.PixelWidth, image.ActualHeight / current.PixelHeight);
            var w = current.PixelWidth * scale;
            var h = current.PixelHeight * scale;
            return new Rect((image.ActualWidth - w) / 2, (image.ActualHeight - h) / 2, w, h);
        }

        private double FitScale()
        {
            // the zoom level (in image pixels per screen pixel) that "fit" corresponds to
            if (current == null || scroller.ActualWidth <= 0)
            {
                return 1.0;
            }

            var dpi = DeviceScale();
            return Math.Min(scroller.ActualWidth / (current.PixelWidth / dpi), scroller.ActualHeight / (current.PixelHeight / dpi));
        }

        private double DeviceScale()
        {
            try
            {
                var source = PresentationSource.FromVisual(this);
                if (source != null && source.CompositionTarget != null)
                {
                    return source.CompositionTarget.TransformToDevice.M11;
                }
            }
            catch
            {
            }

            return 1.0;
        }

        private static double Clamp01(double v)
        {
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }

        private void OnImageMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!(e.OriginalSource is Image) && !zoomed)
            {
                return; // clicks on buttons etc. behave normally
            }

            dragging = true;
            dragMoved = false;
            dragStart = e.GetPosition(scroller);
            dragOffset = new Point(scroller.HorizontalOffset, scroller.VerticalOffset);
            scroller.CaptureMouse();
            e.Handled = true;
        }

        private void OnImageMouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging)
            {
                return;
            }

            var p = e.GetPosition(scroller);
            if (Math.Abs(p.X - dragStart.X) > 4 || Math.Abs(p.Y - dragStart.Y) > 4)
            {
                dragMoved = true;
            }

            if (zoomed && dragMoved)
            {
                scroller.ScrollToHorizontalOffset(dragOffset.X - (p.X - dragStart.X));
                scroller.ScrollToVerticalOffset(dragOffset.Y - (p.Y - dragStart.Y));
            }
        }

        private void OnImageMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!dragging)
            {
                return;
            }

            dragging = false;
            scroller.ReleaseMouseCapture();
            e.Handled = true;
            if (dragMoved)
            {
                return; // that was a pan, not a click
            }

            if (zoomed)
            {
                FitImage();
            }
            else if (current != null)
            {
                // Actual size, or 2x for pictures that already fit at actual size.
                ZoomTo(FitScale() >= 1.0 ? 2.0 : 1.0, e.GetPosition(scroller));
            }
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (!zoomed)
            {
                ShowAt(index + (e.Delta > 0 ? -1 : 1));
                return;
            }

            // zoomed: wheel steps through zoom levels; zooming out past the first step goes back to fit
            var pos = e.GetPosition(scroller);
            var step = Array.IndexOf(ZoomSteps, zoom);
            if (step < 0)
            {
                step = 0;
            }

            step += e.Delta > 0 ? 1 : -1;
            if (step < 0)
            {
                FitImage();
            }
            else if (step < ZoomSteps.Length)
            {
                ZoomTo(ZoomSteps[step], pos);
            }
        }

        // ------------------------------------------------------------ bits

        private void SetNavVisible(bool visible)
        {
            var v = visible && shots.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            prevButton.Visibility = v;
            nextButton.Visibility = v;
        }

        private static Button NavButton(string text, HorizontalAlignment side)
        {
            return new Button
            {
                Content = text,
                FontSize = 44,
                Width = 64,
                Height = 120,
                Padding = new Thickness(0, 0, 0, 8),
                HorizontalAlignment = side,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0),
                Focusable = false,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
        }

        private static Button TopButton(string text, string tip, Thickness margin)
        {
            return new Button
            {
                Content = text,
                FontSize = 14,
                Height = 40,
                Padding = new Thickness(12, 0, 12, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = margin,
                Focusable = false,
                ToolTip = tip
            };
        }

        private async void OpenCurrentFile()
        {
            try
            {
                var path = await plugin.Service.GetLocalImageAsync(game.Id, shots[index].Full, ImageKind.Full);
                if (path != null)
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
            catch
            {
            }
        }
    }
}
