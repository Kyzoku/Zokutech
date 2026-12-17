using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Toolkit's color picker: a shade square and hue bar, hex box, new and old color, colors from the picture being
    /// built (and picking one straight from it), recent colors and a row of basics.
    /// </summary>
    internal static class ColorPicker
    {
        /// <summary>The picture being built, set while the builder is open; null hides the picture rows.</summary>
        public static Func<BitmapSource> Shot;

        /// <summary>Where recent colors are kept (one hex code per line).</summary>
        public static string RecentFile;

        private const string Fg = @"Foreground=""{DynamicResource TextBrush}""";

        private static string Head(string text, string name)
        {
            return "<TextBlock " + Fg + (name == null ? string.Empty : " x:Name=\"" + name + "\"") + " Text=\"" + text + "\" FontSize=\"11\" FontWeight=\"Bold\" Margin=\"0,12,0,6\"/>";
        }

        private static readonly string Xaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""20"" Orientation=""Horizontal"">
  <StackPanel Width=""540"">
    <StackPanel Orientation=""Horizontal"">
        <Grid Width=""256"" Height=""200"" ClipToBounds=""True"" Cursor=""Cross"" x:Name=""grdSV"" Background=""Transparent"">
            <Image x:Name=""imgSV"" Stretch=""Fill""/>
            <Canvas IsHitTestVisible=""False""><Ellipse x:Name=""dotSV"" Width=""12"" Height=""12"" Stroke=""White"" StrokeThickness=""2""/></Canvas>
        </Grid>
        <Grid Width=""24"" Height=""200"" Margin=""10,0,0,0"" Cursor=""Hand"" x:Name=""grdHue"" Background=""Transparent"">
            <Image x:Name=""imgHue"" Stretch=""Fill""/>
            <Canvas IsHitTestVisible=""False""><Rectangle x:Name=""barHue"" Width=""24"" Height=""5"" Stroke=""White"" StrokeThickness=""1.5""/></Canvas>
        </Grid>
        <StackPanel Margin=""14,0,0,0"" Width=""220"">
            <Grid Height=""50"">
                <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
                <Border x:Name=""brdNew"" CornerRadius=""5,0,0,5"" BorderBrush=""#90FFFFFF"" BorderThickness=""1,1,0,1""/>
                <Border x:Name=""brdOld"" Grid.Column=""1"" CornerRadius=""0,5,5,0"" BorderBrush=""#90FFFFFF"" BorderThickness=""0,1,1,1"" Cursor=""Hand"" ToolTip=""Click to go back to this color""/>
            </Grid>
            <TextBlock " + Fg + @" Text=""New | Old"" Opacity=""0.7"" FontSize=""12"" HorizontalAlignment=""Center"" Margin=""0,3,0,8""/>
            <DockPanel>
                <TextBlock " + Fg + @" Text=""Hex"" Width=""40"" VerticalAlignment=""Center""/>
                <TextBox x:Name=""txtHex""/>
            </DockPanel>
            <Button x:Name=""btnPick"" Content=""Pick from Picture"" Padding=""10,3"" Margin=""0,10,0,0""/>
            <TextBlock " + Fg + @" x:Name=""txtPick"" TextWrapping=""Wrap"" Opacity=""0.7"" FontSize=""12"" Margin=""0,4,0,0""
                       Text=""Shows the picture you're building; click it to take a color.""/>
        </StackPanel>
    </StackPanel>
    " + Head("FROM THIS PICTURE", "hdrFromPic") + @"
    <WrapPanel x:Name=""pnlFromPic""/>
    " + Head("RECENT", "hdrRecent") + @"
    <WrapPanel x:Name=""pnlRecent""/>
    " + Head("BASICS", null) + @"
    <WrapPanel x:Name=""pnlBasics""/>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,14,0,0"">
        <Button x:Name=""btnOk"" Content=""Use This Color"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
  </StackPanel>
  <Border x:Name=""brdShot"" Visibility=""Collapsed"" Margin=""20,0,0,0"" VerticalAlignment=""Top"">
      <Image x:Name=""imgShot"" Stretch=""Uniform"" HorizontalAlignment=""Left"" VerticalAlignment=""Top"" Cursor=""Cross""/>
  </Border>
</StackPanel>";

        private static readonly string[] Basics = { "000000", "444444", "888888", "FFFFFF", "E53935", "FB8C00", "FDD835", "43A047", "1E88E5", "8E24AA", "5A1E14", "14213D" };

        private static Color FromHsv(double h, double s, double v)
        {
            h = (h % 360 + 360) % 360 / 60;
            var i = (int)Math.Floor(h);
            var f = h - i;
            var p = v * (1 - s);
            var q = v * (1 - s * f);
            var t = v * (1 - s * (1 - f));
            double r, g, b;
            switch (i)
            {
                case 0: r = v; g = t; b = p; break;
                case 1: r = q; g = v; b = p; break;
                case 2: r = p; g = v; b = t; break;
                case 3: r = p; g = q; b = v; break;
                case 4: r = t; g = p; b = v; break;
                default: r = v; g = p; b = q; break;
            }

            return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }

        private static void ToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var d = max - min;
            v = max;
            s = max <= 0 ? 0 : d / max;
            if (d <= 0)
            {
                h = 0;
            }
            else if (max == r)
            {
                h = 60 * (((g - b) / d) % 6);
            }
            else if (max == g)
            {
                h = 60 * ((b - r) / d + 2);
            }
            else
            {
                h = 60 * ((r - g) / d + 4);
            }

            if (h < 0)
            {
                h += 360;
            }
        }

        private static string Hex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        private static List<Color> LoadRecent()
        {
            var list = new List<Color>();
            try
            {
                if (RecentFile != null && File.Exists(RecentFile))
                {
                    foreach (var line in File.ReadAllLines(RecentFile))
                    {
                        try
                        {
                            list.Add((Color)ColorConverter.ConvertFromString(line.Trim()));
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
            }
            catch (Exception)
            {
            }

            return list;
        }

        private static void SaveRecent(Color chosen)
        {
            if (RecentFile == null)
            {
                return;
            }

            var list = LoadRecent();
            list.RemoveAll(c => c.R == chosen.R && c.G == chosen.G && c.B == chosen.B);
            list.Insert(0, chosen);
            try
            {
                File.WriteAllLines(RecentFile, list.Take(12).Select(Hex));
            }
            catch (Exception)
            {
            }
        }

        /// <summary>Up to eight main colors of a picture, most common first, skipping near-duplicates.</summary>
        private static List<Color> Palette(BitmapSource picture)
        {
            var px = Px.From(picture, 96);
            var counts = new Dictionary<int, int>();
            var sums = new Dictionary<int, long[]>();
            for (var i = 0; i < px.D.Length; i += 4)
            {
                if (px.D[i + 3] < 128)
                {
                    continue;
                }

                var key = (px.D[i + 2] >> 4) << 8 | (px.D[i + 1] >> 4) << 4 | px.D[i] >> 4;
                int n;
                counts.TryGetValue(key, out n);
                counts[key] = n + 1;
                long[] sum;
                if (!sums.TryGetValue(key, out sum))
                {
                    sum = new long[3];
                    sums[key] = sum;
                }

                sum[0] += px.D[i + 2];
                sum[1] += px.D[i + 1];
                sum[2] += px.D[i];
            }

            var result = new List<Color>();
            foreach (var pair in counts.OrderByDescending(p => p.Value))
            {
                var sum = sums[pair.Key];
                var c = Color.FromRgb((byte)(sum[0] / pair.Value), (byte)(sum[1] / pair.Value), (byte)(sum[2] / pair.Value));
                if (result.All(o => Math.Abs(o.R - c.R) + Math.Abs(o.G - c.G) + Math.Abs(o.B - c.B) > 70))
                {
                    result.Add(c);
                }

                if (result.Count >= 8)
                {
                    break;
                }
            }

            return result;
        }

        /// <summary>Asks for a color; null if cancelled.</summary>
        public static Color? Show(IPlayniteAPI api, Color start)
        {
            Color chosen = start;
            var content = Util.ShowXamlDialog(api, "Pick a Color", Xaml, root =>
            {
                double hue, sat, val;
                ToHsv(start, out hue, out sat, out val);
                var sv = (Image)root.FindName("imgSV");
                var dot = (FrameworkElement)root.FindName("dotSV");
                var bar = (FrameworkElement)root.FindName("barHue");
                var hex = (TextBox)root.FindName("txtHex");
                var newBox = (Border)root.FindName("brdNew");
                var typing = false;
                ((Border)root.FindName("brdOld")).Background = new SolidColorBrush(start);

                // the hue bar, top (red) to bottom
                var hues = new byte[200 * 4];
                for (var y = 0; y < 200; y++)
                {
                    var c = FromHsv(y / 200.0 * 360, 1, 1);
                    hues[y * 4] = c.B;
                    hues[y * 4 + 1] = c.G;
                    hues[y * 4 + 2] = c.R;
                    hues[y * 4 + 3] = 255;
                }

                ((Image)root.FindName("imgHue")).Source = BitmapSource.Create(1, 200, 96, 96, PixelFormats.Bgra32, null, hues, 4);
                var square = new WriteableBitmap(128, 100, 96, 96, PixelFormats.Bgra32, null);
                sv.Source = square;
                double shownHue = -1;
                Action refresh = () =>
                {
                    if (Math.Abs(shownHue - hue) > 0.01)
                    {
                        shownHue = hue;
                        var pixels = new byte[128 * 100 * 4];
                        for (var y = 0; y < 100; y++)
                        {
                            for (var x = 0; x < 128; x++)
                            {
                                var c = FromHsv(hue, x / 127.0, 1 - y / 99.0);
                                var at = (y * 128 + x) * 4;
                                pixels[at] = c.B;
                                pixels[at + 1] = c.G;
                                pixels[at + 2] = c.R;
                                pixels[at + 3] = 255;
                            }
                        }

                        square.WritePixels(new Int32Rect(0, 0, 128, 100), pixels, 128 * 4, 0);
                    }

                    Canvas.SetLeft(dot, sat * 256 - 6);
                    Canvas.SetTop(dot, (1 - val) * 200 - 6);
                    ((Shape)dot).Stroke = val > 0.6 && sat < 0.4 ? Brushes.Black : Brushes.White;
                    Canvas.SetTop(bar, hue / 360 * 200 - 2.5);
                    newBox.Background = new SolidColorBrush(chosen);
                    if (!typing)
                    {
                        typing = true;
                        hex.Text = Hex(chosen);
                        typing = false;
                    }
                };
                Action<Color> set = c =>
                {
                    chosen = c;
                    double h2, s2, v2;
                    ToHsv(c, out h2, out s2, out v2);
                    if (s2 > 0 && v2 > 0)
                    {
                        hue = h2; // a grey has no hue of its own: keep the square's
                    }

                    sat = s2;
                    val = v2;
                    refresh();
                };
                Action<Point> fromSquare = p =>
                {
                    sat = Math.Max(0, Math.Min(1, p.X / 256));
                    val = Math.Max(0, Math.Min(1, 1 - p.Y / 200));
                    chosen = FromHsv(hue, sat, val);
                    refresh();
                };
                Action<Point> fromBar = p =>
                {
                    hue = Math.Max(0, Math.Min(359.9, p.Y / 200 * 360));
                    chosen = FromHsv(hue, sat, val);
                    refresh();
                };
                Action<FrameworkElement, Action<Point>> drag = (area, use) =>
                {
                    area.MouseLeftButtonDown += (s, e) =>
                    {
                        area.CaptureMouse();
                        use(e.GetPosition(area));
                    };
                    area.MouseMove += (s, e) =>
                    {
                        if (area.IsMouseCaptured)
                        {
                            use(e.GetPosition(area));
                        }
                    };
                    area.MouseLeftButtonUp += delegate { area.ReleaseMouseCapture(); };
                };
                drag((FrameworkElement)root.FindName("grdSV"), fromSquare);
                drag((FrameworkElement)root.FindName("grdHue"), fromBar);
                ((Border)root.FindName("brdOld")).MouseLeftButtonDown += delegate { set(start); };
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
                };

                Action<Panel, IEnumerable<Color>> chips = (panel, colors) =>
                {
                    foreach (var c in colors)
                    {
                        var color = c;
                        var chip = new Button { Width = 30, Height = 22, Margin = new Thickness(0, 0, 6, 6), Background = new SolidColorBrush(color), ToolTip = Hex(color), Padding = new Thickness(0) };
                        chip.Click += delegate { set(color); };
                        panel.Children.Add(chip);
                    }
                };
                chips((Panel)root.FindName("pnlBasics"), Basics.Select(code => (Color)ColorConverter.ConvertFromString("#" + code)));
                var recent = LoadRecent();
                chips((Panel)root.FindName("pnlRecent"), recent);
                if (recent.Count == 0)
                {
                    ((UIElement)root.FindName("hdrRecent")).Visibility = Visibility.Collapsed;
                }

                BitmapSource shot = null;
                try
                {
                    shot = Shot == null ? null : Shot();
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't copy the preview for the color picker: " + ex.Message);
                }

                if (shot == null)
                {
                    ((UIElement)root.FindName("hdrFromPic")).Visibility = Visibility.Collapsed;
                    ((UIElement)root.FindName("btnPick")).Visibility = Visibility.Collapsed;
                    ((UIElement)root.FindName("txtPick")).Visibility = Visibility.Collapsed;
                }
                else
                {
                    chips((Panel)root.FindName("pnlFromPic"), Palette(shot));
                    var shotPx = Px.From(shot, int.MaxValue);
                    var image = (Image)root.FindName("imgShot");
                    image.Source = shot;
                    var home = new Point(); // where the window was before the picture opened
                    ((Button)root.FindName("btnPick")).Click += delegate
                    {
                        var holder = (UIElement)root.FindName("brdShot");
                        var window = Window.GetWindow(root);
                        if (window == null)
                        {
                            return;
                        }

                        var opening = holder.Visibility != Visibility.Visible;
                        if (opening)
                        {
                            home = WindowSize.Position(window);
                            // as large as fits beside the controls on this screen
                            var screen = WindowSize.WorkArea(window);
                            image.MaxWidth = Math.Max(300, Math.Min(920, screen.Width - 660));
                            image.MaxHeight = Math.Max(240, Math.Min(760, screen.Height - 110));
                        }

                        holder.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;

                        // move once the window has taken its new size
                        window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
                        {
                            if (opening)
                            {
                                WindowSize.Center(window);
                            }
                            else
                            {
                                WindowSize.MoveTo(window, home);
                            }
                        }));
                    };
                    Action<Point> take = p =>
                    {
                        if (image.ActualWidth < 1 || image.ActualHeight < 1)
                        {
                            return;
                        }

                        var x = Math.Max(0, Math.Min(shotPx.W - 1, (int)(p.X / image.ActualWidth * shotPx.W)));
                        var y = Math.Max(0, Math.Min(shotPx.H - 1, (int)(p.Y / image.ActualHeight * shotPx.H)));
                        var at = (y * shotPx.W + x) * 4;
                        set(Color.FromRgb(shotPx.D[at + 2], shotPx.D[at + 1], shotPx.D[at]));
                    };
                    drag(image, take);
                }

                refresh();
            });
            if (content == null)
            {
                return null;
            }

            SaveRecent(chosen);
            return chosen;
        }
    }
}
