using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Splits a game's name into lines for a header or cover.</summary>
    internal static class NameLines
    {
        /// <summary>The name, and the part after ": " or " - " (empty when there is none).</summary>
        public static string[] Split(string name)
        {
            name = (name ?? string.Empty).Trim();
            var at = -1;
            var length = 0;
            foreach (var mark in new[] { ": ", " - ", " \u2013 " })
            {
                var found = name.IndexOf(mark, StringComparison.Ordinal);
                if (found > 1 && (at < 0 || found < at))
                {
                    at = found;
                    length = mark.Length;
                }
            }

            return at < 0 || at + length >= name.Length ? new[] { name, string.Empty } : new[] { name.Substring(0, at).Trim(), name.Substring(at + length).Trim() };
        }

        /// <summary>The words in exactly "count" lines, as even as possible; null if there are fewer words.</summary>
        public static List<string> Wrap(string text, int count)
        {
            var words = (text ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < count || count < 1)
            {
                return null;
            }

            if (count == 1)
            {
                return new List<string> { string.Join(" ", words) };
            }

            List<string> best = null;
            for (var first = 1; first <= words.Length - count + 1; first++)
            {
                var rest = Wrap(string.Join(" ", words.Skip(first).ToArray()), count - 1);
                rest.Insert(0, string.Join(" ", words.Take(first).ToArray()));
                if (best == null || rest.Max(l => l.Length) < best.Max(l => l.Length))
                {
                    best = rest;
                }
            }

            return best;
        }

        /// <summary>
        /// The lines of a name with their sizes (1 = the name, smaller = its second part) that come out largest in a box
        /// of this shape. "cap" is the largest letter size, in the box's own units.
        /// </summary>
        public static List<Tuple<string, double>> Fit(string name, double boxWidth, double boxHeight, double cap)
        {
            var parts = Split(name);
            List<Tuple<string, double>> best = null;
            var bestSize = 0.0;
            for (var count = 1; count <= 4; count++)
            {
                var main = Wrap(parts[0], count);
                if (main == null)
                {
                    break;
                }

                for (var under = parts[1].Length == 0 ? 0 : 1; under <= (parts[1].Length == 0 ? 0 : 2); under++)
                {
                    var second = under == 0 ? new List<string>() : Wrap(parts[1], under);
                    if (second == null)
                    {
                        break;
                    }

                    var lines = main.Select(l => Tuple.Create(l, 1.0)).Concat(second.Select(l => Tuple.Create(l, 0.52))).ToList();
                    var width = lines.Max(l => l.Item1.Length * 0.48 * l.Item2);
                    var height = lines.Sum(l => 1.12 * l.Item2);
                    var size = Math.Min(cap, Math.Min(boxWidth / width, boxHeight / height));
                    if (best == null || size > bestSize * 1.1) // more lines only when they really help
                    {
                        best = lines;
                        bestSize = size;
                    }
                }
            }

            return best ?? new List<Tuple<string, double>> { Tuple.Create(parts[0], 1.0) };
        }
    }

    /// <summary>Quick Style: a header or cover from a screenshot and the game's name, in one of three styles.</summary>
    internal static partial class HeaderBuilder
    {
        private const string QuickFont = "Anton";
        private const string QuickFontSpare = "Impact"; // comes with Windows

        private class Quick
        {
            public BitmapSource Back;
            public BitmapSource Name;
            public bool ColorOnly;
            public Dictionary<string, string> Settings; // what the builder's sliders are set to
        }

        private class Shot
        {
            public string Label;
            public BitmapSource Picture; // null = still to be downloaded
            public RemoteImage Remote;
        }

        /// <summary>The picture's most vivid color, and a very dark shade of it.</summary>
        private static Color[] QuickColors(BitmapSource picture)
        {
            var weights = new double[24];
            var sums = new double[24, 3];
            if (picture != null)
            {
                var p = Px.From(picture, 64);
                for (var i = 0; i < p.D.Length; i += 4)
                {
                    double b = p.D[i], g = p.D[i + 1], r = p.D[i + 2];
                    var max = Math.Max(r, Math.Max(g, b));
                    var min = Math.Min(r, Math.Min(g, b));
                    var spread = max - min;
                    if (p.D[i + 3] < 128 || max < 50 || spread < max * 0.25)
                    {
                        continue; // see-through, dark or gray
                    }

                    var hue = max == r ? (g - b) / spread + 6 : max == g ? (b - r) / spread + 8 : (r - g) / spread + 10;
                    var bin = (int)(hue * 4) % 24;
                    var weight = spread / max * max * spread / 65025;
                    weights[bin] += weight;
                    sums[bin, 0] += r * weight;
                    sums[bin, 1] += g * weight;
                    sums[bin, 2] += b * weight;
                }
            }

            var best = 0;
            for (var i = 1; i < 24; i++)
            {
                best = weights[i] > weights[best] ? i : best;
            }

            double red = 110, green = 140, blue = 190; // a calm blue when the picture has no color
            if (weights[best] > 0.2)
            {
                red = sums[best, 0] / weights[best];
                green = sums[best, 1] / weights[best];
                blue = sums[best, 2] / weights[best];
            }

            var top = Math.Max(red, Math.Max(green, blue));
            Func<double, Color> shade = brightness => Color.FromRgb((byte)(red / top * brightness), (byte)(green / top * brightness), (byte)(blue / top * brightness));
            return new[] { shade(Math.Max(top, 215)), shade(38) };
        }

        private static BitmapSource QuickGradient(Color[] colors, int width, int height)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            brush.GradientStops.Add(new GradientStop(colors[0], 0));
            brush.GradientStops.Add(new GradientStop(colors[1], 0.9));
            return QuickDraw(width, height, dc => dc.DrawRectangle(brush, null, new Rect(0, 0, width, height)));
        }

        private static BitmapSource QuickDraw(int width, int height, Action<DrawingContext> draw)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                draw(dc);
            }

            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();
            return target;
        }

        /// <summary>The heaviest upright face of a font.</summary>
        private static Typeface QuickFace(string font)
        {
            var family = new FontFamily(font);
            var face = family.FamilyTypefaces.Where(f => f.Style == FontStyles.Normal)
                .OrderBy(f => f.Stretch != FontStretches.Normal).ThenByDescending(f => f.Weight.ToOpenTypeWeight()).FirstOrDefault();
            return face == null ? new Typeface(font) : new Typeface(family, face.Style, face.Weight, face.Stretch);
        }

        /// <summary>The name as a logo. "style": 0 in the middle, 1 at the bottom (with a colored line above it), 2 color only.</summary>
        private static BitmapSource QuickName(string name, string font, bool caps, int style, Color accent, double outW, double outH, out double size)
        {
            var cover = outH > outW;
            var boxW = outW * 0.84;
            var boxH = outH * (style == 1 ? (cover ? 0.34 : 0.4) : (cover ? 0.45 : 0.6));
            var cap = outH * (cover ? 0.11 : 0.19);
            var lines = NameLines.Fit(name, boxW, boxH, cap);
            var text = string.Join("\n", lines.Select(l => caps ? l.Item1.ToUpper(CultureInfo.CurrentCulture) : l.Item1).ToArray());
            var face = QuickFace(font);
            Px body;
            size = 0.6;
            if (!RenderText(text, face, 1.12 / Math.Max(0.5, face.FontFamily.LineSpacing), lines.Select(l => l.Item2).ToList(),
                style == 1 ? TextAlignment.Left : TextAlignment.Center, out body))
            {
                return null;
            }

            if (style == 1)
            {
                // the colored line above the name; letters are 200 high here
                const int Thick = 20;
                const int Gap = 40;
                var wide = Math.Min(body.W, 230);
                var both = new Px { W = body.W, H = body.H + Thick + Gap };
                both.D = new byte[both.W * both.H * 4];
                for (var y = 0; y < Thick; y++)
                {
                    for (var x = 2; x < wide; x++)
                    {
                        var at = (y * both.W + x) * 4;
                        both.D[at] = accent.B;
                        both.D[at + 1] = accent.G;
                        both.D[at + 2] = accent.R;
                        both.D[at + 3] = 255;
                    }
                }

                Buffer.BlockCopy(body.D, 0, both.D, (Thick + Gap) * both.W * 4, body.D.Length);
                body = both;
            }

            var scale = Math.Min(cap / 200, Math.Min(boxW / body.W, boxH / body.H));
            size = Math.Max(0.1, Math.Min(1.5, scale / Math.Min(outW / body.W, outH / body.H)));
            return body.ToBitmap();
        }

        /// <summary>The builder settings of a style.</summary>
        private static Dictionary<string, string> QuickSettings(int style, double size, Color dark)
        {
            return new Dictionary<string, string>
            {
                { "anchor", style == 1 ? "6" : "4" },
                { "buffer", "0.06" },
                { "size", size.ToString(Inv) },
                { "trim", "1" },
                { "color", "0" },
                { "edge", "1" },
                { "edgeStrength", "0.5" },
                { "edgeColor", Hex(Colors.Black) },
                { "zoom", "1" },
                { "fill", Hex(style == 1 ? dark : Colors.Black) },
                { "vignette", style == 0 ? "0.2" : style == 2 ? "0.1" : "0" },
                { "bottom", style == 1 ? "1" : "0" },
                { "dark", style == 0 ? "0.5" : "0" },
                { "darkShape", "0" },
                { "darkColor", Hex(Colors.Black) }
            };
        }

        /// <summary>A small picture of a style, drawn with the same places and shades as the builder uses.</summary>
        private static BitmapSource QuickPreview(int style, BitmapSource back, BitmapSource name, double size, Color dark, double outW, double outH)
        {
            const double K = 0.5;
            return QuickDraw((int)(outW * K), (int)(outH * K), dc =>
            {
                dc.PushTransform(new ScaleTransform(K, K));
                var all = new Rect(0, 0, outW, outH);
                dc.PushClip(new RectangleGeometry(all));
                var fit = Math.Max(outW / back.PixelWidth, outH / back.PixelHeight);
                dc.DrawImage(back, new Rect((outW - back.PixelWidth * fit) / 2, (outH - back.PixelHeight * fit) / 2, back.PixelWidth * fit, back.PixelHeight * fit));
                Func<double, Color, Color> clear = (alpha, c) => Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B);
                if (style == 1)
                {
                    var fade = new LinearGradientBrush { StartPoint = new Point(0.5, 1), EndPoint = new Point(0.5, 0) };
                    foreach (var stop in new[] { new[] { 1.0, 0 }, new[] { 0.65, 0.35 }, new[] { 0.3, 0.65 }, new[] { 0.0, 1 } })
                    {
                        fade.GradientStops.Add(new GradientStop(clear(stop[0], dark), stop[1]));
                    }

                    dc.DrawRectangle(fade, null, new Rect(0, outH * 0.6, outW, outH * 0.4));
                }
                else
                {
                    var amount = style == 0 ? 0.2 : 0.1;
                    var corners = new RadialGradientBrush { RadiusX = 0.71, RadiusY = 0.71 };
                    corners.GradientStops.Add(new GradientStop(clear(0, Colors.Black), 1 - 0.85 * amount));
                    corners.GradientStops.Add(new GradientStop(clear(0.35 + amount, Colors.Black), 1));
                    dc.DrawRectangle(corners, null, all);
                }

                if (name == null)
                {
                    return;
                }

                var s = Math.Min(outW / name.PixelWidth, outH / name.PixelHeight) * size;
                var w = name.PixelWidth * s;
                var h = name.PixelHeight * s;
                var gap = 0.06 * Math.Min(outW, outH);
                var place = style == 1 ? new Rect(gap, outH - gap - h, w, h) : new Rect((outW - w) / 2, (outH - h) / 2, w, h);
                if (style == 0)
                {
                    var oval = new RadialGradientBrush();
                    oval.GradientStops.Add(new GradientStop(clear(0.5, Colors.Black), 0));
                    oval.GradientStops.Add(new GradientStop(clear(0.5, Colors.Black), 0.55));
                    oval.GradientStops.Add(new GradientStop(clear(0, Colors.Black), 1));
                    dc.DrawRectangle(oval, null, new Rect(outW / 2 - w * 0.625 - 25, outH / 2 - h * 0.75 - 25, w * 1.25 + 50, h * 1.5 + 50));
                }

                var shadow = place;
                shadow.Offset(0, 4);
                dc.PushOpacity(0.6);
                dc.PushOpacityMask(new ImageBrush(name) { ViewportUnits = BrushMappingMode.Absolute, Viewport = shadow });
                dc.DrawRectangle(Brushes.Black, null, shadow);
                dc.Pop();
                dc.Pop();
                dc.DrawImage(name, place);
            });
        }

        /// <summary>The game's screenshots, from the first source that has any.</summary>
        private static async Task<List<RemoteImage>> QuickShots(ImageSources sources, Game game)
        {
            foreach (var site in new[] { ImageSite.Steam, ImageSite.Igdb, ImageSite.Gog, ImageSite.Rawg, ImageSite.LaunchBox })
            {
                if (!sources.IsReady(site))
                {
                    continue;
                }

                try
                {
                    var match = ImageParsing.Matching(await sources.Search(site, game, game.Name, ImageKind.Screenshot), game.Name);
                    if (match == null)
                    {
                        continue;
                    }

                    var images = await sources.Images(site, match, ImageKind.Screenshot);
                    if ((images == null || images.Count == 0) && site == ImageSite.Steam)
                    {
                        images = await CommunityShots.Page(match.Id, 1);
                    }

                    if (images != null && images.Count > 0)
                    {
                        Util.Log("Quick Style: " + images.Count + " screenshots for " + game.Name + " from " + ImageSources.SiteName(site));
                        return images;
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Quick Style: " + ImageSources.SiteName(site) + " failed for " + game.Name + ": " + ex.Message);
                }
            }

            return new List<RemoteImage>();
        }

        private static async Task<BitmapSource> QuickDownload(RemoteImage image)
        {
            var bytes = await ImageSources.Download(image.Full);
            if (bytes == null && image.Fallback != null)
            {
                bytes = await ImageSources.Download(image.Fallback);
            }

            if (bytes == null)
            {
                return null;
            }

            try
            {
                using (var stream = new MemoryStream(bytes))
                {
                    var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                    var picture = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                    picture.Freeze();
                    return picture;
                }
            }
            catch (Exception ex)
            {
                Util.Log("Quick Style: couldn't read " + image.Full + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Lets the user pick a style, a font and a screenshot; null if cancelled. "chosen" is a background the user already
        /// picked (shown first), "spare" the game's own background (offered last).
        /// </summary>
        private static Quick QuickStyle(IPlayniteAPI api, ImageSources sources, Game game, Store store, bool cover, BitmapSource chosen, BitmapSource spare)
        {
            var outW = cover ? 600.0 : 920.0;
            var outH = cover ? 900.0 : 430.0;
            var saved = store.Get("quick");
            var style = Math.Max(0, Math.Min(2, (int)Num(saved, "style", 1)));
            var caps = Num(saved, "caps", 1) > 0.5;
            var fontNames = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var font = new[] { Str(saved, "font"), QuickFont, QuickFontSpare, "Arial" }.FirstOrDefault(f => f != null && fontNames.Contains(f)) ?? fontNames.FirstOrDefault();

            var shots = new List<Shot>();
            if (chosen != null)
            {
                shots.Add(new Shot { Label = "Your Background", Picture = chosen });
            }

            var at = 0;
            var closed = false;
            var searching = true;
            var turn = 0; // only the last asked-for screenshot counts
            var made = new BitmapSource[3];
            var sizes = new double[3];
            var picture = chosen;
            var colors = QuickColors(chosen ?? spare);

            var tileWidth = cover ? 150.0 : 200.0;
            var images = new Image[3];
            var tiles = new RadioButton[3];
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var labels = new[] { "Name in the Middle", "Name at the Bottom", "Color Only" };
            for (var i = 0; i < 3; i++)
            {
                var which = i;
                images[i] = new Image { Width = tileWidth, Height = Math.Round(tileWidth * outH / outW), Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(images[i], BitmapScalingMode.HighQuality);
                var text = Ui.Text(labels[i]);
                text.HorizontalAlignment = HorizontalAlignment.Center;
                text.Margin = new Thickness(0, 6, 0, 0);
                var inside = new StackPanel();
                inside.Children.Add(images[i]);
                inside.Children.Add(text);
                tiles[i] = new RadioButton { Style = EditorParts.TileStyle(), Content = inside, Margin = new Thickness(i == 0 ? 0 : 12, 0, 0, 0) };
                tiles[i].Checked += delegate { style = which; };
                row.Children.Add(tiles[i]);
            }

            var use = new Button { Content = "Use This", IsDefault = true, Tag = Look.Primary };
            var before = new Button { Content = "\u2039", Padding = new Thickness(10, 3, 10, 3), ToolTip = "Previous Screenshot" };
            var after = new Button { Content = "\u203A", Padding = new Thickness(10, 3, 10, 3), ToolTip = "Next Screenshot" };
            var where = Ui.Muted("Searching for screenshots...");
            where.VerticalAlignment = VerticalAlignment.Center;
            where.TextAlignment = TextAlignment.Center;
            where.Width = 190;

            Action paint = () =>
            {
                var gradient = QuickGradient(colors, (int)outW, (int)outH);
                for (var i = 0; i < 3; i++)
                {
                    var ready = i == 2 || picture != null;
                    tiles[i].IsEnabled = ready;
                    tiles[i].Opacity = ready ? 1 : 0.45;
                    images[i].Source = QuickPreview(i, i == 2 || picture == null ? gradient : picture, made[i], sizes[i], colors[1], outW, outH);
                }

                use.IsEnabled = made[style] != null && (style == 2 || picture != null);
            };
            Action write = () =>
            {
                for (var i = 0; i < 3; i++)
                {
                    try
                    {
                        made[i] = QuickName(game.Name, font, caps, i, colors[0], outW, outH, out sizes[i]);
                    }
                    catch (Exception ex)
                    {
                        made[i] = null;
                        Util.Log("Quick Style: the name couldn't be drawn in " + font + ": " + ex.Message);
                    }
                }

                paint();
            };
            Action count = () =>
            {
                before.IsEnabled = after.IsEnabled = shots.Count > 1;
                where.Text = shots.Count == 0 ? (searching ? "Searching for screenshots..." : "No screenshots found")
                    : (shots[at].Label ?? "Screenshot " + (shots.Take(at + 1).Count(s => s.Label == null)) + " of " + shots.Count(s => s.Label == null)) + (searching ? "..." : string.Empty);
            };
            Func<int, Task> go = async to =>
            {
                var mine = ++turn;
                at = (to + shots.Count) % shots.Count;
                count();
                var shot = shots[at];
                if (shot.Picture == null)
                {
                    where.Text = "Loading...";
                    shot.Picture = await QuickDownload(shot.Remote);
                }

                if (closed || mine != turn)
                {
                    return;
                }

                count();
                if (shot.Picture == null)
                {
                    where.Text = "Couldn't load this one";
                    return;
                }

                picture = shot.Picture;
                colors = QuickColors(picture);
                write();
            };
            before.Click += async delegate { await go(at - 1); };
            after.Click += async delegate { await go(at + 1); };
            for (var i = 0; i < 3; i++)
            {
                tiles[i].Checked += delegate { use.IsEnabled = made[style] != null && (style == 2 || picture != null); };
            }

            var fontRow = (FrameworkElement)System.Windows.Markup.XamlReader.Parse(@"
<ComboBox xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" Width=""210"" IsEditable=""True"" IsTextSearchEnabled=""True"" MaxDropDownHeight=""420"" VerticalAlignment=""Center"">
    <ComboBox.ItemsPanel><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></ComboBox.ItemsPanel>
    <ComboBox.ItemTemplate><DataTemplate><TextBlock Text=""{Binding}"" FontFamily=""{Binding}"" FontSize=""16""/></DataTemplate></ComboBox.ItemTemplate>
</ComboBox>");
            var fonts = (ComboBox)fontRow;
            fonts.Style = Application.Current.TryFindResource(typeof(ComboBox)) as Style; // typing in it needs Playnite's own look
            fonts.ItemsSource = fontNames;
            fonts.SelectedItem = font;
            fonts.SelectionChanged += delegate
            {
                var name = fonts.SelectedItem as string;
                if (name != null)
                {
                    font = name;
                    write();
                }
            };
            var capsBox = new CheckBox { Content = "All Caps", IsChecked = caps, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            capsBox.Click += delegate
            {
                caps = capsBox.IsChecked == true;
                write();
            };
            var fontLabel = Ui.Text("Font");
            fontLabel.VerticalAlignment = VerticalAlignment.Center;
            fontLabel.Margin = new Thickness(0, 0, 10, 0);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(fontLabel);
            left.Children.Add(fonts);
            left.Children.Add(capsBox);
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(before);
            right.Children.Add(where);
            right.Children.Add(after);
            var options = new WrapPanel { Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            left.Margin = new Thickness(0, 0, 20, 0);
            options.Children.Add(left);
            options.Children.Add(right);
            var body = new StackPanel();
            body.Children.Add(row);
            body.Children.Add(options);

            var hint = Ui.Muted("Everything can still be changed afterwards.");
            hint.VerticalAlignment = VerticalAlignment.Center;
            var window = Dlg.Shell(api, "Quick Style", null, Dlg.Tile(body, new Thickness(14, 14, 14, 14)), hint, use, new Button { Content = "Cancel", IsCancel = true });
            window.Width = 780;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            tiles[style].IsChecked = true;
            use.Click += delegate { window.DialogResult = true; };
            window.Closed += delegate { closed = true; };
            window.Loaded += async delegate
            {
                count();
                write();
                var found = await QuickShots(sources, game);
                if (closed)
                {
                    return;
                }

                searching = false;
                shots.AddRange(found.Select(f => new Shot { Remote = f }));
                if (spare != null && spare != chosen)
                {
                    shots.Add(new Shot { Label = "Current Background", Picture = spare });
                }

                count();
                if (picture == null && shots.Count > 0)
                {
                    await go(0);
                }
                else if (picture == null)
                {
                    tiles[2].IsChecked = true;
                }
            };
            if (window.ShowDialog() != true || made[style] == null || (style != 2 && picture == null))
            {
                return null;
            }

            store.Set("quick", new Dictionary<string, string> { { "style", style.ToString(Inv) }, { "font", font }, { "caps", caps ? "1" : "0" } });
            Util.Log("Quick Style: " + labels[style] + " in " + font + " for " + game.Name + (cover ? " (cover)" : " (header)"));
            return new Quick
            {
                Back = style == 2 ? QuickGradient(colors, (int)outW, (int)outH) : picture,
                Name = made[style],
                ColorOnly = style == 2,
                Settings = QuickSettings(style, sizes[style], colors[1])
            };
        }
    }
}
