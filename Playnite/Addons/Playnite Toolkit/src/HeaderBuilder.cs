using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Makes a header or cover: a logo placed on a background.</summary>
    internal static class HeaderBuilder
    {
        private const string Xaml = @"
<DockPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
           xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"">
    <StackPanel DockPanel.Dock=""Left"" Width=""230"" Margin=""0,0,16,0"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""1. BACKGROUND"" FontSize=""11"" FontWeight=""Bold"" Margin=""0,0,0,6""/>
        <StackPanel x:Name=""pnlBack""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""2. LOGO"" FontSize=""11"" FontWeight=""Bold"" Margin=""0,12,0,6""/>
        <StackPanel x:Name=""pnlLogo""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""3. ADJUST"" FontSize=""11"" FontWeight=""Bold"" Margin=""0,12,0,6""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Drag the logo or the background in the preview to move it."" TextWrapping=""Wrap"" Margin=""0,0,0,8""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Center Logo"" Margin=""0,0,0,4""/>
        <UniformGrid Columns=""2"" Margin=""0,0,0,6"">
            <Button x:Name=""btnCenterX"" Content=""Horizontal"" Padding=""6,3"" Margin=""0,0,3,0""/>
            <Button x:Name=""btnCenterY"" Content=""Vertical"" Padding=""6,3"" Margin=""3,0,0,0""/>
        </UniformGrid>
        <Button x:Name=""btnReset"" Content=""Reset Sizes"" Padding=""10,3""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""4. READABILITY"" FontSize=""11"" FontWeight=""Bold"" Margin=""0,12,0,6""/>
        <Button x:Name=""btnAuto"" Content=""Auto Readability"" Padding=""10,3""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtRead"" TextWrapping=""Wrap"" Margin=""0,8,0,0""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtTip"" TextWrapping=""Wrap"" Opacity=""0.7"" FontSize=""12"" Margin=""0,12,0,0""
                   Text=""Paste (Ctrl+V) or drop a picture here: one with see-through parts becomes the logo, any other the background. Dropping it on a column's buttons puts it there.""/>
    </StackPanel>
    <StackPanel x:Name=""pnlRight"" Width=""690"">
        <Border x:Name=""brdPreview"" Background=""#808080"" Width=""690"" Height=""322.5"">
            <Canvas x:Name=""cnv"" Width=""690"" Height=""322.5"" ClipToBounds=""True""/>
        </Border>
        <DockPanel Margin=""0,10,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Logo size"" Width=""140""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtLogo"" Width=""45"" DockPanel.Dock=""Right"" TextAlignment=""Right""/>
            <Slider x:Name=""sldLogo"" Minimum=""0.1"" Maximum=""1.5"" Value=""0.6""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Background zoom"" Width=""140""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtZoom"" Width=""45"" DockPanel.Dock=""Right"" TextAlignment=""Right""/>
            <Slider x:Name=""sldZoom"" Minimum=""0.2"" Maximum=""3"" Value=""1""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"" LastChildFill=""False"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Empty space"" Width=""140"" VerticalAlignment=""Center""/>
            <ComboBox x:Name=""cmbFill"" Width=""130"" SelectedIndex=""0"">
                <ComboBoxItem Content=""Color""/>
                <ComboBoxItem Content=""Blur""/>
                <ComboBoxItem Content=""Mirror""/>
            </ComboBox>
            <Button x:Name=""btnFill"" Content=""Fill Color..."" Padding=""10,3"" Margin=""8,0,0,0""/>
            <Button x:Name=""btnFillAuto"" Content=""Auto Color"" Padding=""10,3"" Margin=""6,0,0,0""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Fade edges"" Width=""140""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtFade"" Width=""45"" DockPanel.Dock=""Right"" TextAlignment=""Right""/>
            <Slider x:Name=""sldFade"" Minimum=""0"" Maximum=""1"" Value=""0""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Fill blur"" Width=""140""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtBlur"" Width=""45"" DockPanel.Dock=""Right"" TextAlignment=""Right""/>
            <Slider x:Name=""sldBlur"" Minimum=""0"" Maximum=""1"" Value=""0.4""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Darken behind logo"" Width=""140""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtDark"" Width=""45"" DockPanel.Dock=""Right"" TextAlignment=""Right""/>
            <Slider x:Name=""sldDark"" Minimum=""0"" Maximum=""0.8"" Value=""0""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"" LastChildFill=""False"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Darken shape"" Width=""140"" VerticalAlignment=""Center""/>
            <ComboBox x:Name=""cmbDark"" Width=""130"" SelectedIndex=""0"">
                <ComboBoxItem Content=""Oval""/>
                <ComboBoxItem Content=""Logo Shape""/>
            </ComboBox>
            <Button x:Name=""btnDarkColor"" Content=""Color..."" Padding=""10,3"" Margin=""8,0,0,0""/>
            <Button x:Name=""btnDarkAuto"" Content=""Auto Color"" Padding=""10,3"" Margin=""6,0,0,0""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Darken size"" Width=""140""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtDarkSize"" Width=""45"" DockPanel.Dock=""Right"" TextAlignment=""Right""/>
            <Slider x:Name=""sldDarkSize"" Minimum=""0"" Maximum=""1"" Value=""0.3""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"" LastChildFill=""False"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Logo edge"" Width=""140"" VerticalAlignment=""Center""/>
            <ComboBox x:Name=""cmbEdge"" Width=""130"" SelectedIndex=""0"">
                <ComboBoxItem Content=""None""/>
                <ComboBoxItem Content=""Shadow""/>
                <ComboBoxItem Content=""Outline""/>
                <ComboBoxItem Content=""Glow""/>
            </ComboBox>
            <Button x:Name=""btnEdgeColor"" Content=""Color..."" Padding=""10,3"" Margin=""8,0,0,0""/>
            <Button x:Name=""btnEdgeAuto"" Content=""Auto Color"" Padding=""10,3"" Margin=""6,0,0,0""/>
        </DockPanel>
        <DockPanel Margin=""0,4,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Edge strength"" Width=""140""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtEdge"" Width=""45"" DockPanel.Dock=""Right"" TextAlignment=""Right""/>
            <Slider x:Name=""sldEdge"" Minimum=""0.1"" Maximum=""1"" Value=""0.6""/>
        </DockPanel>
        <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,12,0,0"">
            <Button x:Name=""btnOk"" Content=""Use This Header"" Padding=""15,5"" Margin=""0,0,10,0"" IsEnabled=""False""/>
            <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
        </StackPanel>
    </StackPanel>
</DockPanel>";

        /// <summary>A picture shrunk to a small grid of brightness and see-through values, for measuring contrast.</summary>
        private class Samples
        {
            public BitmapSource Source;
            public int Width;
            public int Height;
            public float[] Light;
            public float[] Alpha;
        }

        /// <summary>How well the logo stands out from what is behind it.</summary>
        private class Reading
        {
            public bool Any;
            public bool LightLogo = true;
            public double Worst;
        }

        /// <summary>Everything drawn for one header: used for the preview and again, full size, for the saved picture.</summary>
        private class Scene
        {
            public Image Fill;
            public Border Holder; // fades the background left and right; the picture inside fades top and bottom
            public Image Back;
            public Rectangle Patch;
            public Image[] Halo; // copies of the logo that cast the "Logo Shape" shadow
            public Image[] Logo;
        }

        private static float[] linear;

        private static float Lin(byte value)
        {
            if (linear == null)
            {
                var table = new float[256];
                for (var i = 0; i < 256; i++)
                {
                    var c = i / 255.0;
                    table[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
                }

                linear = table;
            }

            return linear[value];
        }

        private static Samples Sample(BitmapSource source, int longest)
        {
            var factor = Math.Min(1.0, longest / (double)Math.Max(source.PixelWidth, source.PixelHeight));
            BitmapSource scaled = source;
            if (factor < 1)
            {
                scaled = new TransformedBitmap(source, new ScaleTransform(factor, factor));
            }

            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            var w = bgra.PixelWidth;
            var h = bgra.PixelHeight;
            var data = new byte[w * h * 4];
            bgra.CopyPixels(data, w * 4, 0);
            var result = new Samples { Source = source, Width = w, Height = h, Light = new float[w * h], Alpha = new float[w * h] };
            for (var i = 0; i < w * h; i++)
            {
                var p = i * 4;
                result.Light[i] = 0.0722f * Lin(data[p]) + 0.7152f * Lin(data[p + 1]) + 0.2126f * Lin(data[p + 2]);
                result.Alpha[i] = data[p + 3] / 255f;
            }

            return result;
        }

        private const string ColorXaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""20"" Width=""360"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Pick a color.""/>
    <Border x:Name=""brdColor"" Height=""60"" Margin=""0,8,0,10"" BorderBrush=""#70FFFFFF"" BorderThickness=""1""/>
    <DockPanel>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Red"" Width=""50""/>
        <Slider x:Name=""sldR"" Minimum=""0"" Maximum=""255"" TickFrequency=""1"" IsSnapToTickEnabled=""True""/>
    </DockPanel>
    <DockPanel Margin=""0,4,0,0"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Green"" Width=""50""/>
        <Slider x:Name=""sldG"" Minimum=""0"" Maximum=""255"" TickFrequency=""1"" IsSnapToTickEnabled=""True""/>
    </DockPanel>
    <DockPanel Margin=""0,4,0,0"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Blue"" Width=""50""/>
        <Slider x:Name=""sldB"" Minimum=""0"" Maximum=""255"" TickFrequency=""1"" IsSnapToTickEnabled=""True""/>
    </DockPanel>
    <DockPanel Margin=""0,8,0,0"">
        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Hex"" Width=""50"" VerticalAlignment=""Center""/>
        <TextBox x:Name=""txtHex"" Width=""90"" HorizontalAlignment=""Left""/>
    </DockPanel>
    <WrapPanel x:Name=""pnlSwatches"" Margin=""0,10,0,0""/>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,14,0,0"">
        <Button x:Name=""btnOk"" Content=""Use This Color"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
</StackPanel>";

        /// <summary>Asks for a color with three sliders, a hex box and a few dark starting colors; null if cancelled.</summary>
        private static Color? ColorDialog(IPlayniteAPI api, Color start)
        {
            var content = Util.ShowXamlDialog(api, "Pick a Color", ColorXaml, root =>
            {
                var red = (Slider)root.FindName("sldR");
                var green = (Slider)root.FindName("sldG");
                var blue = (Slider)root.FindName("sldB");
                var hex = (TextBox)root.FindName("txtHex");
                var swatch = (Border)root.FindName("brdColor");
                var typing = false; // true while the hex box is being filled in by the sliders (or the sliders by it)
                Action refresh = () =>
                {
                    var color = Color.FromRgb((byte)red.Value, (byte)green.Value, (byte)blue.Value);
                    swatch.Background = new SolidColorBrush(color);
                    if (!typing)
                    {
                        typing = true;
                        hex.Text = "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
                        typing = false;
                    }
                };
                Action<Color> set = color =>
                {
                    red.Value = color.R;
                    green.Value = color.G;
                    blue.Value = color.B;
                };
                red.ValueChanged += delegate { refresh(); };
                green.ValueChanged += delegate { refresh(); };
                blue.ValueChanged += delegate { refresh(); };
                hex.TextChanged += delegate
                {
                    var match = System.Text.RegularExpressions.Regex.Match(hex.Text.Trim(), "^#?([0-9A-Fa-f]{2})([0-9A-Fa-f]{2})([0-9A-Fa-f]{2})$");
                    if (typing || !match.Success)
                    {
                        return;
                    }

                    typing = true;
                    set(Color.FromRgb(Convert.ToByte(match.Groups[1].Value, 16), Convert.ToByte(match.Groups[2].Value, 16), Convert.ToByte(match.Groups[3].Value, 16)));
                    typing = false;
                    refresh();
                };
                var swatches = (WrapPanel)root.FindName("pnlSwatches");
                foreach (var code in new[] { "000000", "1A1A1A", "2B2B2B", "444444", "14213D", "2B1F3D", "3D1F2B", "1F3D2B", "FFFFFF" })
                {
                    var color = Color.FromRgb(Convert.ToByte(code.Substring(0, 2), 16), Convert.ToByte(code.Substring(2, 2), 16), Convert.ToByte(code.Substring(4, 2), 16));
                    var chip = new Button { Width = 30, Height = 24, Margin = new Thickness(0, 0, 6, 6), Background = new SolidColorBrush(color) };
                    chip.Click += delegate { set(color); };
                    swatches.Children.Add(chip);
                }

                set(start);
                refresh();
            });
            if (content == null)
            {
                return null;
            }

            return Color.FromRgb((byte)((Slider)content.FindName("sldR")).Value, (byte)((Slider)content.FindName("sldG")).Value, (byte)((Slider)content.FindName("sldB")).Value);
        }

        /// <summary>True if a clear part of the picture is see-through, as with a logo cut out from its background.</summary>
        private static bool HasSeeThrough(BitmapSource picture)
        {
            if (picture.Format.BitsPerPixel != 32 && picture.Format != PixelFormats.Bgra32 && picture.Format != PixelFormats.Pbgra32)
            {
                return false;
            }

            var small = Sample(picture, 96);
            var clear = small.Alpha.Count(a => a < 0.5f);
            return clear > small.Alpha.Length * 0.05;
        }

        /// <summary>The finished picture saved into "folder", or null if cancelled.</summary>
        public static string Build(IPlayniteAPI api, ImageSources sources, Game game, BitmapSource currentBackground, string folder, bool cover)
        {
            var Width = cover ? 600.0 : 920.0;
            var Height = cover ? 900.0 : 430.0;
            // the preview is drawn at this size; a cover's is smaller on a short screen so the buttons stay in view
            var Shown = cover ? Math.Max(0.35, Math.Min(0.55, (SystemParameters.WorkArea.Height - 440) / 900)) : 0.75;
            var startSize = cover ? 0.75 : 0.6; // the logo's size to begin with
            var content = (FrameworkElement)XamlReader.Parse(Xaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            Look.Apply(window);
            window.Title = (cover ? "Build a Cover for " : "Build a Header for ") + game.Name;
            window.Content = content;
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.ResizeMode = ResizeMode.NoResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var canvas = (Canvas)content.FindName("cnv");
            var preview = (Border)content.FindName("brdPreview");
            preview.Width = canvas.Width = Width * Shown;
            preview.Height = canvas.Height = Height * Shown;
            ((FrameworkElement)content.FindName("pnlRight")).Width = Math.Max(460, Width * Shown); // room for the sliders
            var logoSize = (Slider)content.FindName("sldLogo");
            var zoom = (Slider)content.FindName("sldZoom");
            var darken = (Slider)content.FindName("sldDark");
            var edge = (ComboBox)content.FindName("cmbEdge");
            var edgeStrength = (Slider)content.FindName("sldEdge");
            var edgeButton = (Button)content.FindName("btnEdgeColor");
            var edgeAuto = (Button)content.FindName("btnEdgeAuto");
            var ok = (Button)content.FindName("btnOk");
            var darkShape = (ComboBox)content.FindName("cmbDark");
            var darkButton = (Button)content.FindName("btnDarkColor");
            var darkAuto = (Button)content.FindName("btnDarkAuto");
            var darkSize = (Slider)content.FindName("sldDarkSize");
            var fillKind = (ComboBox)content.FindName("cmbFill");
            var fillButton = (Button)content.FindName("btnFill");
            var fillAuto = (Button)content.FindName("btnFillAuto");
            var fadeSlider = (Slider)content.FindName("sldFade");
            var blur = (Slider)content.FindName("sldBlur");
            ok.Content = cover ? "Use This Cover" : "Use This Header";
            logoSize.Value = startSize;

            BitmapSource back = currentBackground;
            BitmapSource logo = null;
            Samples backSamples = null;
            Samples logoSamples = null;
            var lightLogo = true; // a light logo gets a dark patch and edge, a dark one a light patch and edge
            var noLogo = false; // "No Logo": the header is the background alone
            var backCenter = new Point(Width / 2, Height / 2);
            var logoCenter = new Point(Width / 2, Height / 2);

            // where each picture sits, in the 920 x 430 picture
            Func<Rect> backRect = () =>
            {
                var scale = Math.Max(Width / back.PixelWidth, Height / back.PixelHeight) * zoom.Value;
                var w = back.PixelWidth * scale;
                var h = back.PixelHeight * scale;
                // a bigger background always covers the whole header; a smaller one stays inside it
                backCenter.X = Math.Max(Math.Min(w / 2, Width - w / 2), Math.Min(Math.Max(w / 2, Width - w / 2), backCenter.X));
                backCenter.Y = Math.Max(Math.Min(h / 2, Height - h / 2), Math.Min(Math.Max(h / 2, Height - h / 2), backCenter.Y));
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
            // the soft patch behind the logo: an oval a little bigger than the logo
            Func<Rect> patchRect = () =>
            {
                var r = logoRect();
                var rx = r.Width / 2 * 1.25 + 25;
                var ry = r.Height / 2 * 1.5 + 25;
                return new Rect(r.X + r.Width / 2 - rx, r.Y + r.Height / 2 - ry, rx * 2, ry * 2);
            };

            Color? edgeColor = null; // null = black for a shadow; black or white, to suit the logo, for an outline or glow
            Color? darkColor = null; // null = black behind a light logo, white behind a dark one
            Color? fillColor = null; // null = taken from the picture's edges
            BackFill.Picture backPicture = null;
            BackFill.Result filled = null;
            string filledFor = null;
            Func<Rect, bool> hasGap = r => r.Left > 0.5 || r.Top > 0.5 || r.Right < Width - 0.5 || r.Bottom < Height - 0.5;
            // what shows around a zoomed-out background, or null when it covers everything
            Func<BackFill.Result> fill = () =>
            {
                if (back == null)
                {
                    return null;
                }

                var area = backRect();
                if (!hasGap(area))
                {
                    return null;
                }

                if (backPicture == null || backPicture.Source != back)
                {
                    backPicture = BackFill.Read(back);
                    filledFor = null;
                }

                var kind = (FillKind)fillKind.SelectedIndex;
                var color = fillColor ?? BackFill.EdgeColor(backPicture, area, Width, Height);
                var key = area + "|" + kind + "|" + blur.Value + "|" + color;
                if (key != filledFor)
                {
                    filled = BackFill.Render(backPicture, area, Width, Height, kind, blur.Value, color);
                    filledFor = key;
                }

                return filled;
            };

            // the weakest parts of the logo against what is behind it, with this much darkening (or lightening)
            Func<double, Reading> measure = d =>
            {
                var reading = new Reading();
                if (back == null || logo == null)
                {
                    return reading;
                }

                if (backSamples == null || backSamples.Source != back)
                {
                    backSamples = Sample(back, 200);
                }

                if (logoSamples == null || logoSamples.Source != logo)
                {
                    logoSamples = Sample(logo, 128);
                }

                double sum = 0, count = 0;
                for (var i = 0; i < logoSamples.Light.Length; i++)
                {
                    if (logoSamples.Alpha[i] > 0.5)
                    {
                        sum += logoSamples.Light[i];
                        count++;
                    }
                }

                if (count < 1)
                {
                    return reading;
                }

                reading.LightLogo = sum / count > 0.18;
                var br = backRect();
                var lr = logoRect();
                var pr = patchRect();
                var centerX = pr.X + pr.Width / 2;
                var centerY = pr.Y + pr.Height / 2;
                var contrasts = new List<double>();
                var around = fill();
                for (var y = 0; y < logoSamples.Height; y++)
                {
                    for (var x = 0; x < logoSamples.Width; x++)
                    {
                        var at = y * logoSamples.Width + x;
                        if (logoSamples.Alpha[at] <= 0.5)
                        {
                            continue;
                        }

                        var px = lr.X + (x + 0.5) / logoSamples.Width * lr.Width;
                        var py = lr.Y + (y + 0.5) / logoSamples.Height * lr.Height;
                        if (px < 0 || py < 0 || px > Width || py > Height)
                        {
                            continue;
                        }

                        var u = Math.Max(0, Math.Min(0.9999, (px - br.X) / br.Width));
                        var v = Math.Max(0, Math.Min(0.9999, (py - br.Y) / br.Height));
                        double lb = backSamples.Light[(int)(v * backSamples.Height) * backSamples.Width + (int)(u * backSamples.Width)];
                        if (around != null && !br.Contains(px, py))
                        {
                            var i = (Math.Min(around.Height - 1, (int)(py / 2)) * around.Width + Math.Min(around.Width - 1, (int)(px / 2))) * 4;
                            lb = 0.0722 * Lin(around.Data[i]) + 0.7152 * Lin(around.Data[i + 1]) + 0.2126 * Lin(around.Data[i + 2]);
                        }

                        var dx = (px - centerX) / (pr.Width / 2);
                        var dy = (py - centerY) / (pr.Height / 2);
                        var radius = Math.Sqrt(dx * dx + dy * dy);
                        var fade = radius <= 0.55 ? 1.0 : (radius >= 1 ? 0.0 : 1 - (radius - 0.55) / 0.45);
                        // the logo-shaped shadow is about as strong everywhere along the logo
                        var amount = darkShape.SelectedIndex == 1 ? 1 - Math.Pow(0.5, d / 0.8 * 3) : d * fade;
                        var shade = darkColor ?? (reading.LightLogo ? Colors.Black : Colors.White);
                        var ls = 0.0722 * Lin(shade.B) + 0.7152 * Lin(shade.G) + 0.2126 * Lin(shade.R);
                        lb = lb + (ls - lb) * amount;
                        double ll = logoSamples.Light[at];
                        contrasts.Add((Math.Max(ll, lb) + 0.05) / (Math.Min(ll, lb) + 0.05));
                    }
                }

                if (contrasts.Count > 0)
                {
                    contrasts.Sort();
                    reading.Worst = contrasts[(int)(contrasts.Count * 0.15)]; // the weak parts count, like a thin letter on a bright spot
                    reading.Any = true;
                }

                return reading;
            };

            Func<Scene> newScene = () =>
            {
                var scene = new Scene
                {
                    Fill = new Image { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll },
                    Holder = new Border(),
                    Back = new Image { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll },
                    Patch = new Rectangle { IsHitTestVisible = false },
                    Halo = new Image[3],
                    Logo = new Image[3]
                };
                for (var i = 0; i < scene.Logo.Length; i++)
                {
                    scene.Logo[i] = new Image { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll };
                }

                for (var i = 0; i < scene.Halo.Length; i++)
                {
                    scene.Halo[i] = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
                }

                scene.Holder.Child = scene.Back;

                return scene;
            };

            Action<Image, BitmapSource, Func<Rect>, double> place = (image, source, rect, k) =>
            {
                image.Source = source;
                if (source == null)
                {
                    return;
                }

                var r = rect();
                image.Width = r.Width * k;
                image.Height = r.Height * k;
                Canvas.SetLeft(image, r.X * k);
                Canvas.SetTop(image, r.Y * k);
            };

            // draws everything at scale k (the preview is smaller than the saved picture)
            Action<Scene, double> layout = (scene, k) =>
            {
                var around = fill();
                scene.Fill.Visibility = around != null ? Visibility.Visible : Visibility.Collapsed;
                scene.Fill.Source = around == null ? null : around.Image;
                scene.Fill.Width = Width * k;
                scene.Fill.Height = Height * k;
                scene.Back.Source = back;
                if (back != null)
                {
                    var area = backRect();
                    scene.Holder.Width = area.Width * k;
                    scene.Holder.Height = area.Height * k;
                    Canvas.SetLeft(scene.Holder, area.X * k);
                    Canvas.SetTop(scene.Holder, area.Y * k);
                    var reach = fadeSlider.Value * 0.4 * Math.Min(area.Width, area.Height); // only edges with empty space beside them
                    scene.Holder.OpacityMask = BackFill.Fade(false, area.Left > 0.5, area.Right < Width - 0.5, reach / area.Width);
                    scene.Back.OpacityMask = BackFill.Fade(true, area.Top > 0.5, area.Bottom < Height - 0.5, reach / area.Height);
                }

                var haveLogo = logo != null;
                var style = edge.SelectedIndex;
                var strength = edgeStrength.Value;
                var dark = lightLogo; // a light logo gets a dark edge
                var rim = edgeColor ?? (dark ? Colors.Black : Colors.White);
                Effect effect = null;
                var layers = 1.0; // copies of the logo; a part copy is drawn faded, so the edge grows smoothly
                if (style == 1)
                {
                    effect = new DropShadowEffect { Color = edgeColor ?? Colors.Black, Direction = 270, ShadowDepth = (2 + 4 * strength) * k, BlurRadius = (4 + 14 * strength) * k, Opacity = 0.55 + 0.4 * strength };
                    layers = 1 + strength;
                }
                else if (style == 2)
                {
                    effect = new DropShadowEffect { Color = rim, ShadowDepth = 0, BlurRadius = (2 + 2 * strength) * k, Opacity = 1 };
                    layers = 1 + strength * 2;
                }
                else if (style == 3)
                {
                    effect = new DropShadowEffect { Color = rim, ShadowDepth = 0, BlurRadius = (8 + 20 * strength) * k, Opacity = 0.7 + 0.3 * strength };
                    layers = 1 + strength;
                }

                for (var i = 0; i < scene.Logo.Length; i++)
                {
                    place(scene.Logo[i], logo, logoRect, k);
                    scene.Logo[i].Effect = effect;
                    scene.Logo[i].Opacity = Math.Max(0, Math.Min(1, layers - i));
                    scene.Logo[i].Visibility = haveLogo && i < layers ? Visibility.Visible : Visibility.Collapsed;
                }

                var amount = darken.Value;
                var shaped = darkShape.SelectedIndex == 1;
                var shadeColor = darkColor ?? (lightLogo ? Colors.Black : Colors.White);
                var copies = amount / 0.8 * scene.Halo.Length;
                for (var i = 0; i < scene.Halo.Length; i++)
                {
                    var on = shaped && haveLogo && amount > 0.001 && i < copies;
                    scene.Halo[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                    if (on)
                    {
                        place(scene.Halo[i], logo, logoRect, k);
                        scene.Halo[i].Opacity = Math.Min(1, copies - i);
                        scene.Halo[i].Effect = new DropShadowEffect { Color = shadeColor, ShadowDepth = 0, BlurRadius = (6 + 60 * darkSize.Value) * k, Opacity = 1 };
                    }
                }

                if (!shaped && haveLogo && amount > 0.001)
                {
                    var pr = patchRect();
                    var color = shadeColor;
                    var solid = Color.FromArgb((byte)Math.Round(amount * 255), color.R, color.G, color.B);
                    var clear = Color.FromArgb(0, color.R, color.G, color.B);
                    var brush = new RadialGradientBrush { GradientOrigin = new Point(0.5, 0.5), Center = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
                    brush.GradientStops.Add(new GradientStop(solid, 0));
                    brush.GradientStops.Add(new GradientStop(solid, 0.55));
                    brush.GradientStops.Add(new GradientStop(clear, 1));
                    scene.Patch.Fill = brush;
                    scene.Patch.Width = pr.Width * k;
                    scene.Patch.Height = pr.Height * k;
                    Canvas.SetLeft(scene.Patch, pr.X * k);
                    Canvas.SetTop(scene.Patch, pr.Y * k);
                    scene.Patch.Visibility = Visibility.Visible;
                }
                else
                {
                    scene.Patch.Visibility = Visibility.Collapsed;
                }
            };

            Action<Canvas, Scene> addTo = (target, scene) =>
            {
                target.Children.Add(scene.Fill);
                target.Children.Add(scene.Holder);
                target.Children.Add(scene.Patch);
                foreach (var copy in scene.Halo)
                {
                    target.Children.Add(copy);
                }

                foreach (var layer in scene.Logo)
                {
                    target.Children.Add(layer);
                }
            };

            var shown = newScene();
            addTo(canvas, shown);

            var logoPercent = (TextBlock)content.FindName("txtLogo");
            var zoomPercent = (TextBlock)content.FindName("txtZoom");
            var darkPercent = (TextBlock)content.FindName("txtDark");
            var edgePercent = (TextBlock)content.FindName("txtEdge");
            var readout = (TextBlock)content.FindName("txtRead");
            Action draw = () =>
            {
                logoPercent.Text = Math.Round(logoSize.Value * 100) + "%";
                zoomPercent.Text = Math.Round(zoom.Value * 100) + "%";
                darkPercent.Text = Math.Round(darken.Value * 100) + "%";
                edgePercent.Text = Math.Round(edgeStrength.Value * 100) + "%";
                ((TextBlock)content.FindName("txtFade")).Text = Math.Round(fadeSlider.Value * 100) + "%";
                ((TextBlock)content.FindName("txtBlur")).Text = Math.Round(blur.Value * 100) + "%";
                var gap = back != null && hasGap(backRect());
                fillKind.IsEnabled = gap;
                fadeSlider.IsEnabled = gap;
                blur.IsEnabled = gap && fillKind.SelectedIndex > 0;
                fillButton.IsEnabled = gap && fillKind.SelectedIndex == 0;
                fillAuto.IsEnabled = fillButton.IsEnabled && fillColor != null;
                if (back != null && logo != null)
                {
                    var now = measure(darken.Value);
                    if (now.Any)
                    {
                        lightLogo = now.LightLogo;
                        readout.Text = "Readability: " + (now.Worst >= 4.5 ? "Good" : now.Worst >= 3 ? "Fair" : "Poor") +
                                       " (" + now.Worst.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " : 1 at the weakest parts, before any edge)";
                    }
                }
                else
                {
                    readout.Text = string.Empty;
                }

                layout(shown, Shown);
                logoSize.IsEnabled = logo != null;
                ((TextBlock)content.FindName("txtDarkSize")).Text = Math.Round(darkSize.Value * 100) + "%";
                darkShape.IsEnabled = logo != null;
                darkButton.IsEnabled = logo != null;
                darkAuto.IsEnabled = logo != null && darkColor != null;
                darkSize.IsEnabled = logo != null && darkShape.SelectedIndex == 1;
                darken.IsEnabled = logo != null;
                edge.IsEnabled = logo != null;
                edgeStrength.IsEnabled = logo != null && edge.SelectedIndex > 0;
                edgeButton.IsEnabled = edgeStrength.IsEnabled;
                edgeAuto.IsEnabled = edgeStrength.IsEnabled && edgeColor != null;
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
            drag(shown.Back, false);
            drag(shown.Fill, false);
            foreach (var layer in shown.Logo)
            {
                drag(layer, true);
            }

            logoSize.ValueChanged += delegate { draw(); };
            zoom.ValueChanged += delegate { draw(); };
            darken.ValueChanged += delegate { draw(); };
            edgeStrength.ValueChanged += delegate { draw(); };
            edge.SelectionChanged += delegate { draw(); };
            darkSize.ValueChanged += delegate { draw(); };
            darkShape.SelectionChanged += delegate
            {
                if (darkShape.SelectedIndex == 1 && darken.Value < 0.001)
                {
                    darken.Value = 0.5; // so there is something to see
                }

                draw();
            };
            darkButton.Click += delegate
            {
                var chosenShade = ColorDialog(api, darkColor ?? (lightLogo ? Colors.Black : Colors.White));
                if (chosenShade != null)
                {
                    darkColor = chosenShade;
                    if (darken.Value < 0.001)
                    {
                        darken.Value = 0.5;
                    }

                    draw();
                }
            };
            edgeButton.Click += delegate
            {
                var start = edgeColor ?? (edge.SelectedIndex == 1 || lightLogo ? Colors.Black : Colors.White);
                var chosenEdge = ColorDialog(api, start);
                if (chosenEdge != null)
                {
                    edgeColor = chosenEdge;
                    draw();
                }
            };
            edgeAuto.Click += delegate
            {
                edgeColor = null;
                draw();
            };
            darkAuto.Click += delegate
            {
                darkColor = null;
                draw();
            };
            fadeSlider.ValueChanged += delegate { draw(); };
            blur.ValueChanged += delegate { draw(); };
            fillKind.SelectionChanged += delegate { draw(); };
            fillButton.Click += delegate
            {
                var around = fill();
                var start = fillColor ?? (around == null ? Colors.Black : Color.FromRgb(around.Data[2], around.Data[1], around.Data[0]));
                var chosenColor = ColorDialog(api, start);
                if (chosenColor != null)
                {
                    fillColor = chosenColor;
                    draw();
                }
            };
            fillAuto.Click += delegate
            {
                fillColor = null;
                draw();
            };

            // each keeps the logo's place in the other direction
            ((Button)content.FindName("btnCenterX")).Click += delegate
            {
                logoCenter = new Point(Width / 2, logoCenter.Y);
                draw();
            };
            ((Button)content.FindName("btnCenterY")).Click += delegate
            {
                logoCenter = new Point(logoCenter.X, Height / 2);
                draw();
            };
            ((Button)content.FindName("btnReset")).Click += delegate
            {
                backCenter = new Point(Width / 2, Height / 2);
                logoSize.Value = startSize;
                zoom.Value = 1;
                draw();
            };

            // picks the least darkening that makes the weak parts of the logo easy to read, and a matching edge
            ((Button)content.FindName("btnAuto")).Click += delegate
            {
                if (back == null || logo == null)
                {
                    readout.Text = "Choose a background and a logo first.";
                    return;
                }

                var amount = 0.0;
                var reading = measure(0);
                var best = reading;
                var bestAmount = 0.0;
                while (reading.Any && reading.Worst < 4.5 && amount < 0.75)
                {
                    amount += 0.05;
                    reading = measure(amount);
                    if (reading.Worst > best.Worst)
                    {
                        best = reading;
                        bestAmount = amount;
                    }
                }

                reading = best;
                amount = bestAmount;

                lightLogo = reading.LightLogo;
                darken.Value = Math.Min(0.8, amount);
                if (amount < 0.01 && reading.Worst >= 4.5)
                {
                    edge.SelectedIndex = 0; // already stands out on its own
                }
                else
                {
                    edge.SelectedIndex = reading.LightLogo ? 1 : 3;
                    edgeStrength.Value = amount > 0.4 ? 0.8 : 0.6;
                }

                draw();
            };

            // puts a picture file in as the background or the logo
            Action<string, bool> useFile = (path, isLogo) =>
            {
                try
                {
                    var picture = MediaBorders.Load(path);
                    if (isLogo)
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

            // a button that gets a picture (the "choose" function gives its file) for the background or the logo
            Func<bool, string, Func<string>, Button> make = (isLogo, text, choose) =>
            {
                var button = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3) };
                button.Click += delegate
                {
                    string path;
                    try
                    {
                        path = choose();
                    }
                    catch (Exception ex)
                    {
                        api.Dialogs.ShowErrorMessage("Couldn't get that picture.\n\n" + ex.Message, "Playnite Toolkit");
                        return;
                    }

                    if (path != null)
                    {
                        useFile(path, isLogo);
                    }
                };
                return button;
            };

            // buttons the width of the column, or two side by side
            Action<Panel, Button> wide = (target, button) =>
            {
                button.Margin = new Thickness(0, 0, 0, 6);
                target.Children.Add(button);
            };
            Action<Panel, Button, Button> pair = (target, left, right) =>
            {
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                left.Margin = new Thickness(0, 0, 3, 0);
                right.Margin = new Thickness(3, 0, 0, 0);
                Grid.SetColumn(right, 1);
                grid.Children.Add(left);
                grid.Children.Add(right);
                target.Children.Add(grid);
            };

            Func<ImageSite, ImageKind, string> fromSite = (site, kind) =>
            {
                if (!sources.IsReady(site))
                {
                    sources.Setup(site);
                    if (!sources.IsReady(site))
                    {
                        return null;
                    }
                }

                var into = System.IO.Path.Combine(folder, kind.ToString());
                Directory.CreateDirectory(into);
                // a background is judged by the finished picture's size (the header ends up 460 x 215); a logo isn't
                var target = kind == ImageKind.Logo ? null : cover ? new[] { 600, 900 } : new[] { 460, 215 };
                return ImagePicker.Pick(api, sources, site, game, kind, into, target);
            };
            Func<string> fromFile = () =>
            {
                var chosen = api.Dialogs.SelectFile("Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif");
                return string.IsNullOrEmpty(chosen) ? null : chosen;
            };

            var backPanel = (Panel)content.FindName("pnlBack");
            var logoPanel = (Panel)content.FindName("pnlLogo");

            // the background can also be one plain color
            var plainColor = Color.FromRgb(0x20, 0x20, 0x20);
            var setColor = new Button { Content = "Set Color", Padding = new Thickness(10, 3, 10, 3) };
            setColor.Click += delegate
            {
                var picked = ColorDialog(api, plainColor);
                if (picked == null)
                {
                    return;
                }

                plainColor = picked.Value;
                var pixels = new byte[8 * 8 * 4];
                for (var i = 0; i < 8 * 8; i++)
                {
                    pixels[i * 4] = plainColor.B;
                    pixels[i * 4 + 1] = plainColor.G;
                    pixels[i * 4 + 2] = plainColor.R;
                    pixels[i * 4 + 3] = 255;
                }

                var solid = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, pixels, 8 * 4);
                solid.Freeze();
                back = solid;
                backCenter = new Point(Width / 2, Height / 2);
                draw();
            };

            wide(backPanel, make(false, "Steam", () => fromSite(ImageSite.SteamPlus, ImageKind.Background)));
            wide(backPanel, make(false, "SteamGridDB", () => fromSite(ImageSite.SteamGridDb, ImageKind.Background)));
            wide(backPanel, make(false, "Other Sources", () => fromSite(ImageSite.Others, ImageKind.Background)));
            // SteamGridDB has covers with no logo, which make good backgrounds
            wide(backPanel, make(false, "SteamGridDB Covers", () =>
            {
                sources.TextlessFirst = true;
                try
                {
                    return fromSite(ImageSite.SteamGridDb, ImageKind.Cover);
                }
                finally
                {
                    sources.TextlessFirst = false;
                }
            }));

            pair(backPanel, make(false, "File...", fromFile), setColor);

            wide(logoPanel, make(true, "Steam", () => fromSite(ImageSite.Steam, ImageKind.Logo)));
            wide(logoPanel, make(true, "SteamGridDB", () => fromSite(ImageSite.SteamGridDb, ImageKind.Logo)));
            wide(logoPanel, make(true, "Other Sources", () => fromSite(ImageSite.Others, ImageKind.Logo)));
            var none = new Button { Content = "No Logo", Padding = new Thickness(10, 3, 10, 3) };
            none.Click += delegate
            {
                logo = null;
                noLogo = true;
                draw();
            };
            pair(logoPanel, make(true, "File...", fromFile), none);

            // pasted or dropped pictures: on a column, they go there; elsewhere a picture with see-through parts is taken as the logo
            var dropped = System.IO.Path.Combine(folder, "Pasted");
            Action<string> problem = text => api.Dialogs.ShowMessage(text, "Playnite Toolkit");
            ImageInput.AllowDrop(backPanel, dropped, path => useFile(path, false), problem);
            ImageInput.AllowDrop(logoPanel, dropped, path => useFile(path, true), problem);
            Action<string> guess = path =>
            {
                bool seeThrough;
                try
                {
                    seeThrough = HasSeeThrough(MediaBorders.Load(path));
                }
                catch (Exception)
                {
                    seeThrough = false;
                }

                useFile(path, seeThrough);
            };
            ImageInput.AllowDrop(preview, dropped, guess, problem);
            ImageInput.AllowPaste(content, dropped, guess, problem);

            string result = null;
            ok.Click += delegate
            {
                // the same scene again at full size, so the saved picture matches the preview
                var full = new Canvas { Width = Width, Height = Height, ClipToBounds = true };
                RenderOptions.SetBitmapScalingMode(full, BitmapScalingMode.HighQuality);
                var scene = newScene();
                addTo(full, scene);
                layout(scene, 1.0);
                full.Measure(new Size(Width, Height));
                full.Arrange(new Rect(0, 0, Width, Height));
                full.UpdateLayout();

                var target = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);
                target.Render(full);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(target));
                result = System.IO.Path.Combine(folder, cover ? "Built cover.png" : "Built header.png");
                Util.Log("Built a " + (cover ? "cover" : "header") + " for " + game.Name);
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
