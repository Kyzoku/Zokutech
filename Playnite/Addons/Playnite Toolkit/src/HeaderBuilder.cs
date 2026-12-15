using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Makes a header for a game that has none: a logo placed on a background.</summary>
    internal static class HeaderBuilder
    {
        private const double Width = 920;
        private const double Height = 430;
        private const double Shown = 0.75; // the 920 x 430 picture is drawn at this size

        private const string Xaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"" Width=""690"">
    <WrapPanel x:Name=""pnlBack"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Background:"" Width=""90"" VerticalAlignment=""Center""/>
    </WrapPanel>
    <WrapPanel x:Name=""pnlLogo"" Margin=""0,8,0,0"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Logo:"" Width=""90"" VerticalAlignment=""Center""/>
    </WrapPanel>
    <Border Background=""#808080"" Margin=""0,10,0,0"" Width=""690"" Height=""322.5"">
        <Canvas x:Name=""cnv"" Width=""690"" Height=""322.5"" ClipToBounds=""True""/>
    </Border>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Drag the logo or the background to move it."" Margin=""0,6,0,6""/>
    <DockPanel>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Logo size"" Width=""110""/>
        <Slider x:Name=""sldLogo"" Minimum=""0.1"" Maximum=""1.5"" Value=""0.6""/>
    </DockPanel>
    <DockPanel Margin=""0,4,0,0"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Background zoom"" Width=""110""/>
        <Slider x:Name=""sldZoom"" Minimum=""1"" Maximum=""3"" Value=""1""/>
    </DockPanel>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,12,0,0"">
        <Button x:Name=""btnOk"" Content=""Use this header"" Padding=""15,5"" Margin=""0,0,10,0"" IsEnabled=""False""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
</StackPanel>";

        /// <summary>The finished picture saved into "folder", or null if cancelled.</summary>
        public static string Build(IPlayniteAPI api, ImageSources sources, Game game, BitmapSource currentBackground, string folder)
        {
            var content = (FrameworkElement)XamlReader.Parse(Xaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            window.Title = "Build a header for " + game.Name;
            window.Content = content;
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.ResizeMode = ResizeMode.NoResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var canvas = (Canvas)content.FindName("cnv");
            var logoSize = (Slider)content.FindName("sldLogo");
            var zoom = (Slider)content.FindName("sldZoom");
            var ok = (Button)content.FindName("btnOk");

            BitmapSource back = currentBackground;
            BitmapSource logo = null;
            var noLogo = false; // "No logo": the header is the background alone
            var backCenter = new Point(Width / 2, Height / 2);
            var logoCenter = new Point(Width / 2, Height / 2);
            var backImage = new Image { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll };
            var logoImage = new Image { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll };
            canvas.Children.Add(backImage);
            canvas.Children.Add(logoImage);

            // where each picture sits, in the 920 x 430 picture
            Func<Rect> backRect = () =>
            {
                var scale = Math.Max(Width / back.PixelWidth, Height / back.PixelHeight) * zoom.Value;
                var w = back.PixelWidth * scale;
                var h = back.PixelHeight * scale;
                // the background always covers the whole header
                backCenter.X = Math.Max(Width - w / 2, Math.Min(w / 2, backCenter.X));
                backCenter.Y = Math.Max(Height - h / 2, Math.Min(h / 2, backCenter.Y));
                return new Rect(backCenter.X - w / 2, backCenter.Y - h / 2, w, h);
            };
            Func<Rect> logoRect = () =>
            {
                // size 1 = as big as fits
                var scale = Math.Min(Width / logo.PixelWidth, Height / logo.PixelHeight) * logoSize.Value;
                var w = logo.PixelWidth * scale;
                var h = logo.PixelHeight * scale;
                return new Rect(logoCenter.X - w / 2, logoCenter.Y - h / 2, w, h);
            };

            Action<Image, BitmapSource, Func<Rect>> place = (image, source, rect) =>
            {
                image.Source = source;
                if (source == null)
                {
                    return;
                }

                var r = rect();
                image.Width = r.Width * Shown;
                image.Height = r.Height * Shown;
                Canvas.SetLeft(image, r.X * Shown);
                Canvas.SetTop(image, r.Y * Shown);
            };
            Action draw = () =>
            {
                place(backImage, back, backRect);
                place(logoImage, logo, logoRect);
                logoImage.Visibility = logo == null ? Visibility.Collapsed : Visibility.Visible;
                logoSize.IsEnabled = logo != null;
                ok.IsEnabled = back != null && (logo != null || noLogo);
            };

            var dragging = false;
            var last = new Point();
            Action<Image, bool> drag = (image, isLogo) =>
            {
                image.MouseLeftButtonDown += (s, e) =>
                {
                    dragging = true;
                    last = e.GetPosition(canvas);
                    image.CaptureMouse();
                };
                image.MouseMove += (s, e) =>
                {
                    if (!dragging || !image.IsMouseCaptured)
                    {
                        return;
                    }

                    var now = e.GetPosition(canvas);
                    var dx = (now.X - last.X) / Shown;
                    var dy = (now.Y - last.Y) / Shown;
                    last = now;
                    if (isLogo)
                    {
                        logoCenter = new Point(Math.Max(0, Math.Min(Width, logoCenter.X + dx)), Math.Max(0, Math.Min(Height, logoCenter.Y + dy)));
                    }
                    else
                    {
                        backCenter = new Point(backCenter.X + dx, backCenter.Y + dy);
                    }

                    draw();
                };
                image.MouseLeftButtonUp += delegate
                {
                    dragging = false;
                    image.ReleaseMouseCapture();
                };
            };
            drag(backImage, false);
            drag(logoImage, true);
            logoSize.ValueChanged += delegate { draw(); };
            zoom.ValueChanged += delegate { draw(); };

            Action<string, string, Func<string>> add = (panelName, text, choose) =>
            {
                var button = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
                button.Click += delegate
                {
                    try
                    {
                        var path = choose();
                        if (path == null)
                        {
                            return;
                        }

                        var picture = MediaBorders.Load(path);
                        if (panelName == "pnlLogo")
                        {
                            logo = picture;
                            noLogo = false;
                            logoCenter = new Point(Width / 2, Height / 2);
                        }
                        else
                        {
                            back = picture;
                            backCenter = new Point(Width / 2, Height / 2);
                        }

                        draw();
                    }
                    catch (Exception ex)
                    {
                        api.Dialogs.ShowErrorMessage("Couldn't use that picture.\n\n" + ex.Message, "Playnite Toolkit");
                    }
                };
                ((WrapPanel)content.FindName(panelName)).Children.Add(button);
            };

            Func<ImageSite, ImageKind, string> fromSite = (site, kind) =>
            {
                if (!sources.IsReady(site))
                {
                    sources.Setup();
                    if (!sources.IsReady(site))
                    {
                        return null;
                    }
                }

                var into = Path.Combine(folder, kind.ToString());
                Directory.CreateDirectory(into);
                return ImagePicker.Pick(api, sources, site, game, kind, into);
            };
            Func<string> fromFile = () =>
            {
                var chosen = api.Dialogs.SelectFile("Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif");
                return string.IsNullOrEmpty(chosen) ? null : chosen;
            };

            add("pnlBack", "Steam", () => fromSite(ImageSite.Steam, ImageKind.Background));
            add("pnlBack", "SteamGridDB", () => fromSite(ImageSite.SteamGridDb, ImageKind.Background));
            add("pnlBack", "IGDB", () => fromSite(ImageSite.Igdb, ImageKind.Background));
            add("pnlBack", "A file...", fromFile);
            add("pnlLogo", "Steam", () => fromSite(ImageSite.Steam, ImageKind.Logo));
            add("pnlLogo", "SteamGridDB", () => fromSite(ImageSite.SteamGridDb, ImageKind.Logo));
            add("pnlLogo", "A file...", fromFile);
            var none = new Button { Content = "No logo", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            none.Click += delegate
            {
                logo = null;
                noLogo = true;
                draw();
            };
            ((WrapPanel)content.FindName("pnlLogo")).Children.Add(none);

            string result = null;
            ok.Click += delegate
            {
                var visual = new DrawingVisual();
                var group = new DrawingGroup();
                RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
                group.Children.Add(new ImageDrawing(back, backRect()));
                if (logo != null)
                {
                    group.Children.Add(new ImageDrawing(logo, logoRect()));
                }

                using (var dc = visual.RenderOpen())
                {
                    dc.PushClip(new RectangleGeometry(new Rect(0, 0, Width, Height)));
                    dc.DrawDrawing(group);
                    dc.Pop();
                }

                var target = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(target));
                result = Path.Combine(folder, "Built header.png");
                using (var stream = File.Create(result))
                {
                    encoder.Save(stream);
                }

                window.DialogResult = true;
            };

            draw();
            return window.ShowDialog() == true ? result : null;
        }
    }
}
