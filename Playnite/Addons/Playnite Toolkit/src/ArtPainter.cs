using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayniteToolkit
{
    /// <summary>Draws the app artwork. Sizes are the ones Playnite's images are saved at.</summary>
    internal class ArtPainter
    {
        public static readonly string[] Labels = { "CURRENT", "POSSIBLY DISCONTINUED", "PROBABLY DISCONTINUED", "DISCONTINUED" };
        private static readonly Color[] Bright = { Rgb(40, 230, 70), Rgb(245, 210, 30), Rgb(245, 60, 35), Rgb(205, 205, 205) };
        private static readonly Color[] Dark = { Rgb(10, 70, 28), Rgb(92, 76, 0), Rgb(100, 18, 8), Rgb(38, 38, 38) };

        // pixels, not a picture: WPF pictures belong to the thread that loaded them
        private readonly byte[] circuit;
        private readonly int circuitWidth, circuitHeight;
        private readonly string fontFile;
        private const double Brightest = 115; // backgrounds lighter than this on average are dimmed to it

        public static readonly string[] Styles = { "Shadow", "Outline", "White edge", "Auto", "None" }; // the first is the default

        /// <summary>How the logo is set off from the background: one of Styles.</summary>
        public string Style;
        private readonly double average; // the circuit's usual brightness

        /// <summary>Your size for the logo, 1 = the normal size.</summary>
        public double HeaderScale = 1, CoverScale = 1;

        /// <summary>True for a color you typed: it becomes the circuit's main shade, not just its hue.</summary>
        public bool Exact;

        public ArtPainter(string circuitFile, string fontFile)
        {
            var picture = MediaBorders.Load(circuitFile);
            circuit = Bytes(picture);
            circuitWidth = picture.PixelWidth;
            circuitHeight = picture.PixelHeight;
            var sum = 0.0;
            for (var i = 0; i < circuit.Length; i += 4)
            {
                sum += (circuit[i] + circuit[i + 1] + circuit[i + 2]) / 3.0;
            }

            average = Math.Max(1, Math.Min(254, sum / (circuit.Length / 4)));
            this.fontFile = OwnCopy(fontFile);
        }

        /// <summary>
        /// A copy of the font in a folder of its own, new whenever the file changes: WPF can otherwise
        /// pick up another font lying beside it, or one it cached under the same path.
        /// </summary>
        private static string OwnCopy(string file)
        {
            if (file == null)
            {
                return null;
            }

            var info = new FileInfo(file);
            var folder = Path.Combine(Path.GetTempPath(), "PlayniteToolkit", "font-" + info.Length + "-" + info.LastWriteTimeUtc.Ticks);
            var copy = Path.Combine(folder, info.Name);
            if (!File.Exists(copy))
            {
                Directory.CreateDirectory(folder);
                File.Copy(file, copy);
            }

            return copy;
        }

        /// <summary>460 x 215, rounded, 2px border: the status color around the title bar, black below it.</summary>
        public BitmapSource Header(BitmapSource logo, Color tint, int status)
        {
            const double w = 460, h = 215, border = 2, pad = 7;
            var face = Face();
            var capital = Words("CURRENT", face, 22).Bounds.Height;
            var line = Math.Round(border + pad + capital + pad);
            var art = Circuit(460 - 4, (int)(h - line - 2 - border), tint);
            return Render(460, 215, dc =>
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), BorderPixels.IconRadius, BorderPixels.IconRadius));
                Fill(dc, Colors.Black, 0, 0, w, h);
                Fill(dc, Bright[status], 0, 0, w, line + 2);
                var inner = BorderPixels.IconRadius - border;
                dc.PushClip(new RectangleGeometry(new Rect(border, border, w - 2 * border, h - 2 * border), inner, inner));
                Fill(dc, Dark[status], border, border, w - 2 * border, line - border);
                Fill(dc, Bright[status], border, line, w - 2 * border, 2);
                var top = line + 2;
                var area = new Rect(border, top, w - 2 * border, h - border - top);
                dc.DrawImage(art, area);
                Logo(dc, logo, area.X + area.Width / 2, area.Y + area.Height / 2, 200 * HeaderScale, area.Height * 0.72 * HeaderScale, Deep(tint));
                Centered(dc, Words(Labels[status], face, 22), w / 2, border + pad + capital / 2, w - 30, Mix(Colors.Black, Dark[status], 0.35), 3);
                dc.Pop();
                dc.Pop();
            });
        }

        /// <summary>600 x 900, square, logo over name, 2px black border.</summary>
        public BitmapSource Cover(BitmapSource logo, Color tint, string name)
        {
            var art = Circuit(600, 900, tint);
            var face = Face();
            double size;
            var lines = Wrap(name, face, 530, out size);
            return Render(600, 900, dc =>
            {
                dc.DrawImage(art, new Rect(0, 0, 600, 900));
                Logo(dc, logo, 300, 320, 420 * CoverScale, 350 * CoverScale, Deep(tint));
                var height = size * 1.15;
                for (var i = 0; i < lines.Count; i++)
                {
                    Centered(dc, Words(lines[i], face, size), 300, 710 + (i - (lines.Count - 1) / 2.0) * height, 540, Deep(tint), 14);
                }

                Frame(dc, 600, 900);
            });
        }

        /// <summary>1920 x 620, the circuit, 2px black border.</summary>
        public BitmapSource Background(Color tint)
        {
            var art = Circuit(1920, 620, tint);
            return Render(1920, 620, dc =>
            {
                dc.DrawImage(art, new Rect(0, 0, 1920, 620));
                Frame(dc, 1920, 620);
            });
        }

        /// <summary>The logo's strongest color; grey for a logo without one.</summary>
        public static Color Tint(BitmapSource logo)
        {
            var data = Bytes(logo);
            var weight = new double[36];
            var saturation = new double[36];
            var total = 0.0;
            for (var i = 0; i < data.Length; i += 4)
            {
                if (data[i + 3] < 128)
                {
                    continue;
                }

                total++;
                double hue, sat, value;
                ToHsv(Color.FromRgb(data[i + 2], data[i + 1], data[i]), out hue, out sat, out value);
                if (sat < 0.15 || value < 0.2)
                {
                    continue;
                }

                var bin = (int)(hue / 10) % 36;
                weight[bin] += sat * value;
                saturation[bin] += sat * value * sat;
            }

            var best = Array.IndexOf(weight, weight.Max());
            if (weight[best] <= total * 0.01)
            {
                return Rgb(128, 128, 128);
            }

            return FromHsv(best * 10 + 5, saturation[best] / weight[best], 0.8);
        }

        /// <summary>Cuts away the see-through margin around a logo.</summary>
        public static BitmapSource Trim(BitmapSource picture)
        {
            var data = Bytes(picture);
            int w = picture.PixelWidth, h = picture.PixelHeight;
            int left = w, top = h, right = -1, bottom = -1;
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    if (data[(y * w + x) * 4 + 3] > 16)
                    {
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }
                }
            }

            if (right < 0)
            {
                throw new InvalidOperationException("the logo picture is empty");
            }

            var cut = new CroppedBitmap(picture, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
            cut.Freeze();
            return cut;
        }

        /// <summary>PNG for .png (see-through corners), otherwise JPG.</summary>
        public static void Save(BitmapSource picture, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var encoder = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                ? (BitmapEncoder)new PngBitmapEncoder()
                : new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }
        }

        /// <summary>The grey circuit, cut to shape and colored; a bright result is dimmed evenly.</summary>
        private BitmapSource Circuit(int width, int height, Color tint)
        {
            var source = Picture(circuitWidth, circuitHeight, circuit);
            var scale = Math.Max((double)width / circuitWidth, (double)height / circuitHeight);
            var fitted = Render(width, height, dc => dc.DrawImage(source, new Rect(
                (width - circuitWidth * scale) / 2, (height - circuitHeight * scale) / 2,
                circuitWidth * scale, circuitHeight * scale)));
            var data = Bytes(fitted);

            double hue, sat, value;
            ToHsv(tint, out hue, out sat, out value);
            var strength = Math.Min(1.0, sat / 0.4);
            var low = FromHsv(hue, 0.8 * strength, 0.13);
            var middle = FromHsv(hue, 0.7 * strength, 0.44);
            var high = FromHsv(hue, 0.22 * strength, 0.92);
            var turn = 128.0; // the brightness that gets the middle color
            if (Exact)
            {
                low = Mix(Colors.Black, tint, 0.45);
                middle = tint;
                high = Mix(tint, Rgb(255, 255, 255), 0.65);
                turn = average;
            }

            var brightness = 0.0;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    var light = (data[i] + data[i + 1] + data[i + 2]) / 3.0;
                    var color = light < turn ? Mix(low, middle, light / turn) : Mix(middle, high, (light - turn) / (255 - turn));
                    data[i] = color.B;
                    data[i + 1] = color.G;
                    data[i + 2] = color.R;
                    data[i + 3] = 255;
                    brightness += 0.114 * color.B + 0.587 * color.G + 0.299 * color.R;
                }
            }

            brightness /= width * height;
            if (brightness > Brightest)
            {
                var keep = Brightest / brightness;
                for (var i = 0; i < data.Length; i += 4)
                {
                    data[i] = (byte)(data[i] * keep);
                    data[i + 1] = (byte)(data[i + 1] * keep);
                    data[i + 2] = (byte)(data[i + 2] * keep);
                }
            }

            return Picture(width, height, data);
        }

        /// <summary>A frozen picture with no tie to any thread.</summary>
        private static BitmapSource Picture(int width, int height, byte[] data)
        {
            var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, data, width * 4);
            result.Freeze();
            return result;
        }

        private static byte[] Bytes(BitmapSource picture)
        {
            var bgra = picture.Format == PixelFormats.Bgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
            var data = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(data, bgra.PixelWidth * 4, 0);
            return data;
        }

        private static BitmapSource Render(int width, int height, Action<DrawingContext> draw)
        {
            var group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
            using (var dc = group.Open())
            {
                draw(dc);
            }

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawDrawing(group);
            }

            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            return Picture(width, height, Bytes(target));
        }

        private static Color Deep(Color tint)
        {
            return Mix(Colors.Black, tint, 0.25);
        }

        private void Logo(DrawingContext dc, BitmapSource logo, double x, double y, double maxWidth, double maxHeight, Color deep)
        {
            var scale = Math.Min(maxWidth / logo.PixelWidth, maxHeight / logo.PixelHeight);
            var w = logo.PixelWidth * scale;
            var h = logo.PixelHeight * scale;
            var place = new Rect(x - w / 2, y - h / 2, w, h);
            var style = Style ?? Styles[0];
            if (style == "Auto")
            {
                style = IsDark(logo) ? "White edge" : "Outline";
            }

            var big = Math.Max(w, h);
            if (style == "Outline")
            {
                Halo(dc, logo, place, big * 0.013, 6, 1, deep);
            }
            else if (style == "Shadow")
            {
                Halo(dc, logo, place, big * 0.07, 1.6, 0.9, deep);
            }
            else if (style == "White edge")
            {
                Halo(dc, logo, place, big * 0.05, 0.8, 1, Colors.Black);
                Halo(dc, logo, place, big * 0.008, 6, 1, Colors.White);
            }

            dc.DrawImage(logo, place);
        }

        private static bool IsDark(BitmapSource logo)
        {
            var data = Bytes(logo);
            double sum = 0, count = 0;
            for (var i = 0; i < data.Length; i += 4)
            {
                if (data[i + 3] >= 128)
                {
                    sum += 0.114 * data[i] + 0.587 * data[i + 1] + 0.299 * data[i + 2];
                    count++;
                }
            }

            return count > 0 && sum / count < 70;
        }

        /// <summary>The logo's shape, blurred, strengthened and filled with one color, drawn where the logo will go.</summary>
        private static void Halo(DrawingContext dc, BitmapSource logo, Rect place, double blur, double gain, double limit, Color color)
        {
            var radius = Math.Max(1, (int)Math.Round(blur));
            var pad = radius * 3 + 2;
            var width = (int)Math.Ceiling(place.Width) + pad * 2;
            var height = (int)Math.Ceiling(place.Height) + pad * 2;
            var data = Bytes(Render(width, height, g => g.DrawImage(logo, new Rect(pad, pad, place.Width, place.Height))));
            var alpha = new double[width * height];
            for (var i = 0; i < alpha.Length; i++)
            {
                alpha[i] = data[i * 4 + 3];
            }

            // three passes of a box blur come close to a soft (Gaussian) one
            for (var pass = 0; pass < 3; pass++)
            {
                Blur(alpha, width, height, radius, 1, width);
                Blur(alpha, height, width, radius, width, 1);
            }

            for (var i = 0; i < alpha.Length; i++)
            {
                data[i * 4] = color.B;
                data[i * 4 + 1] = color.G;
                data[i * 4 + 2] = color.R;
                data[i * 4 + 3] = (byte)Math.Min(255 * limit, alpha[i] * gain);
            }

            dc.DrawImage(Picture(width, height, data), new Rect(place.X - pad, place.Y - pad, width, height));
        }

        private static void Blur(double[] values, int length, int lines, int radius, int step, int lineStep)
        {
            var line = new double[length];
            for (var n = 0; n < lines; n++)
            {
                var start = n * lineStep;
                for (var i = 0; i < length; i++)
                {
                    line[i] = values[start + i * step];
                }

                var sum = 0.0;
                for (var i = 0; i <= radius && i < length; i++)
                {
                    sum += line[i];
                }

                for (var i = 0; i < length; i++)
                {
                    values[start + i * step] = sum / (radius * 2 + 1);
                    if (i + radius + 1 < length)
                    {
                        sum += line[i + radius + 1];
                    }

                    if (i - radius >= 0)
                    {
                        sum -= line[i - radius];
                    }
                }
            }
        }

        private static void Frame(DrawingContext dc, double width, double height)
        {
            Fill(dc, Colors.Black, 0, 0, width, 2);
            Fill(dc, Colors.Black, 0, height - 2, width, 2);
            Fill(dc, Colors.Black, 0, 0, 2, height);
            Fill(dc, Colors.Black, width - 2, 0, 2, height);
        }

        private static void Fill(DrawingContext dc, Color color, double x, double y, double width, double height)
        {
            dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(x, y, width, height));
        }

        private Typeface Face()
        {
            if (fontFile != null)
            {
                var family = Fonts.GetFontFamilies(new Uri(fontFile)).FirstOrDefault();
                if (family != null)
                {
                    return new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                }
            }

            return new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        }

        private static Geometry Words(string text, Typeface face, double size)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White)
                .BuildGeometry(new Point(0, 0));
        }

        /// <summary>White letters centered on their own shape, shrunk if wider than allowed.</summary>
        private static void Centered(DrawingContext dc, Geometry words, double x, double y, double maxWidth, Color outline, double thickness)
        {
            var box = words.Bounds;
            if (box.IsEmpty)
            {
                return;
            }

            var scale = Math.Min(1, maxWidth / box.Width);
            var move = new TransformGroup();
            move.Children.Add(new TranslateTransform(-(box.X + box.Width / 2), -(box.Y + box.Height / 2)));
            move.Children.Add(new ScaleTransform(scale, scale));
            move.Children.Add(new TranslateTransform(x, y));
            dc.PushTransform(move);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(outline), thickness) { LineJoin = PenLineJoin.Round }, words);
            dc.DrawGeometry(Brushes.White, null, words);
            dc.Pop();
        }

        /// <summary>One line if it fits well, else two, else as many as needed.</summary>
        private static List<string> Wrap(string name, Typeface face, double maxWidth, out double size)
        {
            var words = name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (size = 92; size >= 48; size -= 2)
            {
                var at = size;
                Func<string, double> width = t => Words(t, face, at).Bounds.Width;
                if (width(name) <= maxWidth)
                {
                    return new List<string> { name };
                }

                if (size > 68)
                {
                    continue;
                }

                for (var i = words.Length - 1; i > 0; i--)
                {
                    var first = string.Join(" ", words.Take(i).ToArray());
                    var second = string.Join(" ", words.Skip(i).ToArray());
                    if (width(first) <= maxWidth && width(second) <= maxWidth)
                    {
                        return new List<string> { first, second };
                    }
                }
            }

            size = 46;
            var lines = new List<string>();
            foreach (var word in words)
            {
                var joined = lines.Count == 0 ? word : lines[lines.Count - 1] + " " + word;
                if (lines.Count > 0 && Words(joined, face, size).Bounds.Width <= maxWidth)
                {
                    lines[lines.Count - 1] = joined;
                }
                else
                {
                    lines.Add(word);
                }
            }

            return lines;
        }

        private static Color Rgb(byte r, byte g, byte b)
        {
            return Color.FromRgb(r, g, b);
        }

        private static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        private static void ToHsv(Color color, out double hue, out double saturation, out double value)
        {
            double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var delta = max - Math.Min(r, Math.Min(g, b));
            value = max;
            saturation = max <= 0 ? 0 : delta / max;
            hue = delta <= 0 ? 0
                : max == r ? 60 * ((g - b) / delta)
                : max == g ? 60 * ((b - r) / delta + 2)
                : 60 * ((r - g) / delta + 4);
            if (hue < 0)
            {
                hue += 360;
            }
        }

        private static Color FromHsv(double hue, double saturation, double value)
        {
            var c = value * saturation;
            var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
            var m = value - c;
            var sector = (int)(hue / 60) % 6;
            double r = sector == 0 || sector == 5 ? c : sector == 1 || sector == 4 ? x : 0;
            double g = sector == 1 || sector == 2 ? c : sector == 0 || sector == 3 ? x : 0;
            double b = sector == 3 || sector == 4 ? c : sector == 2 || sector == 5 ? x : 0;
            return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }
    }
}
