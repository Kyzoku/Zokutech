using System;

namespace PlayniteToolkit
{
    /// <summary>A picture as plain BGRA bytes (not premultiplied).</summary>
    internal class Pixels
    {
        public readonly int Width;
        public readonly int Height;
        public readonly byte[] Data;

        public Pixels(int width, int height)
        {
            Width = width;
            Height = height;
            Data = new byte[width * height * 4];
        }

        public int Index(int x, int y)
        {
            return (y * Width + x) * 4;
        }
    }

    internal enum BorderState
    {
        Plain,
        Done,
        OldCorners
    }

    /// <summary>The border style: black 2px inside the picture; icons also get round corners.</summary>
    internal static class BorderPixels
    {
        public const int Border = 2;
        public const double IconRadius = 19.5;
        private const int Samples = 8;

        /// <summary>How much of pixel (x, y) lies inside a rounded rectangle, 0..1.</summary>
        private static double Coverage(int x, int y, double left, double top, double right, double bottom, double radius)
        {
            var nearX = x < left + radius + 1 || x > right - radius - 2;
            var nearY = y < top + radius + 1 || y > bottom - radius - 2;
            if (!(nearX && nearY))
            {
                return x + 0.5 > left && x + 0.5 < right && y + 0.5 > top && y + 0.5 < bottom ? 1 : 0;
            }

            var hits = 0;
            for (var j = 0; j < Samples; j++)
            {
                for (var i = 0; i < Samples; i++)
                {
                    var px = x + (i + 0.5) / Samples;
                    var py = y + (j + 0.5) / Samples;
                    if (px < left || px > right || py < top || py > bottom)
                    {
                        continue;
                    }

                    var dx = Math.Max(Math.Max(left + radius - px, px - (right - radius)), 0);
                    var dy = Math.Max(Math.Max(top + radius - py, py - (bottom - radius)), 0);
                    if (dx * dx + dy * dy <= radius * radius)
                    {
                        hits++;
                    }
                }
            }

            return hits / (double)(Samples * Samples);
        }

        /// <summary>
        /// Puts the frame on a picture that is already the final size. "art" covers the whole size;
        /// only its part inside the border shows. radius 0 = square corners.
        /// </summary>
        public static Pixels Frame(Pixels art, double radius)
        {
            var w = art.Width;
            var h = art.Height;
            var result = new Pixels(w, h);
            var innerRadius = Math.Max(0, radius - Border);
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = art.Index(x, y);
                    var outer = radius > 0 ? Coverage(x, y, 0, 0, w, h, radius) : 1;
                    var inner = Coverage(x, y, Border, Border, w - Border, h - Border, innerRadius);
                    var alpha = art.Data[i + 3] / 255.0;
                    for (var c = 0; c < 3; c++)
                    {
                        result.Data[i + c] = (byte)Math.Round(art.Data[i + c] * alpha * inner);
                    }

                    result.Data[i + 3] = (byte)Math.Round(outer * 255);
                }
            }

