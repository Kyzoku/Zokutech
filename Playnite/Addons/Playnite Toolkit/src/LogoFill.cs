using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayniteToolkit
{
    /// <summary>Plain BGRA pixels (not premultiplied).</summary>
    internal class Px
    {
        public int W;
        public int H;
        public byte[] D;

        public Px Copy()
        {
            return new Px { W = W, H = H, D = (byte[])D.Clone() };
        }

        public static Px From(BitmapSource source, int longest)
        {
            BitmapSource scaled = source;
            var factor = longest / (double)Math.Max(source.PixelWidth, source.PixelHeight);
            if (factor < 1)
            {
                scaled = new TransformedBitmap(source, new ScaleTransform(factor, factor));
            }

            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            var result = new Px { W = bgra.PixelWidth, H = bgra.PixelHeight };
            result.D = new byte[result.W * result.H * 4];
            bgra.CopyPixels(result.D, result.W * 4, 0);
            return result;
        }

        public BitmapSource ToBitmap()
        {
            var bitmap = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, D, W * 4);
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>"top" laid over "bottom" (same size).</summary>
        public static Px Over(Px top, Px bottom)
        {
            var result = new Px { W = top.W, H = top.H, D = new byte[top.D.Length] };
            for (var i = 0; i < result.D.Length; i += 4)
            {
                var ta = top.D[i + 3] / 255.0;
                var ba = bottom.D[i + 3] / 255.0;
                var a = ta + ba * (1 - ta);
                if (a <= 0.001)
                {
                    continue;
                }

                for (var c = 0; c < 3; c++)
                {
                    result.D[i + c] = (byte)Math.Round((top.D[i + c] * ta + bottom.D[i + c] * ba * (1 - ta)) / a);
                }

                result.D[i + 3] = (byte)Math.Round(a * 255);
            }

            return result;
        }
    }

    /// <summary>
    /// How a logo's solid parts are colored: kept, one color, a gradient, metallic, a pattern or a picture, with an optional bevel.
    /// Pattern and picture sizes go by the logo's height, so the look stays the same however big the logo is drawn.
    /// </summary>
    internal class LogoFill
    {
        public static readonly string[] Kinds = { "Original", "Solid", "Gradient", "Metallic", "Pattern", "Picture" };
        public static readonly string[] Patterns = { "Stripes", "Dots", "Checks", "Grid", "Waves", "Noise", "Carbon" };
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public int Kind = 1;
        public List<Color> Colors = new List<Color> { Color.FromRgb(255, 200, 60), Color.FromRgb(255, 140, 40), Color.FromRgb(220, 60, 30) };
        public double Direction = 90; // gradient: 90 = top to bottom
        public int Pattern;
        public double Size = 10; // pattern: one step, % of the logo's height; picture: one tile's height, %
        public double Angle;
        public double OffsetX; // % of one step or tile
        public double OffsetY;
        public string Picture;
        public bool Tint; // picture: its light parts take the first color, its dark parts the second
        public double Bevel;
        public double Softness = 4;

        public LogoFill Copy()
        {
            var copy = (LogoFill)MemberwiseClone();
            copy.Colors = new List<Color>(Colors);
            return copy;
        }

        public string Describe()
        {
            var name = Kind == 4 ? Patterns[Math.Max(0, Math.Min(Patterns.Length - 1, Pattern))] : Kinds[Kind];
            return Bevel > 0.001 ? name + " + Bevel" : name;
        }

        private static string Hex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        public void Save(Dictionary<string, string> into, string prefix)
        {
            into[prefix + "kind"] = Kind.ToString(Inv);
            into[prefix + "colors"] = string.Join(",", Colors.Select(Hex));
            into[prefix + "direction"] = Direction.ToString(Inv);
            into[prefix + "pattern"] = Pattern.ToString(Inv);
            into[prefix + "size"] = Size.ToString(Inv);
            into[prefix + "angle"] = Angle.ToString(Inv);
            into[prefix + "ox"] = OffsetX.ToString(Inv);
            into[prefix + "oy"] = OffsetY.ToString(Inv);
            into[prefix + "picture"] = Picture ?? string.Empty;
            into[prefix + "tint"] = Tint ? "1" : "0";
            into[prefix + "bevel"] = Bevel.ToString(Inv);
            into[prefix + "soft"] = Softness.ToString(Inv);
        }

        /// <summary>The fill saved under "prefix", or null if there is none.</summary>
        public static LogoFill Load(Dictionary<string, string> d, string prefix)
        {
            string text;
            if (d == null || !d.TryGetValue(prefix + "kind", out text))
            {
                return null;
            }

            Func<string, double, double> num = (key, fallback) =>
            {
                string value;
                double parsed;
                return d.TryGetValue(prefix + key, out value) && double.TryParse(value, NumberStyles.Float, Inv, out parsed) ? parsed : fallback;
            };
            var fill = new LogoFill();
            fill.Kind = Math.Max(0, Math.Min(Kinds.Length - 1, (int)num("kind", 1)));
            string list;
            if (d.TryGetValue(prefix + "colors", out list) && !string.IsNullOrEmpty(list))
            {
                var colors = new List<Color>();
                foreach (var part in list.Split(','))
                {
                    try
                    {
                        colors.Add((Color)ColorConverter.ConvertFromString(part));
                    }
                    catch (Exception)
                    {
                    }
                }

                if (colors.Count > 0)
                {
                    fill.Colors = colors;
                }
            }

            fill.Direction = num("direction", 90);
            fill.Pattern = (int)num("pattern", 0);
            fill.Size = num("size", 10);
            fill.Angle = num("angle", 0);
            fill.OffsetX = num("ox", 0);
            fill.OffsetY = num("oy", 0);
            string picture;
            fill.Picture = d.TryGetValue(prefix + "picture", out picture) && !string.IsNullOrEmpty(picture) ? picture : null;
            fill.Tint = num("tint", 0) > 0.5;
            fill.Bevel = num("bevel", 0);
            fill.Softness = num("soft", 4);
            return fill;
        }

        private Color ColorAt(int index)
        {
            return Colors.Count == 0 ? System.Windows.Media.Colors.White : Colors[Math.Min(index, Colors.Count - 1)];
        }

        private static double Frac(double v)
        {
            return v - Math.Floor(v);
        }

        private static double Hash(int x, int y)
        {
            unchecked
            {
                var h = x * 374761393 + y * 668265263;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (double)0xFFFFFF;
            }
        }

        private static double Noise(double x, double y)
        {
            var ix = (int)Math.Floor(x);
            var iy = (int)Math.Floor(y);
            var fx = x - ix;
            var fy = y - iy;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            var a = Hash(ix, iy) + (Hash(ix + 1, iy) - Hash(ix, iy)) * fx;
            var b = Hash(ix, iy + 1) + (Hash(ix + 1, iy + 1) - Hash(ix, iy + 1)) * fx;
            return a + (b - a) * fy;
        }

        /// <summary>How much of the second pattern color shows at (u, v), measured in pattern steps.</summary>
        private double PatternAmount(double u, double v)
        {
            switch (Pattern)
            {
                case 1:
                    var cu = Frac(u) - 0.5;
                    var cv = Frac(v) - 0.5;
                    return cu * cu + cv * cv < 0.09 ? 1 : 0;
                case 2:
                    return ((int)Math.Floor(u) + (int)Math.Floor(v) & 1) == 0 ? 0 : 1;
                case 3:
                    return Frac(u) < 0.12 || Frac(v) < 0.12 ? 1 : 0;
                case 4:
                    return Frac(u + Math.Sin(v * Math.PI * 2) * 0.3) < 0.5 ? 0 : 1;
                case 5:
                    return Noise(u, v) * 0.55 + Noise(u * 2.1, v * 2.1) * 0.3 + Noise(u * 4.3, v * 4.3) * 0.15;
                case 6:
                    var odd = ((int)Math.Floor(u) + (int)Math.Floor(v) & 1) == 1;
                    var f = odd ? Frac(u) : Frac(v);
                    return 0.5 - 0.5 * Math.Cos(f * Math.PI * 2);
                default:
                    return Frac(u) < 0.5 ? 0 : 1;
            }
        }

        private static Px tile;
        private static string tileKey;

        /// <summary>The fill picture scaled so one tile is "height" pixels tall, or null if it can't be read.</summary>
        private static Px Tile(string path, int height)
        {
            var key = path + "|" + height;
            if (key == tileKey)
            {
                return tile;
            }

            try
            {
                var picture = MediaBorders.Load(path);
                var scale = height / (double)picture.PixelHeight;
                BitmapSource scaled = new TransformedBitmap(picture, new ScaleTransform(scale, scale));
                tile = Px.From(scaled, int.MaxValue);
            }
            catch (Exception ex)
            {
                Util.Log("Fill picture unreadable: " + ex.Message);
                tile = null;
            }

            tileKey = key;
            return tile;
        }

        /// <summary>The logo with its solid parts filled; see-through stays as it was.</summary>
        public Px Apply(Px logo)
        {
            var result = logo.Copy();
            var w = logo.W;
            var h = logo.H;
            if (Kind != 0)
            {
                var stops = Kind == 1 ? new List<Color> { ColorAt(0) } : Kind == 3 ? Metal(ColorAt(0)) : new List<Color>(Colors);
                var radians = Direction * Math.PI / 180;
                var gx = Math.Cos(radians);
                var gy = Math.Sin(radians);
                var extent = Math.Abs(w * gx) + Math.Abs(h * gy);
                var step = Math.Max(2.0, Size / 100 * h);
                var turn = Angle * Math.PI / 180;
                var cos = Math.Cos(turn);
                var sin = Math.Sin(turn);
                Px pic = null;
                if (Kind == 5)
                {
                    pic = string.IsNullOrEmpty(Picture) ? null : Tile(Picture, (int)Math.Max(4, Math.Round(step)));
                    if (pic == null)
                    {
                        return result; // nothing to fill with yet
                    }
                }

                var a = ColorAt(0);
                var b = ColorAt(1);
                var subs = new[] { -0.25, 0.25 };
                for (var y = 0; y < h; y++)
                {
                    for (var x = 0; x < w; x++)
                    {
                        var at = (y * w + x) * 4;
                        if (logo.D[at + 3] == 0)
                        {
                            continue;
                        }

                        double r = 0, g = 0, bl = 0;
                        if (Kind == 1 || Kind == 2 || Kind == 3)
                        {
                            var t = ((x - w / 2.0) * gx + (y - h / 2.0) * gy) / Math.Max(1, extent) + 0.5;
                            var c = Gradient(stops, t);
                            r = c[0];
                            g = c[1];
                            bl = c[2];
                        }
                        else
                        {
                            // 2 x 2 samples per pixel, so thin stripes and small dots stay smooth
                            foreach (var sy in subs)
                            {
                                foreach (var sx in subs)
                                {
                                    var dx = x + sx - w / 2.0 - OffsetX / 100 * step;
                                    var dy = y + sy - h / 2.0 - OffsetY / 100 * step;
                                    var u = dx * cos + dy * sin;
                                    var v = -dx * sin + dy * cos;
                                    if (pic != null)
                                    {
                                        var px = (int)Math.Floor(u) % pic.W;
                                        var py = (int)Math.Floor(v) % pic.H;
                                        if (px < 0)
                                        {
                                            px += pic.W;
                                        }

                                        if (py < 0)
                                        {
                                            py += pic.H;
                                        }

                                        var pi = (py * pic.W + px) * 4;
                                        bl += pic.D[pi];
                                        g += pic.D[pi + 1];
                                        r += pic.D[pi + 2];
                                    }
                                    else
                                    {
                                        var m = PatternAmount(u / step, v / step);
                                        r += a.R + (b.R - a.R) * m;
                                        g += a.G + (b.G - a.G) * m;
                                        bl += a.B + (b.B - a.B) * m;
                                    }
                                }
                            }

                            r /= 4;
                            g /= 4;
                            bl /= 4;
                            if (pic != null && Tint)
                            {
                                var light = (0.299 * r + 0.587 * g + 0.114 * bl) / 255;
                                r = b.R + (a.R - b.R) * light;
                                g = b.G + (a.G - b.G) * light;
                                bl = b.B + (a.B - b.B) * light;
                            }
                        }

                        result.D[at] = (byte)Math.Max(0, Math.Min(255, Math.Round(bl)));
                        result.D[at + 1] = (byte)Math.Max(0, Math.Min(255, Math.Round(g)));
                        result.D[at + 2] = (byte)Math.Max(0, Math.Min(255, Math.Round(r)));
                    }
                }
            }

            if (Bevel > 0.001)
            {
                AddBevel(result);
            }

            return result;
        }

        private static List<Color> Metal(Color c)
        {
            Func<double, double, Color> mix = (shade, toWhite) =>
            {
                Func<byte, byte> one = v => (byte)Math.Max(0, Math.Min(255, Math.Round(v * shade + (255 - v * shade) * toWhite)));
                return Color.FromRgb(one(c.R), one(c.G), one(c.B));
            };
            // dark, light, a bright band just past the middle, then dark again
            return new List<Color> { mix(0.45, 0), mix(0.8, 0.15), mix(1, 0.55), mix(1, 0.85), mix(0.75, 0), mix(0.5, 0), mix(0.4, 0) };
        }

        private static double[] Gradient(List<Color> stops, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            if (stops.Count == 1)
            {
                return new double[] { stops[0].R, stops[0].G, stops[0].B };
            }

            var pos = t * (stops.Count - 1);
            var i = Math.Min(stops.Count - 2, (int)Math.Floor(pos));
            var f = pos - i;
            var c0 = stops[i];
            var c1 = stops[i + 1];
            return new[] { c0.R + (c1.R - c0.R) * f, c0.G + (c1.G - c0.G) * f, c0.B + (c1.B - c0.B) * f };
        }

        private static void BoxBlur(float[] a, int w, int h, int radius)
        {
            var tmp = new float[a.Length];
            var span = 2 * radius + 1;
            for (var y = 0; y < h; y++)
            {
                double sum = 0;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += a[y * w + Math.Max(0, Math.Min(w - 1, k))];
                }

                for (var x = 0; x < w; x++)
                {
                    tmp[y * w + x] = (float)(sum / span);
                    sum += a[y * w + Math.Min(w - 1, x + radius + 1)] - a[y * w + Math.Max(0, x - radius)];
                }
            }

            for (var x = 0; x < w; x++)
            {
                double sum = 0;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += tmp[Math.Max(0, Math.Min(h - 1, k)) * w + x];
                }

                for (var y = 0; y < h; y++)
                {
                    a[y * w + x] = (float)(sum / span);
                    sum += tmp[Math.Min(h - 1, y + radius + 1) * w + x] - tmp[Math.Max(0, y - radius) * w + x];
                }
            }
        }

        /// <summary>Lights the logo's edges from the top left and shades them at the bottom right, like a raised shape.</summary>
        private void AddBevel(Px p)
        {
            var w = p.W;
            var h = p.H;
            var height = new float[w * h];
            for (var i = 0; i < height.Length; i++)
            {
                height[i] = p.D[i * 4 + 3] / 255f;
            }

            var radius = Math.Max(1, (int)Math.Round(Softness * h / 300.0));
            for (var pass = 0; pass < 3; pass++)
            {
                BoxBlur(height, w, h, radius);
            }

            var strength = Bevel * radius * 3.0;
            for (var y = 1; y < h - 1; y++)
            {
                for (var x = 1; x < w - 1; x++)
                {
                    var i = y * w + x;
                    if (p.D[i * 4 + 3] == 0)
                    {
                        continue;
                    }

                    var gx = (height[i + 1] - height[i - 1]) / 2;
                    var gy = (height[i + w] - height[i - w]) / 2;
                    var shade = (gx + gy) * strength; // rising toward the top left is lit
                    for (var c = 0; c < 3; c++)
                    {
                        double v = p.D[i * 4 + c];
                        v = shade > 0 ? v + (255 - v) * Math.Min(1, shade) * 0.85 : v - v * Math.Min(1, -shade) * 0.7;
                        p.D[i * 4 + c] = (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
                    }
                }
            }
        }
    }
}
