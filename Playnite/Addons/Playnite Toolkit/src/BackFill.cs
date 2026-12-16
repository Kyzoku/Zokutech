using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayniteToolkit
{
    internal enum FillKind
    {
        Solid,
        Blur,
        Mirror
    }

    /// <summary>Paints the space a zoomed-out background leaves empty: one color, a blurred copy or a blurred mirror image.</summary>
    internal static class BackFill
    {
        /// <summary>A picture shrunk to at most 960 pixels, as plain bytes.</summary>
        public class Picture
        {
            public BitmapSource Source;
            public int Width;
            public int Height;
            public byte[] Data;
        }

        /// <summary>A finished fill, drawn at half the size of the header or cover.</summary>
        public class Result
        {
            public BitmapSource Image;
            public int Width;
            public int Height;
            public byte[] Data;
        }

        public static Picture Read(BitmapSource source)
        {
            var factor = Math.Min(1.0, 960.0 / Math.Max(source.PixelWidth, source.PixelHeight));
            BitmapSource scaled = source;
            if (factor < 1)
            {
                scaled = new TransformedBitmap(source, new ScaleTransform(factor, factor));
            }

            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            var picture = new Picture { Source = source, Width = bgra.PixelWidth, Height = bgra.PixelHeight };
            picture.Data = new byte[picture.Width * picture.Height * 4];
            bgra.CopyPixels(picture.Data, picture.Width * 4, 0);
            return picture;
        }

        /// <summary>The average color of the picture's edges that face empty space; a wider space counts for more.</summary>
        public static Color EdgeColor(Picture picture, Rect back, double width, double height)
        {
            var sum = new double[4]; // blue, green, red, weight
            AddEdge(sum, picture, 0, Math.Max(0, back.Top) * back.Width);
            AddEdge(sum, picture, 1, Math.Max(0, height - back.Bottom) * back.Width);
            AddEdge(sum, picture, 2, Math.Max(0, back.Left) * back.Height);
            AddEdge(sum, picture, 3, Math.Max(0, width - back.Right) * back.Height);
            if (sum[3] <= 0)
            {
                for (var side = 0; side < 4; side++)
                {
                    AddEdge(sum, picture, side, 1);
                }
            }

            if (sum[3] <= 0)
            {
                return Color.FromRgb(0x20, 0x20, 0x20);
            }

            return Color.FromRgb((byte)(sum[2] / sum[3]), (byte)(sum[1] / sum[3]), (byte)(sum[0] / sum[3]));
        }

        private static void AddEdge(double[] sum, Picture picture, int side, double weight)
        {
            if (weight <= 0)
            {
                return;
            }

            var across = side < 2; // top and bottom are rows, left and right are columns
            var length = across ? picture.Width : picture.Height;
            double blue = 0, green = 0, red = 0, count = 0;
            for (var i = 0; i < length; i++)
            {
                var x = across ? i : (side == 2 ? 0 : picture.Width - 1);
                var y = across ? (side == 0 ? 0 : picture.Height - 1) : i;
                var at = (y * picture.Width + x) * 4;
                if (picture.Data[at + 3] < 128)
                {
                    continue;
                }

                blue += picture.Data[at];
                green += picture.Data[at + 1];
                red += picture.Data[at + 2];
                count++;
            }

            if (count > 0)
            {
                sum[0] += blue / count * weight;
                sum[1] += green / count * weight;
                sum[2] += red / count * weight;
                sum[3] += weight;
            }
        }

        /// <summary>"back" is where the picture sits in the header or cover; "blur" runs from 0 to 1.</summary>
        public static Result Render(Picture picture, Rect back, double width, double height, FillKind kind, double blur, Color color)
        {
            var w = (int)(width / 2);
            var h = (int)(height / 2);
            var data = new byte[w * h * 4];
            var cover = Math.Max(width / picture.Width, height / picture.Height);
            var coverX = (width - picture.Width * cover) / 2;
            var coverY = (height - picture.Height * cover) / 2;
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var at = (y * w + x) * 4;
                    data[at] = color.B;
                    data[at + 1] = color.G;
                    data[at + 2] = color.R;
                    data[at + 3] = 255;
                    if (kind == FillKind.Solid)
                    {
                        continue;
                    }

                    var px = (x + 0.5) * 2;
                    var py = (y + 0.5) * 2;
                    double u, v;
                    if (kind == FillKind.Mirror)
                    {
                        u = Reflect((px - back.X) / back.Width);
                        v = Reflect((py - back.Y) / back.Height);
                    }
                    else
                    {
                        u = (px - coverX) / (picture.Width * cover);
                        v = (py - coverY) / (picture.Height * cover);
                    }

                    var sx = Math.Max(0, Math.Min(picture.Width - 1, (int)(u * picture.Width)));
                    var sy = Math.Max(0, Math.Min(picture.Height - 1, (int)(v * picture.Height)));
                    var from = (sy * picture.Width + sx) * 4;
                    var alpha = picture.Data[from + 3] / 255.0;
                    for (var c = 0; c < 3; c++)
                    {
                        data[at + c] = (byte)(picture.Data[from + c] * alpha + data[at + c] * (1 - alpha));
                    }
                }
            }

            if (kind != FillKind.Solid)
            {
                var radius = (int)Math.Round(blur * 16);
                if (radius > 0)
                {
                    var spare = new byte[data.Length];
                    for (var pass = 0; pass < 3; pass++)
                    {
                        BoxBlur(data, spare, h, w, 4, w * 4, radius); // across
                        BoxBlur(spare, data, w, h, w * 4, 4, radius); // down
                    }
                }

                // darker the farther it is from the picture, so there is no line where they meet
                var dim = kind == FillKind.Mirror ? 0.3 : 0.4;
                for (var y = 0; y < h; y++)
                {
                    for (var x = 0; x < w; x++)
                    {
                        var px = (x + 0.5) * 2;
                        var py = (y + 0.5) * 2;
                        var dx = Math.Max(0, Math.Max(back.Left - px, px - back.Right));
                        var dy = Math.Max(0, Math.Max(back.Top - py, py - back.Bottom));
                        var keep = 1 - dim * Math.Min(1, Math.Sqrt(dx * dx + dy * dy) / 60);
                        var at = (y * w + x) * 4;
                        for (var c = 0; c < 3; c++)
                        {
                            data[at + c] = (byte)(data[at + c] * keep);
                        }
                    }
                }
            }

            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, data, w * 4);
            image.Freeze();
            return new Result { Image = image, Width = w, Height = h, Data = data };
        }

        private static double Reflect(double value)
        {
            var m = value % 2;
            if (m < 0)
            {
                m += 2;
            }

            return m > 1 ? 2 - m : m;
        }

        /// <summary>Averages each pixel with its neighbors along "lines" rows or columns of "length" pixels.</summary>
        private static void BoxBlur(byte[] from, byte[] to, int lines, int length, int step, int lineStep, int radius)
        {
            var size = radius * 2 + 1;
            for (var line = 0; line < lines; line++)
            {
                var start = line * lineStep;
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0;
                    for (var i = -radius; i <= radius; i++)
                    {
                        sum += from[start + Math.Max(0, Math.Min(length - 1, i)) * step + c];
                    }

                    for (var i = 0; i < length; i++)
                    {
                        to[start + i * step + c] = (byte)(sum / size);
                        sum += from[start + Math.Min(length - 1, i + radius + 1) * step + c];
                        sum -= from[start + Math.Max(0, i - radius) * step + c];
                    }
                }
            }
        }

        /// <summary>A mask that fades the start and/or end of the picture, left to right or top to bottom; null for no fade.</summary>
        public static Brush Fade(bool down, bool start, bool end, double part)
        {
            if (part <= 0 || (!start && !end))
            {
                return null;
            }

            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = down ? new Point(0, 1) : new Point(1, 0) };
            var clear = Color.FromArgb(0, 0, 0, 0);
            brush.GradientStops.Add(new GradientStop(start ? clear : Colors.Black, 0));
            brush.GradientStops.Add(new GradientStop(Colors.Black, start ? part : 0));
            brush.GradientStops.Add(new GradientStop(Colors.Black, end ? 1 - part : 1));
            brush.GradientStops.Add(new GradientStop(end ? clear : Colors.Black, 1));
            return brush;
        }
    }
}