            return result;
        }

        private static bool IsBlack(Pixels p, int x, int y)
        {
            var i = p.Index(x, y);
            return p.Data[i] < 40 && p.Data[i + 1] < 40 && p.Data[i + 2] < 40 && p.Data[i + 3] > 250;
        }

        /// <summary>True when the outer 2 pixels of all four sides are black (corners ignored if skip > 0).</summary>
        private static bool HasBlackEdge(Pixels p, int skip)
        {
            var total = 0;
            var black = 0;
            for (var d = 0; d < Border; d++)
            {
                for (var x = skip; x < p.Width - skip; x++)
                {
                    total += 2;
                    black += (IsBlack(p, x, d) ? 1 : 0) + (IsBlack(p, x, p.Height - 1 - d) ? 1 : 0);
                }

                for (var y = skip; y < p.Height - skip; y++)
                {
                    total += 2;
                    black += (IsBlack(p, d, y) ? 1 : 0) + (IsBlack(p, p.Width - 1 - d, y) ? 1 : 0);
                }
            }

            return black >= total * 0.98;
        }

        /// <summary>A copy with the 2 border pixels of each side in pure black (rounded corners are left alone). Compressing makes black slightly gray.</summary>
        public static Pixels Blacken(Pixels old, bool round)
        {
            var result = new Pixels(old.Width, old.Height);
            Buffer.BlockCopy(old.Data, 0, result.Data, 0, old.Data.Length);
            var skip = round ? 24 : 0;
            Action<int, int> black = (x, y) =>
            {
                var i = result.Index(x, y);
                result.Data[i] = result.Data[i + 1] = result.Data[i + 2] = 0;
            };
            for (var d = 0; d < Border; d++)
            {
                for (var x = skip; x < old.Width - skip; x++)
                {
                    black(x, d);
                    black(x, old.Height - 1 - d);
                }

                for (var y = skip; y < old.Height - skip; y++)
                {
                    black(d, y);
                    black(old.Width - 1 - d, y);
                }
            }

            return result;
        }

        /// <summary>The corner radius a framed icon was made with, read along the top-left diagonal.</summary>
        public static double CornerRadius(Pixels p)
        {
            var previous = 0.0;
            var limit = Math.Min(p.Width, p.Height) / 3;
            for (var n = 0; n < limit; n++)
            {
                var a = p.Data[p.Index(n, n) + 3] / 255.0;
                if (a >= 0.5)
                {
                    var edge = n == 0 ? 0 : n - 0.5 + (0.5 - previous) / (a - previous);
                    var radius = edge / (1 - Math.Sqrt(0.5));
                    return Math.Abs(radius - IconRadius) <= 2.5 ? IconRadius : radius;
                }

                previous = a;
            }

            return IconRadius;
        }

        /// <summary>What a picture that already has its final size looks like now.</summary>
        public static BorderState Inspect(Pixels p, bool roundCorners)
        {
            if (!roundCorners)
            {
                return HasBlackEdge(p, 0) ? BorderState.Done : BorderState.Plain;
            }

            if (p.Data[3] > 10 || !HasBlackEdge(p, 40))
            {
                return BorderState.Plain;
            }

            var radius = CornerRadius(p);
            var size = (int)Math.Ceiling(radius) + 4;
            double difference = 0;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    difference += Math.Abs(p.Data[p.Index(x, y) + 3] - Coverage(x, y, 0, 0, p.Width, p.Height, radius) * 255);
                }
            }

            return difference / (size * size) < 2 ? BorderState.Done : BorderState.OldCorners;
        }

        /// <summary>
        /// Redraws the corners of an icon that already has a border. Art hidden under the old corner
        /// is filled in from just inside it.
        /// </summary>
        public static Pixels RepairCorners(Pixels old)
        {
            var w = old.Width;
            var h = old.Height;
            var radius = CornerRadius(old);
            var safe = radius - 4;
            var art = new Pixels(w, h);
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var sx = x;
                    var sy = y;
                    var cx = x + 0.5 < radius ? radius : (x + 0.5 > w - radius ? w - radius : -1);
                    var cy = y + 0.5 < radius ? radius : (y + 0.5 > h - radius ? h - radius : -1);
                    if (cx >= 0 && cy >= 0)
                    {
                        var dx = x + 0.5 - cx;
                        var dy = y + 0.5 - cy;
                        var distance = Math.Sqrt(dx * dx + dy * dy);
                        if (distance > safe)
                        {
                            sx = (int)Math.Floor(cx + dx * safe / distance);
                            sy = (int)Math.Floor(cy + dy * safe / distance);
                        }
                    }

                    Array.Copy(old.Data, old.Index(sx, sy), art.Data, art.Index(x, y), 4);
                }
            }

            return Frame(art, radius);
        }
    }
}
