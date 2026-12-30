using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Toolkit's colors, taken from the active Playnite theme: accent from GlyphColor, tiles from
    /// PopupBackgroundColor and PopupBorderColor, controls from ControlBackgroundColor, text from TextColor.
    /// Without a theme (or a missing color) it falls back to Helium Tweaked (Teal)'s colors.
    /// XAML text uses tokens such as @DEEP@ and @TILE@, which <see cref="Fill"/> replaces with these colors.
    /// </summary>
    internal static class Tk
    {
        private static bool ready;

        /// <summary>The theme's bright accent (teal on Helium Tweaked (Teal), pink on Helium Tweaked (Pink)). Borders, progress bars, focus.</summary>
        public static Color Accent;

        /// <summary>A deeper accent that keeps white text readable. Selected items, switches that are on, the main button.</summary>
        public static Color Deep;

        /// <summary>Text on <see cref="Deep"/>.</summary>
        public static Color OnDeep;

        /// <summary>Tile fill: a see-through dark wash (about 19% black), so a tile is a little darker than any window color, like the Image Queue boxes.</summary>
        public static Color Tile;

        /// <summary>Tile outline: a neutral white line at about 24%, the same on every theme.</summary>
        public static Color TileBorder;

        /// <summary>The theme's solid popup fill, for menus and as the blend target for muted text.</summary>
        public static Color Popup;

        /// <summary>The theme's solid popup border, for menus.</summary>
        public static Color PopupBorder;

        /// <summary>Button, text box and switch fill.</summary>
        public static Color Control;

        /// <summary>Button and row fill under the mouse.</summary>
        public static Color Hover;

        /// <summary>Tile fill under the mouse.</summary>
        public static Color TileHover;

        /// <summary>Hover, selected and main-button fill: the side list's own highlight color, brightened halfway toward <see cref="Deep"/>.</summary>
        public static Color Lift;

        /// <summary>Normal text.</summary>
        public static Color Text;

        /// <summary>Softer text for explanations, made by blending the text color toward the tile fill (never with Opacity).</summary>
        public static Color Muted;

        public static Brush AccentBrush { get { Ensure(); return Freeze(Accent); } }

        /// <summary>Text on the bright accent: a very dark shade of it, because white can't be read on teal or pink. White on a dark accent.</summary>
        public static Brush OnAccentBrush
        {
            get
            {
                Ensure();
                return Freeze(Contrast(Accent, Colors.White) >= 4.5 ? Colors.White : Mix(Accent, Colors.Black, 0.84));
            }
        }

        public static Brush DeepBrush { get { Ensure(); return Freeze(Deep); } }

        public static Brush TileBrush { get { Ensure(); return Freeze(Tile); } }

        public static Brush TileBorderBrush { get { Ensure(); return Freeze(TileBorder); } }

        public static Brush ControlBrush { get { Ensure(); return Freeze(Control); } }

        public static Brush HoverBrush { get { Ensure(); return Freeze(Hover); } }

        public static Brush MutedBrush { get { Ensure(); return Freeze(Muted); } }

        /// <summary>The accent at 25%, for a selected tile.</summary>
        public static Brush TintBrush { get { Ensure(); return Freeze(Color.FromArgb(0x40, Accent.R, Accent.G, Accent.B)); } }

        private static Brush Freeze(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        /// <summary>Ensures the colors are read from the theme. Safe to call often.</summary>
        public static void Ensure()
        {
            if (ready)
            {
                return;
            }

            bool found;
            Accent = Read("GlyphColor", Color.FromRgb(0x5E, 0xC4, 0xB2), out found);
            bool dummy;
            Popup = Read("PopupBackgroundColor", Color.FromRgb(0x18, 0x1B, 0x21), out dummy);
            PopupBorder = Read("PopupBorderColor", Color.FromRgb(0x31, 0x61, 0x59), out dummy);
            Popup = Color.FromRgb(Popup.R, Popup.G, Popup.B);
            PopupBorder = Color.FromRgb(PopupBorder.R, PopupBorder.G, PopupBorder.B);
            Control = Read("ControlBackgroundColor", Color.FromRgb(0x28, 0x2B, 0x31), out dummy);
            if (Control.A < 0xFF)
            {
                Control = Color.FromRgb(0x28, 0x2B, 0x31);
            }

            Text = Read("TextColor", Color.FromRgb(0xE8, 0xEA, 0xED), out dummy);
            Text = Color.FromRgb(Text.R, Text.G, Text.B);

            Tile = Color.FromArgb(0x30, 0, 0, 0);
            TileBorder = Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF);
            Deep = DeepFor(Accent);
            OnDeep = Colors.White;
            Lift = Mix(ListHighlight(), Deep, 0.5);
            Hover = Mix(Control, Accent, 0.28);
            TileHover = Color.FromArgb(0x26, Accent.R, Accent.G, Accent.B);
            Muted = Mix(Text, Popup, 0.30);

            // A theme that wasn't found (Playnite not ready yet) gets the fallbacks now and a second look later.
            ready = found;
        }

        /// <summary>The middle color of the theme's MenusHoverBrush (what its side list paints for hover and selected).</summary>
        private static Color ListHighlight()
        {
            try
            {
                var app = Application.Current;
                var gradient = app == null ? null : app.TryFindResource("MenusHoverBrush") as GradientBrush;
                if (gradient != null && gradient.GradientStops.Count > 0)
                {
                    var color = gradient.GradientStops[gradient.GradientStops.Count / 2].Color;
                    return Color.FromRgb(color.R, color.G, color.B);
                }

                var solid = app == null ? null : app.TryFindResource("MenusHoverBrush") as SolidColorBrush;
                if (solid != null)
                {
                    return Color.FromRgb(solid.Color.R, solid.Color.G, solid.Color.B);
                }
            }
            catch (Exception)
            {
                // use the fallback
            }

            return Color.FromRgb(0x28, 0x57, 0x4F);
        }

        private static Color Read(string key, Color fallback, out bool found)
        {
            found = false;
            try
            {
                var app = Application.Current;
                if (app != null)
                {
                    var value = app.TryFindResource(key);
                    if (value is Color)
                    {
                        found = true;
                        return (Color)value;
                    }

                    var brush = value as SolidColorBrush;
                    if (brush != null)
                    {
                        found = true;
                        return brush.Color;
                    }
                }
            }
            catch (Exception)
            {
                // use the fallback
            }

            return fallback;
        }

        /// <summary>The deeper accent: the Helium Tweaked themes' chosen shades (Teal, Pink, and the older blue and Pastel), otherwise the accent darkened until white text reads on it.</summary>
        private static Color DeepFor(Color accent)
        {
            var key = (accent.R << 16) | (accent.G << 8) | accent.B;
            if (key == 0x5EC4B2)
            {
                return Color.FromRgb(0x0F, 0x76, 0x66);
            }

            if (key == 0xEE94C1)
            {
                return Color.FromRgb(0xAB, 0x3F, 0x7C);
            }

            if (key == 0x1A9FFF)
            {
                return Color.FromRgb(0x16, 0x68, 0xC4);
            }

            if (key == 0xE8AFD7)
            {
                return Color.FromRgb(0xB0, 0x3F, 0x85);
            }

            double h, s, l;
            ToHsl(accent, out h, out s, out l);
            var color = accent;
            for (var step = 0; step < 100 && Contrast(color, Colors.White) < 5.4 && l > 0.05; step++)
            {
                l -= 0.01;
                color = FromHsl(h, s, l);
            }

            return color;
        }

        public static Color Mix(Color from, Color to, double amount)
        {
            return Color.FromRgb(
                (byte)Math.Round(from.R + (to.R - from.R) * amount),
                (byte)Math.Round(from.G + (to.G - from.G) * amount),
                (byte)Math.Round(from.B + (to.B - from.B) * amount));
        }

        private static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        private static double Contrast(Color a, Color b)
        {
            var la = 0.2126 * Channel(a.R) + 0.7152 * Channel(a.G) + 0.0722 * Channel(a.B);
            var lb = 0.2126 * Channel(b.R) + 0.7152 * Channel(b.G) + 0.0722 * Channel(b.B);
            var hi = Math.Max(la, lb);
            var lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        private static void ToHsl(Color color, out double h, out double s, out double l)
        {
            var r = color.R / 255.0;
            var g = color.G / 255.0;
            var b = color.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2;
            h = 0;
            s = 0;
            if (max == min)
            {
                return;
            }

            var d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r)
            {
                h = (g - b) / d + (g < b ? 6 : 0);
            }
            else if (max == g)
            {
                h = (b - r) / d + 2;
            }
            else
            {
                h = (r - g) / d + 4;
            }

            h /= 6;
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0)
            {
                t += 1;
            }

            if (t > 1)
            {
                t -= 1;
            }

            if (t < 1.0 / 6)
            {
                return p + (q - p) * 6 * t;
            }

            if (t < 0.5)
            {
                return q;
            }

            if (t < 2.0 / 3)
            {
                return p + (q - p) * (2.0 / 3 - t) * 6;
            }

            return p;
        }

        private static Color FromHsl(double h, double s, double l)
        {
            if (s == 0)
            {
                var gray = (byte)Math.Round(l * 255);
                return Color.FromRgb(gray, gray, gray);
            }

            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;
            return Color.FromRgb(
                (byte)Math.Round(HueToRgb(p, q, h + 1.0 / 3) * 255),
                (byte)Math.Round(HueToRgb(p, q, h) * 255),
                (byte)Math.Round(HueToRgb(p, q, h - 1.0 / 3) * 255));
        }

        /// <summary>#AARRGGBB, for fills and borders that are partly see-through.</summary>
        public static string HexA(Color color)
        {
            return "#" + color.A.ToString("X2", CultureInfo.InvariantCulture) + Hex(color).Substring(1);
        }

        public static string Hex(Color color)
        {
            return "#" + color.R.ToString("X2", CultureInfo.InvariantCulture) + color.G.ToString("X2", CultureInfo.InvariantCulture)
                + color.B.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>Replaces the color tokens in XAML text (@ACCENT@, @WARN@, @WARNFILL@, @WARNEDGE@, @DANGER@, @DANGEROVER@, @DANGERDOWN@, @DANGEREDGE@, @DEEP@, @ONDEEP@, @TINT@, @TILE@, @TILEHOVER@, @TILEBORDER@, @MENU@, @MENUBORDER@, @CONTROL@, @MENUHOVER@ (hover, selected and main-button fill), @HOVER@, @MUTED@, @TEXT@).</summary>
        public static string Fill(string xaml)
        {
            if (xaml == null || xaml.IndexOf('@') < 0)
            {
                return xaml;
            }

            Ensure();
            return xaml
                .Replace("@ACCENT@", Hex(Accent))
                .Replace("@WARN@", Hex(Ui.Warn))
                .Replace("@WARNFILL@", "#1F" + Hex(Ui.Warn).Substring(1))
                .Replace("@WARNEDGE@", "#8C" + Hex(Ui.Warn).Substring(1))
                .Replace("@DANGER@", Hex(Ui.Danger))
                .Replace("@DANGEROVER@", Hex(Mix(Ui.Danger, Colors.White, 0.10)))
                .Replace("@DANGERDOWN@", Hex(Mix(Ui.Danger, Colors.Black, 0.18)))
                .Replace("@DANGEREDGE@", Hex(Mix(Ui.Danger, Colors.White, 0.35)))
                .Replace("@DEEP@", Hex(Deep))
                .Replace("@ONDEEP@", Hex(OnDeep))
                .Replace("@TINT@", "#40" + Hex(Accent).Substring(1))
                .Replace("@TILEHOVER@", HexA(TileHover))
                .Replace("@TILEBORDER@", HexA(TileBorder))
                .Replace("@TILE@", HexA(Tile))
                .Replace("@MENUBORDER@", Hex(PopupBorder))
                .Replace("@MENU@", Hex(Popup))
                .Replace("@CONTROL@", Hex(Control))
                .Replace("@MENUHOVER@", Hex(Lift))
                .Replace("@HOVER@", Hex(Hover))
                .Replace("@MUTED@", Hex(Muted))
                .Replace("@TEXT@", Hex(Text));
        }
    }
}
