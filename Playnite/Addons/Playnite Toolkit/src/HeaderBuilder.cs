using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>What the builder starts with when Get Images builds a header.</summary>
    internal class BuilderStart
    {
        public BitmapSource Logo;
        public int Spot = 4; // 0-8 in the 3 x 3 grid
        public bool Silent; // make the picture without showing the window
    }

    /// <summary>The builder as a part of a window: Set Image shows it inside itself, Get Images in a window of its own.</summary>
    internal class BuilderView
    {
        public FrameworkElement Root; // the picture, the strip and the controls
        public FrameworkElement Presets; // the preset row, for the window to place
        public Action Activate; // call when it is shown
        public Action Close; // call when the window closes
        public Action<string> Take; // a pasted or dropped picture: see-through ones become the logo
        public Func<string> Save; // makes the finished picture and returns its file
        public Action Remember; // keeps the settings for "Use Last Settings"
        public Func<BitmapSource> Small; // the picture as it is now, small
        public Func<BitmapSource> Logo; // the logo as chosen, or null
        public Action<BitmapSource> CarryLogo; // the logo of the other picture, if this one has none yet
        public Func<string> Missing; // "Logo", "Background" or null
        public Func<bool> HasAny; // a logo or a background is there
        public Action Changed; // called when the user changed something
        public bool Touched; // the user changed something
    }

    /// <summary>Makes a header or cover: a logo placed on a background.</summary>
    internal static class HeaderBuilder
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const string Fg = @"Foreground=""{DynamicResource TextBrush}""";

        private static string Head(string text, int top)
        {
            return "<TextBlock " + Fg + " Text=\"" + text + "\" FontSize=\"13\" FontWeight=\"SemiBold\" Margin=\"0," + top + ",0,6\"/>";
        }

        private static string SliderRow(string name, string label, double min, double max, double value)
        {
            return string.Format(Inv,
                "<DockPanel Margin=\"0,3,0,3\"><TextBlock {0} Text=\"{2}\" Width=\"100\" VerticalAlignment=\"Center\"/>" +
                "<TextBlock {0} x:Name=\"txt{1}\" Width=\"42\" DockPanel.Dock=\"Right\" TextAlignment=\"Right\" VerticalAlignment=\"Center\"/>" +
                "<Slider x:Name=\"sld{1}\" Minimum=\"{3}\" Maximum=\"{4}\" Value=\"{5}\" VerticalAlignment=\"Center\"/></DockPanel>",
                Fg, name, label, min, max, value);
        }

        private static string ColorRow(string name, string label, bool auto)
        {
            return "<DockPanel Margin=\"0,3,0,3\" LastChildFill=\"False\"><TextBlock " + Fg + " Text=\"" + label + "\" Width=\"100\" VerticalAlignment=\"Center\"/>" +
                   "<Border x:Name=\"sw" + name + "\" Width=\"30\" Height=\"18\" BorderBrush=\"#90FFFFFF\" BorderThickness=\"1\" CornerRadius=\"3\" VerticalAlignment=\"Center\"/>" +
                   "<Button x:Name=\"btn" + name + "\" Content=\"Color...\" Padding=\"10,3\" Margin=\"8,0,0,0\"/>" +
                   (auto ? "<Button x:Name=\"btn" + name + "Auto\" Content=\"Auto Color\" Padding=\"10,3\" Margin=\"6,0,0,0\"/>" : string.Empty) +
                   "</DockPanel>";
        }

        private static string ComboRow(string name, string label, params string[] items)
        {
            return "<DockPanel Margin=\"0,3,0,3\"><TextBlock " + Fg + " Text=\"" + label + "\" Width=\"100\" VerticalAlignment=\"Center\"/>" +
                   "<ComboBox x:Name=\"cmb" + name + "\" SelectedIndex=\"0\">" + string.Concat(items.Select(i => "<ComboBoxItem Content=\"" + i + "\"/>")) + "</ComboBox></DockPanel>";
        }

        private const string Line = "<Border Height=\"1\" Background=\"#40FFFFFF\" Margin=\"0,10,0,8\"/>";

        /// <summary>The builder's parts; Create puts them in place. The @...@ words become theme colors.</summary>
        private static string MainXaml()
        {
            const string Help = @"Foreground=""@MUTED@"" TextWrapping=""Wrap"" FontSize=""12""";
            const string Rule = "<Border Height=\"1\" Background=\"@TILEBORDER@\" Margin=\"0,12,0,10\"/>";
            return @"
<Grid xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <DockPanel x:Name=""partStage"">
        <TextBlock DockPanel.Dock=""Bottom"" " + Help + @" Margin=""0,8,0,0"" TextAlignment=""Center""
                   Text=""Drag to move, drag a corner to resize. Arrow keys nudge it.""/>
        <Grid x:Name=""grdHost"" Background=""Transparent"" Focusable=""True"" FocusVisualStyle=""{x:Null}"">
            <Border x:Name=""brdPreview"" Background=""#808080"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"">
                <Grid>
                    <Canvas x:Name=""cnv"" ClipToBounds=""True""/>
                    <Canvas x:Name=""cnvGuide"" IsHitTestVisible=""False""/>
                    <Canvas x:Name=""cnvGrips""/>
                </Grid>
            </Border>
        </Grid>
    </DockPanel>
    <StackPanel x:Name=""partPresets"" Orientation=""Horizontal"">
        <TextBlock Foreground=""@MUTED@"" Text=""Preset"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
        <ComboBox x:Name=""cmbPreset"" Width=""190"" VerticalAlignment=""Center""/>
        <Button x:Name=""btnLast"" Content=""Use Last Settings"" Padding=""12,5"" Margin=""8,0,0,0""/>
        <ContentControl x:Name=""hostMore"" Focusable=""False"" Margin=""8,0,0,0""/>
    </StackPanel>
    <DockPanel x:Name=""partSide"">
        <ContentControl x:Name=""hostTabs"" Focusable=""False"" DockPanel.Dock=""Top"" Margin=""0,0,0,12""/>
        <ScrollViewer x:Name=""scrSide"" VerticalScrollBarVisibility=""Auto"" Focusable=""False"">
            <Grid x:Name=""grdSide"" HorizontalAlignment=""Left"">
                <StackPanel x:Name=""tabLogo"">
                    " + Head("Placement", 0) + @"
                    <StackPanel Orientation=""Horizontal"" Margin=""0,0,0,6"">
                        <UniformGrid x:Name=""pnlPlace"" Rows=""3"" Columns=""3"" Width=""138"" Height=""102""/>
                        <StackPanel Margin=""16,0,0,0"" VerticalAlignment=""Center"">
                            <CheckBox x:Name=""chkGuide"" Content=""Buffer Line"" IsChecked=""True""/>
                            <CheckBox x:Name=""chkTrim"" Content=""Trim Empty Edges"" IsChecked=""True"" Margin=""0,8,0,0""/>
                            <Button x:Name=""btnNoLogo"" Content=""Remove Logo"" Padding=""10,3"" Margin=""0,8,0,0"" HorizontalAlignment=""Left""/>
                        </StackPanel>
                    </StackPanel>
                    " + SliderRow("Logo", "Logo Size", 0.1, 1.5, 0.6) + SliderRow("Buffer", "Edge Buffer", 0, 0.15, 0.04) + @"
                    " + Rule + Head("Logo Color", 0) + @"
                    <ContentControl x:Name=""hostColor"" Focusable=""False""/>
                    <TextBlock " + Help + @" x:Name=""txtFill"" Margin=""0,6,0,0"" Text=""Fill uses a color, gradient, pattern or picture.""/>
                    " + Rule + Head("Edge", 0) + ComboRow("Edge", "Logo Edge", "None", "Shadow", "Outline", "Glow") +
                   SliderRow("Edge", "Edge Strength", 0.1, 1, 0.6) + ColorRow("EdgeColor", "Edge Color", true) + @"
                    " + Rule + Head("Sticker", 0) + @"
                    <CheckBox x:Name=""chkSticker"" Content=""Sticker Effect"" Margin=""0,0,0,4""/>
                    " + SliderRow("Sticker", "Thickness", 1, 30, 8) + ColorRow("StickerColor", "Sticker Color", false) + @"
                </StackPanel>
                <StackPanel x:Name=""tabBack"" Visibility=""Collapsed"">
                    " + SliderRow("Zoom", "Zoom", 0.2, 3, 1) + @"
                    <Button x:Name=""btnReset"" Content=""Reset Position and Zoom"" Padding=""10,4"" Margin=""0,6,0,0"" HorizontalAlignment=""Left""/>
                    " + Rule + Head("Fill Color", 0) + ColorRow("Fill", "Fill Color", true) + @"
                    <TextBlock " + Help + @" Margin=""0,4,0,0"" Text=""Shows where the background doesn't reach. The fades blend into it.""/>
                    " + Rule + Head("Fades", 0) + SliderRow("Side", "Side Fade", 0, 1, 0) + SliderRow("Vignette", "Vignette", 0, 1, 0) +
                   SliderRow("Top", "Top Fade", 0, 1, 0) + SliderRow("Bottom", "Bottom Fade", 0, 1, 0) + @"
                </StackPanel>
                <StackPanel x:Name=""tabRead"" Visibility=""Collapsed"">
                    <Button x:Name=""btnAuto"" Content=""Auto Readability"" Padding=""10,4"" HorizontalAlignment=""Left""/>
                    <TextBlock " + Help + @" Margin=""0,6,0,0"" Text=""Tries an edge first, then darkens a little if needed.""/>
                    <TextBlock " + Fg + @" x:Name=""txtRead"" TextWrapping=""Wrap"" Margin=""0,8,0,0""/>
                    " + Rule + SliderRow("Dark", "Darken Behind", 0, 0.8, 0) + ComboRow("Dark", "Darken Shape", "Oval", "Logo Shape").Replace("x:Name=\"cmbDark\" SelectedIndex=\"0\"", "x:Name=\"cmbDark\" SelectedIndex=\"1\"") +
                   SliderRow("DarkSize", "Darken Size", 0, 1, 0.3) + ColorRow("DarkColor", "Darken Color", true) + @"
                </StackPanel>
                <StackPanel x:Name=""tabExtra"" Visibility=""Collapsed"">
                    <TextBlock " + Help + @" x:Name=""txtNoExtra"" Text=""Put your own see-through pictures on top of the logo and background. Add them on the Extras tab under the big picture.""/>
                    <StackPanel x:Name=""pnlHaveExtra"">
                        " + Head("Front to Back", 0) + @"
                        <StackPanel x:Name=""pnlLayers""/>
                        <StackPanel Orientation=""Horizontal"" Margin=""0,2,0,0"">
                            <Button x:Name=""btnLayerUp"" Content=""Move Up"" Padding=""10,3""/>
                            <Button x:Name=""btnLayerDown"" Content=""Move Down"" Padding=""10,3"" Margin=""6,0,0,0""/>
                            <Button x:Name=""btnLayerOut"" Content=""Remove"" Padding=""10,3"" Margin=""6,0,0,0""/>
                        </StackPanel>
                        <StackPanel x:Name=""pnlExtra"">
                            " + Rule + Head("Selected Picture", 0) + SliderRow("ExtraSize", "Size", 0.03, 1.5, 0.4) + SliderRow("ExtraAngle", "Rotate", -180, 180, 0) +
                   SliderRow("ExtraClear", "Opacity", 0.05, 1, 1) + @"
                            <CheckBox x:Name=""chkFlip"" Content=""Flip"" Margin=""0,6,0,0""/>
                            <CheckBox x:Name=""chkMatch"" Content=""Use Logo's Color and Edge"" Margin=""0,8,0,0""/>
                        </StackPanel>
                    </StackPanel>
                </StackPanel>
            </Grid>
        </ScrollViewer>
    </DockPanel>
</Grid>";
        }

        private static string TextXaml()
        {
            return @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    " + Dlg.TileOpen + @"><StackPanel>
    " + Head("Text", 0) + @"
    <TextBox x:Name=""txtText"" AcceptsReturn=""True"" Height=""62"" TextWrapping=""Wrap"" VerticalScrollBarVisibility=""Auto"" VerticalContentAlignment=""Stretch"" Margin=""0,0,0,6"" ToolTip=""Enter starts a new line""/>
    <DockPanel Margin=""0,3,0,3""><TextBlock " + Fg + @" Text=""Font"" Width=""100"" VerticalAlignment=""Center""/><ComboBox x:Name=""cmbFont"" IsEditable=""True"" IsTextSearchEnabled=""True"" MaxDropDownHeight=""420"">
        <ComboBox.ItemsPanel><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></ComboBox.ItemsPanel>
        <ComboBox.ItemTemplate><DataTemplate><TextBlock Text=""{Binding}"" FontFamily=""{Binding}"" FontSize=""16""/></DataTemplate></ComboBox.ItemTemplate>
    </ComboBox></DockPanel>
    <DockPanel Margin=""0,3,0,3""><TextBlock " + Fg + @" Text=""Style"" Width=""100"" VerticalAlignment=""Center""/><ComboBox x:Name=""cmbStyle""/></DockPanel>
    <DockPanel Margin=""0,3,0,3""><TextBlock " + Fg + @" Text=""Alignment"" Width=""100"" VerticalAlignment=""Center""/><ContentControl x:Name=""hostAlign"" Focusable=""False""/></DockPanel>
    " + SliderRow("Spacing", "Line Spacing", 0.6, 1.6, 1) + @"<StackPanel x:Name=""pnlLineSizes""/>
    </StackPanel></Border>
    " + Dlg.TileOpen + @" Margin=""0,12,0,0""><StackPanel>
    " + Head("Color", 0) + @"
    <DockPanel Margin=""0,3,0,3"" LastChildFill=""False""><TextBlock " + Fg + @" Text=""Text Fill"" Width=""100"" VerticalAlignment=""Center""/>" +
           @"<Border x:Name=""swTextFill"" Width=""30"" Height=""18"" BorderBrush=""#90FFFFFF"" BorderThickness=""1"" CornerRadius=""3"" VerticalAlignment=""Center""/>" +
           @"<Button x:Name=""btnTextFill"" Content=""Fill..."" Padding=""10,3"" Margin=""8,0,0,0""/><TextBlock Foreground=""@MUTED@"" x:Name=""txtTextFill"" Margin=""8,0,0,0"" VerticalAlignment=""Center""/></DockPanel>" + ColorRow("OutlineColor", "Outline", false) +
           SliderRow("Outline", "Outline Width", 0, 30, 8) + @"
    </StackPanel></Border>
    <Border Height=""170"" Background=""#4A5F75"" CornerRadius=""8"" Margin=""0,12,0,0"" Padding=""10"">
        <Image x:Name=""imgText"" Stretch=""Uniform""/>
    </Border>
</StackPanel>";
        }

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
            public Rectangle Fill;
            public Image Back;
            public Rectangle[] Fades; // left, right, top, bottom
            public Rectangle Vignette;
            public Rectangle Patch;
            public Image[] Halo; // copies of the logo that cast the "Logo Shape" shadow
            public Image[] Edge; // copies under the logo that carry the shadow, outline or glow
            public Image Logo; // one clean logo on top
            public Canvas Target;
            public readonly Dictionary<ExtraPicture, Image[]> Extras = new Dictionary<ExtraPicture, Image[]>(); // three copies for the edge, then the picture
            public Action<Image, ExtraPicture> Added; // a new picture came into the scene
        }

        /// <summary>Builder settings kept in builder-settings.json: presets, last settings, window size, text logo.</summary>
        private class Store
        {
            private readonly string file;
            public readonly string Folder;
            public Dictionary<string, Dictionary<string, string>> Data;

            public Store(string folder)
            {
                Folder = folder;
                file = System.IO.Path.Combine(folder, "builder-settings.json");
                try
                {
                    if (File.Exists(file))
                    {
                        Data = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(file));
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Builder settings unreadable, starting fresh: " + ex.Message);
                }

                if (Data == null)
                {
                    Data = new Dictionary<string, Dictionary<string, string>>();
                }
            }

            public Dictionary<string, string> Get(string key)
            {
                Dictionary<string, string> value;
                return Data.TryGetValue(key, out value) ? value : null;
            }

            public void Set(string key, Dictionary<string, string> value)
            {
                if (value == null)
                {
                    Data.Remove(key);
                }
                else
                {
                    Data[key] = value;
                }

                try
                {
                    File.WriteAllText(file, JsonConvert.SerializeObject(Data, Formatting.Indented));
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't save builder settings: " + ex.Message);
                }
            }
        }

        private static string Hex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        private static string Hex(Color? c)
        {
            return c == null ? string.Empty : Hex(c.Value);
        }

        private static Color? ParseHex(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            try
            {
                var parsed = ColorConverter.ConvertFromString(text);
                return parsed is Color ? (Color?)(Color)parsed : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static double Num(Dictionary<string, string> d, string key, double fallback)
        {
            string text;
            double value;
            return d != null && d.TryGetValue(key, out text) && double.TryParse(text, NumberStyles.Float, Inv, out value) ? value : fallback;
        }

        private static string Str(Dictionary<string, string> d, string key)
        {
            string text;
            return d != null && d.TryGetValue(key, out text) ? text : null;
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

        private static double Light(Color c)
        {
            return 0.0722 * Lin(c.B) + 0.7152 * Lin(c.G) + 0.2126 * Lin(c.R);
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

        /// <summary>Cuts away see-through rows and columns around the logo, so its size and placement go by what shows.</summary>
        private static Px Trim(Px p)
        {
            int x0 = p.W, y0 = p.H, x1 = -1, y1 = -1;
            for (var y = 0; y < p.H; y++)
            {
                for (var x = 0; x < p.W; x++)
                {
                    if (p.D[(y * p.W + x) * 4 + 3] > 8)
                    {
                        x0 = Math.Min(x0, x);
                        x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y);
                        y1 = Math.Max(y1, y);
                    }
                }
            }

            if (x1 < 0 || (x0 == 0 && y0 == 0 && x1 == p.W - 1 && y1 == p.H - 1))
            {
                return p;
            }

            var result = new Px { W = x1 - x0 + 1, H = y1 - y0 + 1 };
            result.D = new byte[result.W * result.H * 4];
            for (var row = 0; row < result.H; row++)
            {
                Buffer.BlockCopy(p.D, ((row + y0) * p.W + x0) * 4, result.D, row * result.W * 4, result.W * 4);
            }

            return result;
        }

        /// <summary>0 keeps the colors, 1 makes every pixel white, 2 black; see-through stays as it was.</summary>
        private static Px Recolor(Px p, int mode)
        {
            if (mode == 0)
            {
                return p;
            }

            var result = new Px { W = p.W, H = p.H, D = (byte[])p.D.Clone() };
            var value = mode == 1 ? (byte)255 : (byte)0;
            for (var i = 0; i < result.D.Length; i += 4)
            {
                result.D[i] = value;
                result.D[i + 1] = value;
                result.D[i + 2] = value;
            }

            return result;
        }

        private static void Nearer(float[] d, int[] sx, int[] sy, int i, int j, int x, int y)
        {
            if (sx[j] < 0)
            {
                return;
            }

            var dx = x - sx[j];
            var dy = y - sy[j];
            var dd = (float)Math.Sqrt(dx * dx + dy * dy);
            if (dd < d[i])
            {
                d[i] = dd;
                sx[i] = sx[j];
                sy[i] = sy[j];
            }
        }

        /// <summary>For the logo with "pad" empty pixels added on every side: how far each pixel is from the logo's solid part.</summary>
        private static float[] Distances(Px p, int pad)
        {
            var w = p.W + 2 * pad;
            var h = p.H + 2 * pad;
            var d = new float[w * h];
            var sx = new int[w * h];
            var sy = new int[w * h];
            for (var i = 0; i < d.Length; i++)
            {
                d[i] = float.MaxValue;
                sx[i] = -1;
            }

            for (var y = 0; y < p.H; y++)
            {
                for (var x = 0; x < p.W; x++)
                {
                    if (p.D[(y * p.W + x) * 4 + 3] >= 128)
                    {
                        var at = (y + pad) * w + x + pad;
                        d[at] = 0;
                        sx[at] = x + pad;
                        sy[at] = y + pad;
                    }
                }
            }

            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    if (x > 0)
                    {
                        Nearer(d, sx, sy, i, i - 1, x, y);
                    }

                    if (y > 0)
                    {
                        Nearer(d, sx, sy, i, i - w, x, y);
                        if (x > 0)
                        {
                            Nearer(d, sx, sy, i, i - w - 1, x, y);
                        }

                        if (x < w - 1)
                        {
                            Nearer(d, sx, sy, i, i - w + 1, x, y);
                        }
                    }
                }
            }

            for (var y = h - 1; y >= 0; y--)
            {
                for (var x = w - 1; x >= 0; x--)
                {
                    var i = y * w + x;
                    if (x < w - 1)
                    {
                        Nearer(d, sx, sy, i, i + 1, x, y);
                    }

                    if (y < h - 1)
                    {
                        Nearer(d, sx, sy, i, i + w, x, y);
                        if (x < w - 1)
                        {
                            Nearer(d, sx, sy, i, i + w + 1, x, y);
                        }

                        if (x > 0)
                        {
                            Nearer(d, sx, sy, i, i + w - 1, x, y);
                        }
                    }
                }
            }

            return d;
        }

        /// <summary>The logo on a solid backing "thickness" pixels wider all round, like a die-cut sticker.</summary>
        private static BitmapSource Sticker(Px p, float[] dist, int distPad, int pad, double thickness, Color color)
        {
            var w = p.W + 2 * pad;
            var h = p.H + 2 * pad;
            var dw = p.W + 2 * distPad;
            var off = distPad - pad;
            var data = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var sa = Math.Max(0, Math.Min(1, thickness + 0.5 - dist[(y + off) * dw + x + off]));
                    var lx = x - pad;
                    var ly = y - pad;
                    double la = 0, lb = 0, lg = 0, lr = 0;
                    if (lx >= 0 && ly >= 0 && lx < p.W && ly < p.H)
                    {
                        var src = (ly * p.W + lx) * 4;
                        lb = p.D[src];
                        lg = p.D[src + 1];
                        lr = p.D[src + 2];
                        la = p.D[src + 3] / 255.0;
                    }

                    var a = la + sa * (1 - la);
                    if (a <= 0.001)
                    {
                        continue;
                    }

                    var o = (y * w + x) * 4;
                    var under = sa * (1 - la);
                    data[o] = (byte)Math.Round((lb * la + color.B * under) / a);
                    data[o + 1] = (byte)Math.Round((lg * la + color.G * under) / a);
                    data[o + 2] = (byte)Math.Round((lr * la + color.R * under) / a);
                    data[o + 3] = (byte)Math.Round(a * 255);
                }
            }

            return new Px { W = w, H = h, D = data }.ToBitmap();
        }

        /// <summary>
        /// Text drawn in a font: the letters in white ("body", to be filled) and the outline under them ("line"), the same size,
        /// with see-through around them. False if there is no text.
        /// </summary>
        private static bool RenderText(string text, Typeface face, double spacing, IList<double> lineSizes, Color outline, double outlineWidth, TextAlignment align, out Px body, out Px line)
        {
            body = null;
            line = null;
            if (string.IsNullOrWhiteSpace(text) || face == null)
            {
                return false;
            }

            const double Size = 200;
            // each line is set on its own, so each can have its own size (lineSizes: 1 = normal)
            var rows = text.Trim().Replace("\r", string.Empty).Split('\n');
            var formatted = new List<FormattedText>();
            var sizes = new List<double>();
            for (var i = 0; i < rows.Length; i++)
            {
                var size = Size * (lineSizes != null && i < lineSizes.Count ? lineSizes[i] : 1);
                sizes.Add(size);
#pragma warning disable 618
                formatted.Add(new FormattedText(rows[i], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White));
#pragma warning restore 618
            }

            var widest = formatted.Max(f => f.WidthIncludingTrailingWhitespace);
            var geometry = new GeometryGroup { FillRule = FillRule.Nonzero };
            var top = 0.0;
            for (var i = 0; i < formatted.Count; i++)
            {
                var room = widest - formatted[i].WidthIncludingTrailingWhitespace;
                var left = align == TextAlignment.Center ? room / 2 : align == TextAlignment.Right ? room : 0;
                var shape = formatted[i].BuildGeometry(new Point(left, top));
                if (shape != null && !shape.IsEmpty())
                {
                    geometry.Children.Add(shape);
                }

                top += face.FontFamily.LineSpacing * sizes[i] * (i < formatted.Count - 1 ? spacing : 1);
            }

            if (geometry.Children.Count == 0 || geometry.IsEmpty())
            {
                return false;
            }

            Pen pen = null;
            if (outlineWidth > 0.01)
            {
                pen = new Pen(new SolidColorBrush(outline), outlineWidth * 2) { LineJoin = PenLineJoin.Round };
            }

            var bounds = pen == null ? geometry.Bounds : geometry.GetRenderBounds(pen);
            bounds.Inflate(2, 2);
            var w = (int)Math.Ceiling(bounds.Width);
            var h = (int)Math.Ceiling(bounds.Height);
            Func<bool, Px> draw = outlinePart =>
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
                    if (outlinePart)
                    {
                        if (pen != null)
                        {
                            dc.DrawGeometry(new SolidColorBrush(outline), pen, geometry); // filled too, so no gap shows under the letters' soft edges
                        }
                    }
                    else
                    {
                        dc.DrawGeometry(Brushes.White, null, geometry);
                    }

                    dc.Pop();
                }

                var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                target.Freeze();
                return Px.From(target, int.MaxValue);
            };
            body = draw(false);
            line = draw(true);
            return true;
        }

        private static string FaceName(FamilyTypeface face)
        {
            var name = face.Weight.ToString();
            if (face.Style != FontStyles.Normal)
            {
                name += " " + face.Style;
            }

            if (face.Stretch != FontStretches.Normal)
            {
                name += " " + face.Stretch;
            }

            return name;
        }

        /// <summary>The first element of type T inside "parent" (searching its visual children), or null.</summary>
        private static T FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            var count = VisualTreeHelper.GetChildrenCount(parent);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var match = child as T ?? FindChild<T>(child);
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        /// <summary>Asks for text, font and colors and draws a text logo; null if cancelled.</summary>
        private static BitmapSource TextLogo(IPlayniteAPI api, Game game, Store store)
        {
            var saved = store.Get("text");
            var textFill = LogoFill.Load(saved, "tf.");
            if (textFill == null)
            {
                // the color saved before text fills existed
                textFill = new LogoFill { Kind = 1 };
                textFill.Colors[0] = ParseHex(Str(saved, "fill")) ?? Colors.White;
            }

            Px lastBody = null;
            var lineSizes = new List<double>();
            var savedSizes = Str(saved, "sizes");
            if (!string.IsNullOrEmpty(savedSizes))
            {
                foreach (var part in savedSizes.Split(','))
                {
                    double value;
                    if (double.TryParse(part, NumberStyles.Float, Inv, out value))
                    {
                        lineSizes.Add(value);
                    }
                }
            }

            var lineColor = ParseHex(Str(saved, "outline")) ?? Colors.Black;
            var align = (TextAlignment)(int)Num(saved, "align", (int)TextAlignment.Center);
            BitmapSource made = null;
            string chosenFont = null;
            string chosenStyle = null;
            var content = Dlg.FromXaml(api, "Text Logo", "Makes a logo from text with any font in Windows.", TextXaml(), "Use This Logo", 580, false, null, root =>
            {
                var box = (TextBox)root.FindName("txtText");
                Dlg.Field(box);
                var fonts = (ComboBox)root.FindName("cmbFont");
                // you can type in this one, which only Playnite's own drop-down look supports
                fonts.Style = Application.Current.TryFindResource(typeof(ComboBox)) as Style;
                var styles = (ComboBox)root.FindName("cmbStyle");
                var spacing = (Slider)root.FindName("sldSpacing");
                var width = (Slider)root.FindName("sldOutline");
                var image = (Image)root.FindName("imgText");
                var faces = new List<Typeface>();
                var alignValues = new[] { TextAlignment.Left, TextAlignment.Center, TextAlignment.Right };
                box.Text = game.Name;
                spacing.Value = Num(saved, "spacing", 1);
                width.Value = Num(saved, "width", 8);
                var names = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                fonts.ItemsSource = names;
                fonts.Loaded += delegate
                {
                    var edit = FindChild<TextBox>(fonts);
                    if (edit != null && fonts.SelectedItem is string)
                    {
                        edit.FontFamily = new FontFamily((string)fonts.SelectedItem);
                    }
                };
                var sizePanel = (StackPanel)root.FindName("pnlLineSizes");
                Action render = null;
                Action lineRows = () =>
                {
                    var count = Math.Max(1, box.Text.Trim().Replace("\r", string.Empty).Split('\n').Length);
                    while (lineSizes.Count < count)
                    {
                        lineSizes.Add(1);
                    }

                    if (sizePanel.Children.Count == (count > 1 ? count : 0))
                    {
                        return;
                    }

                    sizePanel.Children.Clear();
                    if (count < 2)
                    {
                        return; // one line: the font size doesn't matter, the logo is sized in the builder
                    }

                    for (var i = 0; i < count; i++)
                    {
                        var index = i;
                        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                        var label = new TextBlock { Text = "Line " + (i + 1) + " Size", Width = 100, VerticalAlignment = VerticalAlignment.Center };
                        label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                        var value = new TextBlock { Width = 42, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                        value.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                        DockPanel.SetDock(value, Dock.Right);
                        var slider = new Slider { Minimum = 0.3, Maximum = 2, Value = lineSizes[index], VerticalAlignment = VerticalAlignment.Center };
                        Sliders.Attach(slider);
                        value.Text = Math.Round(slider.Value * 100) + "%";
                        slider.ValueChanged += delegate
                        {
                            lineSizes[index] = slider.Value;
                            value.Text = Math.Round(slider.Value * 100) + "%";
                            render();
                        };
                        row.Children.Add(label);
                        row.Children.Add(value);
                        row.Children.Add(slider);
                        sizePanel.Children.Add(row);
                    }
                };
                render = () =>
                {
                    lineRows();
                    ((TextBlock)root.FindName("txtSpacing")).Text = Math.Round(spacing.Value * 100) + "%";
                    ((TextBlock)root.FindName("txtOutline")).Text = Math.Round(width.Value).ToString(Inv);
                    ((Border)root.FindName("swTextFill")).Background = new SolidColorBrush(textFill.Colors.Count > 0 ? textFill.Colors[0] : Colors.White);
                    ((TextBlock)root.FindName("txtTextFill")).Text = textFill.Describe();
                    ((Border)root.FindName("swOutlineColor")).Background = new SolidColorBrush(lineColor);
                    var face = styles.SelectedIndex >= 0 && styles.SelectedIndex < faces.Count ? faces[styles.SelectedIndex] : null;
                    try
                    {
                        Px body, line;
                        made = null;
                        lastBody = null;
                        if (RenderText(box.Text, face, spacing.Value, lineSizes, lineColor, width.Value, align, out body, out line))
                        {
                            lastBody = body;
                            made = Px.Over(textFill.Apply(body), line).ToBitmap();
                        }
                    }
                    catch (Exception ex)
                    {
                        made = null;
                        Util.Log("Text logo couldn't be drawn: " + ex.Message);
                    }

                    image.Source = made;
                    chosenFont = fonts.SelectedItem as string;
                    chosenStyle = styles.SelectedItem as string;
                };
                fonts.SelectionChanged += delegate
                {
                    var name = fonts.SelectedItem as string;
                    if (name != null)
                    {
                        // the chosen font's name shows in that font too; the theme draws the box's text itself, so set it there
                        var shownFamily = new FontFamily(name);
                        fonts.FontFamily = shownFamily;
                        fonts.ApplyTemplate();
                        var edit = FindChild<TextBox>(fonts); // the box's editable text (PART_EditableTextBox); null until the window shows

                        if (edit != null)
                        {
                            edit.FontFamily = shownFamily;
                        }
                    }

                    faces.Clear();
                    var labels = new List<string>();
                    if (name != null)
                    {
                        var family = new FontFamily(name);
                        foreach (var ft in family.FamilyTypefaces.OrderBy(t => t.Style != FontStyles.Normal).ThenBy(t => t.Weight.ToOpenTypeWeight()))
                        {
                            var label = FaceName(ft);
                            if (!labels.Contains(label))
                            {
                                labels.Add(label);
                                faces.Add(new Typeface(family, ft.Style, ft.Weight, ft.Stretch));
                            }
                        }

                        if (labels.Count == 0)
                        {
                            labels.Add("Normal");
                            faces.Add(new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal));
                        }
                    }

                    var keep = chosenStyle ?? Str(saved, "style") ?? "Bold";
                    styles.ItemsSource = labels;
                    styles.SelectedIndex = labels.Contains(keep) ? labels.IndexOf(keep) : (labels.Contains("Bold") ? labels.IndexOf("Bold") : 0);
                    render();
                };
                styles.SelectionChanged += delegate { render(); };
                box.TextChanged += delegate { render(); };
                spacing.ValueChanged += delegate { render(); };
                width.ValueChanged += delegate { render(); };
                ((ContentControl)root.FindName("hostAlign")).Content = Ui.Segmented(new[] { "Left", "Center", "Right" }, Array.IndexOf(alignValues, align), index =>
                {
                    align = alignValues[index];
                    render();
                });

                ((Button)root.FindName("btnTextFill")).Click += delegate
                {
                    if (lastBody == null)
                    {
                        return;
                    }

                    var picked = FillDialog(api, textFill, Px.From(lastBody.ToBitmap(), 700), store);
                    if (picked != null)
                    {
                        textFill = picked;
                        render();
                    }
                };
                ((Button)root.FindName("btnOutlineColor")).Click += delegate
                {
                    var picked = ColorDialog(api, lineColor);
                    if (picked != null)
                    {
                        lineColor = picked.Value;
                        render();
                    }
                };
                var start = Str(saved, "font");
                if (start == null || !names.Contains(start))
                {
                    start = names.Contains("Arial Black") ? "Arial Black" : names.Contains("Arial") ? "Arial" : names.FirstOrDefault();
                }

                fonts.SelectedItem = start;
                render();
            });
            if (content == null || made == null)
            {
                return null;
            }

            var textKeep = new Dictionary<string, string>
            {
                { "font", chosenFont ?? string.Empty },
                { "style", chosenStyle ?? string.Empty },
                { "spacing", ((Slider)content.FindName("sldSpacing")).Value.ToString(Inv) },
                { "width", ((Slider)content.FindName("sldOutline")).Value.ToString(Inv) },
                { "outline", Hex(lineColor) },
                { "sizes", string.Join(",", lineSizes.Select(v => v.ToString(Inv))) },
                { "align", ((int)align).ToString(Inv) }
            };
            textFill.Save(textKeep, "tf.");
            store.Set("text", textKeep);
            return made;
        }

        private static string FillXaml()
        {
            return @"
<Grid xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Grid.ColumnDefinitions><ColumnDefinition Width=""400""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
    <ScrollViewer VerticalScrollBarVisibility=""Auto"">
    <StackPanel Margin=""0,0,10,0"">
        " + Dlg.TileOpen + @"><StackPanel>
        " + ComboRow("Kind", "Fill", LogoFill.Kinds) + @"
        <StackPanel x:Name=""pnlColors"">
            <DockPanel Margin=""0,3,0,3""><TextBlock " + Fg + @" Text=""Colors"" Width=""100"" VerticalAlignment=""Center"" ToolTip=""Click a color to change it""/><WrapPanel x:Name=""wrpColors""/></DockPanel>
            <StackPanel x:Name=""pnlAddRemove"" Orientation=""Horizontal"" Margin=""100,2,0,4"">
                <Button x:Name=""btnAddColor"" Content=""+ Add Color"" Padding=""10,3"" Margin=""0,0,6,0""/>
                <Button x:Name=""btnRemoveColor"" Content=""Remove Last"" Padding=""10,3""/>
            </StackPanel>
        </StackPanel>
        <StackPanel x:Name=""pnlDirection"">" + SliderRow("Direction", "Direction", 0, 360, 90) + @"</StackPanel>
        <StackPanel x:Name=""pnlPattern"">" + ComboRow("Pattern", "Pattern", LogoFill.Patterns) + @"</StackPanel>
        <StackPanel x:Name=""pnlPicture"">
            <DockPanel Margin=""0,3,0,3""><TextBlock " + Fg + @" Text=""Saved"" Width=""100"" VerticalAlignment=""Center""/><ComboBox x:Name=""cmbSaved""/></DockPanel>
            <UniformGrid Columns=""3"" Margin=""0,4,0,0"">
                <Button x:Name=""btnPicFile"" Content=""File..."" Padding=""4,3"" Margin=""0,0,3,0""/>
                <Button x:Name=""btnSavePattern"" Content=""Save Pattern..."" Padding=""4,3"" Margin=""3,0,3,0""/>
                <Button x:Name=""btnDeletePattern"" Content=""Delete"" Padding=""4,3"" Margin=""3,0,0,0""/>
            </UniformGrid>
            <TextBlock Foreground=""@MUTED@"" x:Name=""txtPicture"" TextWrapping=""Wrap"" FontSize=""12"" Margin=""0,4,0,0""/>
            <CheckBox x:Name=""chkTint"" Content=""Recolor Picture"" Margin=""0,8,0,0""/>
            <TextBlock Foreground=""@MUTED@"" x:Name=""txtTint"" Text=""The first color for its light parts, the second for its dark parts."" TextWrapping=""Wrap"" FontSize=""12"" Margin=""0,4,0,4""/>
        </StackPanel>
        <StackPanel x:Name=""pnlLayout"">
            " + SliderRow("Size", "Size", 2, 50, 10) + SliderRow("Angle", "Angle", 0, 360, 0) + SliderRow("OffsetX", "Offset Across", 0, 100, 0) + SliderRow("OffsetY", "Offset Down", 0, 100, 0) + @"
        </StackPanel>
        </StackPanel></Border>
        " + Dlg.TileOpen + @" Margin=""0,14,0,0""><StackPanel>
        <WrapPanel Margin=""0,0,0,4""><TextBlock " + Fg + @" Text=""Bevel"" FontWeight=""Bold"" Margin=""0,0,8,0""/><TextBlock Foreground=""@MUTED@"" Text=""Light from the top left"" FontSize=""12"" VerticalAlignment=""Bottom""/></WrapPanel>
        " + SliderRow("Bevel", "Amount", 0, 1, 0) + SliderRow("Soft", "Softness", 1, 20, 4) + @"
        </StackPanel></Border>
    </StackPanel>
    </ScrollViewer>
    " + Dlg.TileOpen + @" Grid.Column=""1"" Margin=""4,0,0,0"">
        <Border Background=""#4A5F75"" CornerRadius=""8"" Padding=""12"">
            <Image x:Name=""imgFill"" Stretch=""Uniform""/>
        </Border>
    </Border>
</Grid>";
        }

        /// <summary>Like Dlg.FromXaml, but the window can be stretched and keeps its size (under "key").</summary>
        private static FrameworkElement SizedDialog(IPlayniteAPI api, string title, string subtitle, string xaml, string okText, Store store, string key, double width, double height, Action<FrameworkElement> setup)
        {
            var content = (FrameworkElement)XamlReader.Parse(Tk.Fill(xaml));
            var ok = new Button { Content = okText, Tag = Look.Primary };
            ok.Click += delegate { Window.GetWindow(ok).DialogResult = true; };
            var window = Dlg.Shell(api, title, subtitle, content, null, ok, new Button { Content = "Cancel", IsCancel = true });
            window.SizeToContent = SizeToContent.Manual;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "dialog-" + key);
            var screen = SystemParameters.WorkArea;
            var sizes = store.Get("window");
            window.MinWidth = Math.Min(760, screen.Width);
            window.MinHeight = Math.Min(520, screen.Height);
            window.Width = Math.Max(window.MinWidth, Math.Min(screen.Width, Num(sizes, key + "W", width)));
            window.Height = Math.Max(window.MinHeight, Math.Min(screen.Height, Num(sizes, key + "H", height)));
            window.Closing += delegate
            {
                if (window.WindowState != WindowState.Normal)
                {
                    return;
                }

                var keep = store.Get("window") ?? new Dictionary<string, string>();
                keep[key + "W"] = Math.Round(double.IsNaN(window.Width) ? window.ActualWidth : window.Width, 1).ToString(Inv);
                keep[key + "H"] = Math.Round(double.IsNaN(window.Height) ? window.ActualHeight : window.Height, 1).ToString(Inv);
                store.Set("window", keep);
            };
            if (setup != null)
            {
                setup(content);
            }

            return window.ShowDialog() == true ? content : null;
        }

        /// <summary>Asks how to fill a logo, showing it on "sample"; null if cancelled. Saved pattern pictures live in the data folder.</summary>
        private static LogoFill FillDialog(IPlayniteAPI api, LogoFill start, Px sample, Store store)
        {
            var fill = start.Copy();
            if (fill.Colors.Count < 2)
            {
                fill.Colors.Add(Colors.Black);
            }

            var patternFolder = System.IO.Path.Combine(store.Folder, "Patterns");
            var content = SizedDialog(api, "Logo Fill", "Sizes follow the logo's height, so it looks the same at any size. Click a color to change it.", FillXaml(), "Use This Fill", store, "fill", 1000, 660, root =>
            {
                Func<string, object> get = root.FindName;
                var kind = (ComboBox)get("cmbKind");
                var pattern = (ComboBox)get("cmbPattern");
                var saved = (ComboBox)get("cmbSaved");
                var size = (Slider)get("sldSize");
                var angle = (Slider)get("sldAngle");
                var offsetX = (Slider)get("sldOffsetX");
                var offsetY = (Slider)get("sldOffsetY");
                var direction = (Slider)get("sldDirection");
                var bevel = (Slider)get("sldBevel");
                var soft = (Slider)get("sldSoft");
                var image = (Image)get("imgFill");
                var pictureText = (TextBlock)get("txtPicture");
                var wrap = (WrapPanel)get("wrpColors");
                var loading = true;
                Action show = null;
                Action fillChips = () =>
                {
                    wrap.Children.Clear();
                    var count = fill.Kind == 2 ? fill.Colors.Count : fill.Kind == 4 || fill.Kind == 5 ? 2 : 1;
                    for (var i = 0; i < count; i++)
                    {
                        var index = i;
                        var chip = new Button { Width = 34, Height = 22, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(0), Background = new SolidColorBrush(fill.Colors[index]) };
                        chip.Click += delegate
                        {
                            var picked = ColorDialog(api, fill.Colors[index]);
                            if (picked != null)
                            {
                                fill.Colors[index] = picked.Value;
                                show();
                            }
                        };
                        wrap.Children.Add(chip);
                    }

                    ((UIElement)get("pnlAddRemove")).Visibility = fill.Kind == 2 ? Visibility.Visible : Visibility.Collapsed;
                    ((Button)get("btnAddColor")).IsEnabled = fill.Colors.Count < 5;
                    ((Button)get("btnRemoveColor")).IsEnabled = fill.Colors.Count > 2;
                };
                Action listSaved = () =>
                {
                    saved.Items.Clear();
                    foreach (var key in store.Data.Keys.Where(k => k.StartsWith("pattern:")).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                    {
                        saved.Items.Add(key.Substring(8));
                    }

                    var current = store.Data.Where(p => p.Key.StartsWith("pattern:") && string.Equals(Str(p.Value, "file"), fill.Picture, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key.Substring(8)).FirstOrDefault();
                    saved.SelectedItem = current;
                };
                show = () =>
                {
                    if (loading)
                    {
                        return;
                    }

                    fill.Kind = kind.SelectedIndex;
                    fill.Pattern = pattern.SelectedIndex;
                    fill.Size = size.Value;
                    fill.Angle = angle.Value;
                    fill.OffsetX = offsetX.Value;
                    fill.OffsetY = offsetY.Value;
                    fill.Direction = direction.Value;
                    fill.Bevel = bevel.Value;
                    fill.Softness = soft.Value;
                    var k = fill.Kind;
                    fill.Tint = ((CheckBox)get("chkTint")).IsChecked == true;
                    ((UIElement)get("txtTint")).Visibility = k == 5 && !fill.Tint ? Visibility.Visible : Visibility.Collapsed;
                    ((UIElement)get("pnlColors")).Visibility = (k >= 1 && k <= 4) || (k == 5 && fill.Tint) ? Visibility.Visible : Visibility.Collapsed;
                    ((UIElement)get("pnlDirection")).Visibility = k == 2 || k == 3 ? Visibility.Visible : Visibility.Collapsed;
                    ((UIElement)get("pnlPattern")).Visibility = k == 4 ? Visibility.Visible : Visibility.Collapsed;
                    ((UIElement)get("pnlPicture")).Visibility = k == 5 ? Visibility.Visible : Visibility.Collapsed;
                    ((UIElement)get("pnlLayout")).Visibility = k == 4 || k == 5 ? Visibility.Visible : Visibility.Collapsed;
                    ((Button)get("btnSavePattern")).IsEnabled = !string.IsNullOrEmpty(fill.Picture);
                    ((Button)get("btnDeletePattern")).IsEnabled = saved.SelectedItem != null;
                    pictureText.Text = string.IsNullOrEmpty(fill.Picture) ? "Choose a picture with File... or pick a saved pattern." : "Using " + System.IO.Path.GetFileName(fill.Picture);
                    fillChips();
                    ((TextBlock)get("txtSize")).Text = Math.Round(size.Value) + "%";
                    ((TextBlock)get("txtAngle")).Text = Math.Round(angle.Value) + "\u00B0";
                    ((TextBlock)get("txtDirection")).Text = Math.Round(direction.Value) + "\u00B0";
                    ((TextBlock)get("txtOffsetX")).Text = Math.Round(offsetX.Value) + "%";
                    ((TextBlock)get("txtOffsetY")).Text = Math.Round(offsetY.Value) + "%";
                    ((TextBlock)get("txtBevel")).Text = Math.Round(bevel.Value * 100) + "%";
                    ((TextBlock)get("txtSoft")).Text = Math.Round(soft.Value).ToString(Inv);
                    try
                    {
                        image.Source = fill.Apply(sample).ToBitmap();
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Fill preview failed: " + ex.Message);
                    }
                };
                Action sizeRange = () =>
                {
                    // patterns: one step is 2-50% of the logo's height; pictures: one tile is 10-300%
                    var picture = kind.SelectedIndex == 5;
                    var keep = size.Value;
                    size.Minimum = picture ? 10 : 2;
                    size.Maximum = picture ? 300 : 50;
                    size.Value = Math.Max(size.Minimum, Math.Min(size.Maximum, keep));
                };

                kind.SelectedIndex = fill.Kind;
                pattern.SelectedIndex = Math.Max(0, Math.Min(LogoFill.Patterns.Length - 1, fill.Pattern));
                sizeRange();
                size.Value = fill.Size;
                angle.Value = fill.Angle;
                offsetX.Value = fill.OffsetX;
                offsetY.Value = fill.OffsetY;
                direction.Value = fill.Direction;
                bevel.Value = fill.Bevel;
                soft.Value = fill.Softness;
                ((CheckBox)get("chkTint")).IsChecked = fill.Tint;
                listSaved();
                loading = false;

                kind.SelectionChanged += delegate
                {
                    var wasPicture = fill.Kind == 5;
                    sizeRange();
                    if (kind.SelectedIndex == 5 && !wasPicture)
                    {
                        size.Value = 100;
                    }
                    else if (kind.SelectedIndex == 4 && wasPicture)
                    {
                        size.Value = 10;
                    }

                    show();
                };
                pattern.SelectionChanged += delegate { show(); };
                ((CheckBox)get("chkTint")).Checked += delegate { show(); };
                ((CheckBox)get("chkTint")).Unchecked += delegate { show(); };
                foreach (var slider in new[] { size, angle, offsetX, offsetY, direction, bevel, soft })
                {
                    slider.ValueChanged += delegate { show(); };
                }

                ((Button)get("btnAddColor")).Click += delegate
                {
                    fill.Colors.Add(fill.Colors[fill.Colors.Count - 1]);
                    show();
                };
                ((Button)get("btnRemoveColor")).Click += delegate
                {
                    fill.Colors.RemoveAt(fill.Colors.Count - 1);
                    show();
                };
                ((Button)get("btnPicFile")).Click += delegate
                {
                    var chosen = api.Dialogs.SelectFile("Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif");
                    if (!string.IsNullOrEmpty(chosen))
                    {
                        fill.Picture = chosen;
                        saved.SelectedItem = null;
                        show();
                    }
                };
                saved.SelectionChanged += delegate
                {
                    var name = saved.SelectedItem as string;
                    var entry = name == null ? null : store.Get("pattern:" + name);
                    if (loading || entry == null)
                    {
                        show();
                        return;
                    }

                    loading = true;
                    fill.Picture = Str(entry, "file");
                    size.Value = Num(entry, "size", 100);
                    angle.Value = Num(entry, "angle", 0);
                    offsetX.Value = Num(entry, "ox", 0);
                    offsetY.Value = Num(entry, "oy", 0);
                    loading = false;
                    show();
                };
                ((Button)get("btnSavePattern")).Click += delegate
                {
                    var answer = Dlg.Input(api, "Name This Pattern", "Keeps a copy of the picture with its size, angle and offset.",
                        saved.SelectedItem as string ?? System.IO.Path.GetFileNameWithoutExtension(fill.Picture));
                    if (string.IsNullOrWhiteSpace(answer))
                    {
                        return;
                    }

                    var name = answer.Trim();
                    var safe = string.Concat(name.Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                    try
                    {
                        Directory.CreateDirectory(patternFolder);
                        var target = System.IO.Path.Combine(patternFolder, safe + System.IO.Path.GetExtension(fill.Picture));
                        if (!string.Equals(System.IO.Path.GetFullPath(target), System.IO.Path.GetFullPath(fill.Picture), StringComparison.OrdinalIgnoreCase))
                        {
                            File.Copy(fill.Picture, target, true);
                        }

                        fill.Picture = target;
                        store.Set("pattern:" + name, new Dictionary<string, string>
                        {
                            { "file", target },
                            { "size", size.Value.ToString(Inv) },
                            { "angle", angle.Value.ToString(Inv) },
                            { "ox", offsetX.Value.ToString(Inv) },
                            { "oy", offsetY.Value.ToString(Inv) }
                        });
                    }
                    catch (Exception ex)
                    {
                        Dlg.Say(api, "Couldn't Save the Pattern", ex.Message);
                        return;
                    }

                    loading = true;
                    listSaved();
                    loading = false;
                    show();
                };
                ((Button)get("btnDeletePattern")).Click += delegate
                {
                    var name = saved.SelectedItem as string;
                    if (name == null || Dlg.Ask(api, "Delete This Pattern?", "\"" + name + "\" is removed from the list. Pictures you already made stay as they are.", "Delete", "Cancel") != 0)
                    {
                        return;
                    }

                    var file = Str(store.Get("pattern:" + name), "file");
                    store.Set("pattern:" + name, null);
                    try
                    {
                        // only the Toolkit's own copy is deleted, never a picture elsewhere
                        if (file != null && File.Exists(file) && System.IO.Path.GetFullPath(file).StartsWith(System.IO.Path.GetFullPath(patternFolder), StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(file);
                        }
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Couldn't delete pattern file: " + ex.Message);
                    }

                    if (string.Equals(file, fill.Picture, StringComparison.OrdinalIgnoreCase))
                    {
                        fill.Picture = null;
                    }

                    loading = true;
                    listSaved();
                    loading = false;
                    show();
                };
                show();
            });
            return content == null ? null : fill;
        }

        /// <summary>Asks for a color with the Toolkit's color picker; null if cancelled.</summary>
        private static Color? ColorDialog(IPlayniteAPI api, Color start)
        {
            return ColorPicker.Show(api, start);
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

        /// <summary>Steam's logo spot ("BottomLeft", "UpperCenter" ...) as a place in the 3 x 3 grid, or -1.</summary>
        private static int SpotIndex(string place)
        {
            if (string.IsNullOrEmpty(place))
            {
                return -1;
            }

            var p = place.ToLowerInvariant();
            var row = p.StartsWith("upper") || p.StartsWith("top") ? 0 : p.StartsWith("bottom") || p.StartsWith("lower") ? 2 : 1;
            var col = p.EndsWith("left") ? 0 : p.EndsWith("right") ? 2 : 1;
            return row * 3 + col;
        }

        private static readonly string[] SpotNames = { "Top Left", "Top Center", "Top Right", "Middle Left", "Center", "Middle Right", "Bottom Left", "Bottom Center", "Bottom Right" };

        /// <summary>Where Steam puts this app's logo, as a place in the 3 x 3 grid; the middle if unknown.</summary>
        public static int SteamSpot(string appId)
        {
            if (string.IsNullOrEmpty(appId))
            {
                return 4;
            }

            try
            {
                using (var web = new System.Net.WebClient())
                {
                    web.Encoding = System.Text.Encoding.UTF8;
                    var json = JToken.Parse(web.DownloadString("https://api.steamcmd.net/v1/info/" + appId));
                    var index = SpotIndex(ImageParsing.SteamLogoPlace(json, appId));
                    return index < 0 ? 4 : index;
                }
            }
            catch (Exception ex)
            {
                Util.Log("Steam logo spot lookup failed for app " + appId + ": " + ex.Message);
                return 4;
            }
        }

        /// <summary>The finished picture saved into "folder", or null if cancelled.</summary>
        public static string Build(IPlayniteAPI api, ImageSources sources, Game game, BitmapSource currentBackground, string folder, bool cover, BuilderStart begin = null)
        {
            var silent = begin != null && begin.Silent;
            var view = Create(api, sources, game, currentBackground, null, folder, cover, begin);
            if (silent)
            {
                return view.Missing() == null ? view.Save() : null;
            }

            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            window.Title = (cover ? "Build a Cover for " : "Build a Header for ") + game.Name;
            var ok = new Button { Content = cover ? "Use This Cover" : "Use This Header", Tag = Look.Primary, Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(0, 0, 10, 0), IsEnabled = view.HasAny() };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(15, 5, 15, 5) };
            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            foot.Children.Add(ok);
            foot.Children.Add(cancel);
            view.Presets.HorizontalAlignment = HorizontalAlignment.Right;
            view.Presets.Margin = new Thickness(0, 0, 0, 14);
            var content = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(view.Presets, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            content.Children.Add(view.Presets);
            content.Children.Add(foot);
            content.Children.Add(view.Root);
            Dlg.Dress(content);
            window.Content = content;
            window.SizeToContent = SizeToContent.Manual;
            window.ResizeMode = ResizeMode.CanResize;
            var screen = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(1080, screen.Width - 40);
            window.MinHeight = Math.Min(600, screen.Height - 40);
            window.Width = Math.Min(screen.Width - 40, 1240);
            window.Height = Math.Min(screen.Height - 40, 780);
            WindowSize.Keep(window, "builder-" + (cover ? "cover" : "header") + "-8");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.Loaded += delegate { view.Activate(); };
            window.Closed += delegate { view.Close(); };
            view.Changed = () => ok.IsEnabled = view.HasAny();
            ImageInput.AllowPaste(content, System.IO.Path.Combine(folder, "Pasted"), view.Take, text => Dlg.Say(api, "Couldn't Use That", text));

            string made = null;
            ok.Click += delegate
            {
                var missing = view.Missing();
                if (missing != null && !AskMissing(api, missing))
                {
                    return;
                }

                made = view.Save();
                view.Remember();
                window.DialogResult = true;
            };
            return window.ShowDialog() == true ? made : null;
        }

        /// <summary>One picture is enough, but say what's missing first. True to go on.</summary>
        public static bool AskMissing(IPlayniteAPI api, string missing)
        {
            return Dlg.Ask(api, "No " + missing + " Selected",
                "This image does not have a " + missing + " selected.\nAre you sure you wish to create the image?",
                "Cancel", "Create Image") == 1;
        }

        /// <summary>The builder without a window. "current" is the picture the game has now, to compare with.</summary>
        public static BuilderView Create(IPlayniteAPI api, ImageSources sources, Game game, BitmapSource currentBackground, BitmapSource current, string folder, bool cover, BuilderStart begin)
        {
            var silent = begin != null && begin.Silent;
            var view = new BuilderView();
            var outW = cover ? 600.0 : 920.0;
            var outH = cover ? 900.0 : 430.0;
            var kindKey = cover ? "cover" : "header";
            var store = new Store(sources.Folder);
            var shown = 0.5; // the preview's scale; follows the space the window gives it
            var parts = (Grid)XamlReader.Parse(Tk.Fill(MainXaml()));
            Func<string, object> find = parts.FindName;

            var canvas = (Canvas)find("cnv");
            Func<BitmapSource> takeShot = () =>
            {
                // the preview as a picture (without the dashed guide), for picking colors from it;
                // drawn at the finished size, so it stays sharp when shown large
                var w = (int)outW;
                var h = (int)outH;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(new VisualBrush(canvas) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, Math.Max(1, canvas.ActualWidth), Math.Max(1, canvas.ActualHeight)) }, null, new Rect(0, 0, w, h));
                }

                var shot = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                shot.Render(visual);
                shot.Freeze();
                return shot;
            };
            var guideCanvas = (Canvas)find("cnvGuide");
            var preview = (Border)find("brdPreview");
            var host = (Grid)find("grdHost");
            RenderOptions.SetBitmapScalingMode(canvas, BitmapScalingMode.HighQuality);
            // the header or cover at the size Playnite shows it
            var realSize = EditorParts.RealSize(cover ? ImageKind.Cover : ImageKind.Icon);
            var real = new Border
            {
                CornerRadius = new CornerRadius(cover ? 0 : 19.5 * realSize.Width / 460),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(2 * realSize.Width / (cover ? 600 : 460))
            };
            var realBrush = new VisualBrush(canvas) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute };
            real.Background = realBrush;
            RenderOptions.SetBitmapScalingMode(real, BitmapScalingMode.HighQuality);

            var logoSize = (Slider)find("sldLogo");
            var buffer = (Slider)find("sldBuffer");
            var trim = (CheckBox)find("chkTrim");
            var sticker = (CheckBox)find("chkSticker");
            var stickerSize = (Slider)find("sldSticker");
            var zoom = (Slider)find("sldZoom");
            var sideFade = (Slider)find("sldSide");
            var vignette = (Slider)find("sldVignette");
            var topFade = (Slider)find("sldTop");
            var bottomFade = (Slider)find("sldBottom");
            var darken = (Slider)find("sldDark");
            var darkShape = (ComboBox)find("cmbDark");
            var darkSize = (Slider)find("sldDarkSize");
            var edge = (ComboBox)find("cmbEdge");
            var edgeStrength = (Slider)find("sldEdge");
            var readout = (TextBlock)find("txtRead");
            logoSize.Value = cover ? 0.75 : 0.6;
            buffer.Value = cover ? 0.08 : 0.04;

            BitmapSource back = currentBackground;
            BitmapSource logoSource = null; // the logo as chosen
            Px logoPx = null; // trimmed, recolored and at most 1000 pixels: what the effects work on
            BitmapSource logo = null; // what is drawn: logoPx, with the sticker if on
            var logoPad = 0; // sticker pixels around logoPx in "logo"
            float[] dist = null;
            var distPad = 0;
            string stickerKey = null;
            var colorMode = 0; // 0 original, 1 white, 2 black, 3 the fill below
            LogoFill logoFill = null;
            Px basePx = null; // the trimmed logo before any recoloring, for the fill window's preview
            var anchor = 4; // 0-8 in the 3 x 3 grid, -1 when dragged somewhere else
            var stickerColor = Colors.White;
            Samples backSamples = null;
            Samples logoSamples = null;
            Px backColors = null;
            BitmapSource backColorsFor = null;
            var lightLogo = true; // a light logo gets a dark patch and edge, a dark one a light patch and edge
            var quiet = false; // true while settings are put in all at once
            var backCenter = new Point(outW / 2, outH / 2);
            var logoCenter = new Point(outW / 2, outH / 2);
            Color? edgeColor = null; // null = black for a shadow; black or white, to suit the logo, for an outline or glow
            Color? darkColor = null; // null = black behind a light logo, white behind a dark one
            Color? fillColor = null; // null = taken from the background's edges

            // the user's extra pictures: the order from front to back, with the logo among them
            var logoLayer = new ExtraPicture();
            var order = new List<ExtraPicture> { logoLayer };
            ExtraPicture grabbed = null; // null = the logo has the handles
            var syncing = false; // true while the sliders are set to the grabbed picture
            Func<ExtraPicture, Rect> extraRect = x =>
            {
                var s = Math.Min(outW / x.Base.W, outH / x.Base.H) * x.Size;
                return new Rect(x.Center.X - x.Base.W * s / 2, x.Center.Y - x.Base.H * s / 2, x.Base.W * s, x.Base.H * s);
            };
            // the upright space a turned picture takes up
            Func<ExtraPicture, Size> extraBox = x =>
            {
                var r = extraRect(x);
                var cos = Math.Abs(Math.Cos(x.Angle * Math.PI / 180));
                var sin = Math.Abs(Math.Sin(x.Angle * Math.PI / 180));
                return new Size(r.Width * cos + r.Height * sin, r.Width * sin + r.Height * cos);
            };
            // a corner (0-3 as the handles) of a turned picture
            Func<ExtraPicture, int, Point> extraCorner = (x, which) =>
            {
                var r = extraRect(x);
                var turn = new Matrix();
                turn.Rotate(x.Angle);
                return x.Center + turn.Transform(new Vector(which % 2 == 1 ? r.Width / 2 : -r.Width / 2, which >= 2 ? r.Height / 2 : -r.Height / 2));
            };

            // where each picture sits, in the full-size picture
            Func<Rect> backRect = () =>
            {
                var scale = Math.Max(outW / back.PixelWidth, outH / back.PixelHeight) * zoom.Value;
                var w = back.PixelWidth * scale;
                var h = back.PixelHeight * scale;
                // a bigger background always covers the whole picture; a smaller one stays inside it
                backCenter.X = Math.Max(Math.Min(w / 2, outW - w / 2), Math.Min(Math.Max(w / 2, outW - w / 2), backCenter.X));
                backCenter.Y = Math.Max(Math.Min(h / 2, outH - h / 2), Math.Min(Math.Max(h / 2, outH - h / 2), backCenter.Y));
                return new Rect(backCenter.X - w / 2, backCenter.Y - h / 2, w, h);
            };
            Func<double> logoScale = () => Math.Min(outW / logoPx.W, outH / logoPx.H) * logoSize.Value; // size 1 = as big as fits
            Func<Rect> logoRect = () =>
            {
                var s = logoScale();
                var w = logoPx.W * s;
                var h = logoPx.H * s;
                var pad = logoPad * s;
                return new Rect(logoCenter.X - w / 2 - pad, logoCenter.Y - h / 2 - pad, w + 2 * pad, h + 2 * pad);
            };
            // the soft patch behind the logo: an oval a little bigger than the logo
            Func<Rect> patchRect = () =>
            {
                var r = logoRect();
                var rx = r.Width / 2 * 1.25 + 25;
                var ry = r.Height / 2 * 1.5 + 25;
                return new Rect(r.X + r.Width / 2 - rx, r.Y + r.Height / 2 - ry, rx * 2, ry * 2);
            };
            Func<Rect> visible = () => back == null ? Rect.Empty : Rect.Intersect(backRect(), new Rect(0, 0, outW, outH));

            // the fill color from the background's edges, leaning to the faded ones
            Func<Color> autoFill = () =>
            {
                if (back == null)
                {
                    return Color.FromRgb(0x20, 0x20, 0x20);
                }

                if (backColors == null || backColorsFor != back)
                {
                    backColors = Px.From(back, 160);
                    backColorsFor = back;
                }

                var br = backRect();
                var reg = visible();
                if (reg.IsEmpty)
                {
                    return Colors.Black;
                }

                double wl = sideFade.Value, wr = sideFade.Value, wt = topFade.Value, wb = bottomFade.Value;
                wl += vignette.Value;
                wr += vignette.Value;
                wt += vignette.Value;
                wb += vignette.Value;
                if (wl + wr + wt + wb < 0.001)
                {
                    wl = wr = wt = wb = 1;
                }

                double sr = 0, sg = 0, sb = 0, n = 0;
                Action<double, double, double> add = (x, y, weight) =>
                {
                    if (weight <= 0)
                    {
                        return;
                    }

                    var ix = Math.Max(0, Math.Min(backColors.W - 1, (int)((x - br.X) / br.Width * backColors.W)));
                    var iy = Math.Max(0, Math.Min(backColors.H - 1, (int)((y - br.Y) / br.Height * backColors.H)));
                    var at = (iy * backColors.W + ix) * 4;
                    sb += backColors.D[at] * weight;
                    sg += backColors.D[at + 1] * weight;
                    sr += backColors.D[at + 2] * weight;
                    n += weight;
                };
                foreach (var inset in new[] { 0.01, 0.04 })
                {
                    var ix0 = reg.Width * inset;
                    var iy0 = reg.Height * inset;
                    for (var step = 0; step <= 40; step++)
                    {
                        var t = step / 40.0;
                        var x = reg.Left + t * reg.Width;
                        var y = reg.Top + t * reg.Height;
                        add(x, reg.Top + iy0, wt);
                        add(x, reg.Bottom - iy0, wb);
                        add(reg.Left + ix0, y, wl);
                        add(reg.Right - ix0, y, wr);
                    }
                }

                return n <= 0 ? Colors.Black : Color.FromRgb((byte)(sr / n), (byte)(sg / n), (byte)(sb / n));
            };
            Func<Color> currentFill = () => fillColor ?? autoFill();

            // the logo to work on: trimmed and recolored as asked
            Action rebuildBase = () =>
            {
                foreach (var extra in order.Where(o => o.Match))
                {
                    extra.Picture = null; // the logo's color may have changed
                }

                logo = null;
                dist = null;
                stickerKey = null;
                if (logoSource == null)
                {
                    logoPx = null;
                    return;
                }

                var p = Px.From(logoSource, 1000);
                if (trim.IsChecked == true)
                {
                    p = Trim(p);
                }

                basePx = p;
                logoPx = colorMode == 3 && logoFill != null ? logoFill.Apply(p) : Recolor(p, Math.Min(2, colorMode));
            };
            // the logo that is drawn: with the sticker backing when that is on (its thickness is in finished-picture pixels)
            Action updateLogo = () =>
            {
                if (logoPx == null)
                {
                    logo = null;
                    logoPad = 0;
                    return;
                }

                var on = sticker.IsChecked == true;
                var thick = stickerSize.Value / logoScale();
                var key = on ? Math.Round(thick * 4).ToString(Inv) + "|" + Hex(stickerColor) : "off";
                if (logo != null && key == stickerKey)
                {
                    return;
                }

                stickerKey = key;
                if (!on)
                {
                    logo = logoPx.ToBitmap();
                    logoPad = 0;
                    return;
                }

                var need = (int)Math.Ceiling(thick) + 2;
                if (dist == null || distPad < need)
                {
                    distPad = need + 16;
                    dist = Distances(logoPx, distPad);
                }

                logo = Sticker(logoPx, dist, distPad, need, thick, stickerColor);
                logoPad = need;
            };
            // moves the logo to its grid spot, kept the edge buffer away from the sides
            Action applyAnchor = () =>
            {
                if (anchor < 0 || logoPx == null)
                {
                    return;
                }

                var r = logoRect();
                var gap = buffer.Value * Math.Min(outW, outH);
                var col = anchor % 3;
                var row = anchor / 3;
                var x = col == 0 ? gap + r.Width / 2 : col == 2 ? outW - gap - r.Width / 2 : outW / 2;
                var y = row == 0 ? gap + r.Height / 2 : row == 2 ? outH - gap - r.Height / 2 : outH / 2;
                logoCenter = new Point(x, y);
            };

            // the weakest parts of the logo against what is behind it, with this much darkening (or lightening)
            Func<double, Reading> measure = amountTried =>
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
                var fillLight = Light(currentFill());
                var shade = darkColor ?? (reading.LightLogo ? Colors.Black : Colors.White);
                var ls = Light(shade);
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
                        if (px < 0 || py < 0 || px > outW || py > outH)
                        {
                            continue;
                        }

                        double lb;
                        if (br.Contains(px, py))
                        {
                            var u = Math.Max(0, Math.Min(0.9999, (px - br.X) / br.Width));
                            var v = Math.Max(0, Math.Min(0.9999, (py - br.Y) / br.Height));
                            lb = backSamples.Light[(int)(v * backSamples.Height) * backSamples.Width + (int)(u * backSamples.Width)];
                        }
                        else
                        {
                            lb = fillLight;
                        }

                        var dx = (px - centerX) / (pr.Width / 2);
                        var dy = (py - centerY) / (pr.Height / 2);
                        var radius = Math.Sqrt(dx * dx + dy * dy);
                        var fade = radius <= 0.55 ? 1.0 : (radius >= 1 ? 0.0 : 1 - (radius - 0.55) / 0.45);
                        // the logo-shaped shadow is about as strong everywhere along the logo
                        var amount = darkShape.SelectedIndex == 1 ? 1 - Math.Pow(0.5, amountTried / 0.8 * 3) : amountTried * fade;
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
                    Fill = new Rectangle { Cursor = Cursors.SizeAll },
                    Back = new Image { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll },
                    Fades = new Rectangle[4],
                    Vignette = new Rectangle { IsHitTestVisible = false },
                    Patch = new Rectangle { IsHitTestVisible = false },
                    Halo = new Image[3],
                    Edge = new Image[3],
                    Logo = new Image { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll }
                };
                for (var i = 0; i < 4; i++)
                {
                    scene.Fades[i] = new Rectangle { IsHitTestVisible = false };
                }

                for (var i = 0; i < 3; i++)
                {
                    scene.Halo[i] = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
                    scene.Edge[i] = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
                    Panel.SetZIndex(scene.Halo[i], 1000);
                    Panel.SetZIndex(scene.Edge[i], 2000);
                }

                // extra pictures behind the logo lie between 500 and 1000, the ones in front above 3000
                Panel.SetZIndex(scene.Patch, 1000);
                Panel.SetZIndex(scene.Logo, 2001);
                return scene;
            };

            Action<FrameworkElement, Rect, double> put = (item, r, k) =>
            {
                item.Width = Math.Max(0, r.Width * k);
                item.Height = Math.Max(0, r.Height * k);
                Canvas.SetLeft(item, r.X * k);
                Canvas.SetTop(item, r.Y * k);
            };

            // a fade from the fill color at one side of "r" to clear: 0 left, 1 right, 2 top, 3 bottom
            Action<Rectangle, Rect, double, int, double, Color> fadeTo = (item, reg, k, side, amount, color) =>
            {
                if (amount < 0.001 || reg.IsEmpty)
                {
                    item.Visibility = Visibility.Collapsed;
                    return;
                }

                var across = side < 2 ? reg.Width : reg.Height;
                var reach = amount * 0.4 * across;
                var r = side == 0 ? new Rect(reg.Left, reg.Top, reach, reg.Height)
                    : side == 1 ? new Rect(reg.Right - reach, reg.Top, reach, reg.Height)
                    : side == 2 ? new Rect(reg.Left, reg.Top, reg.Width, reach)
                    : new Rect(reg.Left, reg.Bottom - reach, reg.Width, reach);
                var brush = new LinearGradientBrush
                {
                    StartPoint = side == 0 ? new Point(0, 0.5) : side == 1 ? new Point(1, 0.5) : side == 2 ? new Point(0.5, 0) : new Point(0.5, 1),
                    EndPoint = side == 0 ? new Point(1, 0.5) : side == 1 ? new Point(0, 0.5) : side == 2 ? new Point(0.5, 1) : new Point(0.5, 0)
                };
                foreach (var stop in new[] { new[] { 1.0, 0 }, new[] { 0.65, 0.35 }, new[] { 0.3, 0.65 }, new[] { 0.0, 1 } })
                {
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(stop[0] * 255), color.R, color.G, color.B), stop[1]));
                }

                item.Fill = brush;
                put(item, r, k);
                item.Visibility = Visibility.Visible;
            };

            Action<Image, BitmapSource, double> placeLogo = (image, source, k) =>
            {
                image.Source = source;
                if (source != null)
                {
                    put(image, logoRect(), k);
                }
            };

            // the logo's edge as an effect, with how many copies carry it (a part copy is drawn faded, so the edge grows smoothly)
            Func<double, double, Tuple<Effect, double>> edgeEffect = (k, direction) =>
            {
                var strength = edgeStrength.Value;
                var rim = edgeColor ?? (lightLogo ? Colors.Black : Colors.White);
                switch (edge.SelectedIndex)
                {
                    case 1:
                        return Tuple.Create((Effect)new DropShadowEffect { Color = edgeColor ?? Colors.Black, Direction = direction, ShadowDepth = (2 + 4 * strength) * k, BlurRadius = (4 + 14 * strength) * k, Opacity = 0.55 + 0.4 * strength }, 1 + strength);
                    case 2:
                        return Tuple.Create((Effect)new DropShadowEffect { Color = rim, ShadowDepth = 0, BlurRadius = (2 + 2 * strength) * k, Opacity = 1 }, 1 + strength * 2);
                    case 3:
                        return Tuple.Create((Effect)new DropShadowEffect { Color = rim, ShadowDepth = 0, BlurRadius = (8 + 20 * strength) * k, Opacity = 0.7 + 0.3 * strength }, 1 + strength);
                    default:
                        return Tuple.Create((Effect)null, 0.0);
                }
            };

            // the extra pictures at scale k, each in its place between front and back
            Action<Scene, double> layoutExtras = (scene, k) =>
            {
                foreach (var gone in scene.Extras.Keys.Where(x => !order.Contains(x)).ToList())
                {
                    foreach (var image in scene.Extras[gone])
                    {
                        scene.Target.Children.Remove(image);
                    }

                    scene.Extras.Remove(gone);
                }

                var logoAt = order.IndexOf(logoLayer);
                for (var n = 0; n < order.Count; n++)
                {
                    var x = order[n];
                    if (x == logoLayer)
                    {
                        continue;
                    }

                    if (x.Picture == null)
                    {
                        x.Shown = !x.Match ? x.Base : colorMode == 3 && logoFill != null ? logoFill.Apply(x.Base) : Recolor(x.Base, Math.Min(2, colorMode));
                        x.Picture = x.Shown.ToBitmap();
                    }

                    Image[] images;
                    if (!scene.Extras.TryGetValue(x, out images))
                    {
                        images = new Image[4];
                        for (var c = 0; c < 4; c++)
                        {
                            images[c] = new Image { Stretch = Stretch.Fill, IsHitTestVisible = c == 3, RenderTransformOrigin = new Point(0.5, 0.5) };
                            scene.Target.Children.Add(images[c]);
                        }

                        images[3].Cursor = Cursors.SizeAll;
                        scene.Extras[x] = images;
                        if (scene.Added != null)
                        {
                            scene.Added(images[3], x);
                        }
                    }

                    // the shadow is turned and mirrored along with the picture, so its direction is turned back
                    var way = x.Flip ? 270 - x.Angle : 270 + x.Angle;
                    var rim = x.Match ? edgeEffect(k, (way % 360 + 360) % 360) : Tuple.Create((Effect)null, 0.0);
                    var turn = new TransformGroup();
                    turn.Children.Add(new ScaleTransform(x.Flip ? -1 : 1, 1));
                    turn.Children.Add(new RotateTransform(x.Angle));
                    var level = n < logoAt ? 3000 + (logoAt - n) * 10 : 500 + (order.Count - n) * 10;
                    var place = extraRect(x);
                    for (var c = 0; c < 4; c++)
                    {
                        var on = c == 3 || (rim.Item1 != null && c < rim.Item2);
                        images[c].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                        Panel.SetZIndex(images[c], level + (c == 3 ? 1 : 0));
                        if (on)
                        {
                            images[c].Source = x.Picture;
                            put(images[c], place, k);
                            images[c].RenderTransform = turn;
                            images[c].Effect = c == 3 ? null : rim.Item1;
                            images[c].Opacity = x.Opacity * (c == 3 ? 1 : Math.Max(0, Math.Min(1, rim.Item2 - c)));
                        }
                    }
                }
            };

            // draws everything at scale k (the preview is smaller than the saved picture)
            Action<Scene, double> layout = (scene, k) =>
            {
                var fc = currentFill();
                scene.Fill.Fill = new SolidColorBrush(fc);
                put(scene.Fill, new Rect(0, 0, outW, outH), k);
                scene.Back.Source = back;
                var reg = visible();
                if (back != null)
                {
                    put(scene.Back, backRect(), k);
                }

                fadeTo(scene.Fades[0], reg, k, 0, sideFade.Value, fc);
                fadeTo(scene.Fades[1], reg, k, 1, sideFade.Value, fc);
                fadeTo(scene.Fades[2], reg, k, 2, topFade.Value, fc);
                fadeTo(scene.Fades[3], reg, k, 3, bottomFade.Value, fc);
                if (vignette.Value > 0.001 && !reg.IsEmpty)
                {
                    var v = vignette.Value;
                    var brush = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.71, RadiusY = 0.71 };
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, fc.R, fc.G, fc.B), 1 - 0.85 * v));
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(Math.Min(1, 0.35 + v) * 255), fc.R, fc.G, fc.B), 1));
                    scene.Vignette.Fill = brush;
                    put(scene.Vignette, reg, k);
                    scene.Vignette.Visibility = Visibility.Visible;
                }
                else
                {
                    scene.Vignette.Visibility = Visibility.Collapsed;
                }

                var haveLogo = logo != null;
                var around = edgeEffect(k, 270);
                var effect = around.Item1;
                var layers = around.Item2;
                layoutExtras(scene, k);

                for (var i = 0; i < scene.Edge.Length; i++)
                {
                    var on = haveLogo && effect != null && i < layers;
                    scene.Edge[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                    if (on)
                    {
                        placeLogo(scene.Edge[i], logo, k);
                        scene.Edge[i].Effect = effect;
                        scene.Edge[i].Opacity = Math.Max(0, Math.Min(1, layers - i));
                    }
                }

                scene.Logo.Visibility = haveLogo ? Visibility.Visible : Visibility.Collapsed;
                if (haveLogo)
                {
                    placeLogo(scene.Logo, logo, k);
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
                        placeLogo(scene.Halo[i], logo, k);
                        scene.Halo[i].Opacity = Math.Min(1, copies - i);
                        scene.Halo[i].Effect = new DropShadowEffect { Color = shadeColor, ShadowDepth = 0, BlurRadius = (6 + 60 * darkSize.Value) * k, Opacity = 1 };
                    }
                }

                if (!shaped && haveLogo && amount > 0.001)
                {
                    var solid = Color.FromArgb((byte)Math.Round(amount * 255), shadeColor.R, shadeColor.G, shadeColor.B);
                    var clear = Color.FromArgb(0, shadeColor.R, shadeColor.G, shadeColor.B);
                    var patchBrush = new RadialGradientBrush { GradientOrigin = new Point(0.5, 0.5), Center = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
                    patchBrush.GradientStops.Add(new GradientStop(solid, 0));
                    patchBrush.GradientStops.Add(new GradientStop(solid, 0.55));
                    patchBrush.GradientStops.Add(new GradientStop(clear, 1));
                    scene.Patch.Fill = patchBrush;
                    put(scene.Patch, patchRect(), k);
                    scene.Patch.Visibility = Visibility.Visible;
                }
                else
                {
                    scene.Patch.Visibility = Visibility.Collapsed;
                }
            };

            Action<Canvas, Scene> addTo = (target, scene) =>
            {
                scene.Target = target;
                target.Children.Add(scene.Fill);
                target.Children.Add(scene.Back);
                foreach (var f in scene.Fades)
                {
                    target.Children.Add(f);
                }

                target.Children.Add(scene.Vignette);
                target.Children.Add(scene.Patch);
                foreach (var copy in scene.Halo)
                {
                    target.Children.Add(copy);
                }

                foreach (var copy in scene.Edge)
                {
                    target.Children.Add(copy);
                }

                target.Children.Add(scene.Logo);
            };

            var shownScene = newScene();
            addTo(canvas, shownScene);
            var guide = new Rectangle { Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x47)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 } };
            guideCanvas.Children.Add(guide);

            // the outline and corner handles around the logo, and the lines that show it snapped to something
            var gripCanvas = (Canvas)find("cnvGrips");
            var outline = new Rectangle { Stroke = Tk.AccentBrush, StrokeThickness = 1.5, IsHitTestVisible = false };
            var snapX = new Rectangle { Fill = Tk.AccentBrush, Width = 1, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            var snapY = new Rectangle { Fill = Tk.AccentBrush, Height = 1, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            gripCanvas.Children.Add(snapX);
            gripCanvas.Children.Add(snapY);
            gripCanvas.Children.Add(outline);
            var grips = EditorParts.Grips(gripCanvas);

            // the dashed edge buffer line can be hidden; remembered for every header and cover
            var showGuide = (CheckBox)find("chkGuide");
            var guideKeep = store.Get("window");
            string guideValue;
            if (guideKeep != null && guideKeep.TryGetValue("guide", out guideValue) && guideValue == "0")
            {
                showGuide.IsChecked = false;
            }

            guideCanvas.Visibility = showGuide.IsChecked == true ? Visibility.Visible : Visibility.Hidden;
            showGuide.Click += delegate
            {
                guideCanvas.Visibility = showGuide.IsChecked == true ? Visibility.Visible : Visibility.Hidden;
                var keepGuide = store.Get("window") ?? new Dictionary<string, string>();
                keepGuide["guide"] = showGuide.IsChecked == true ? "1" : "0";
                store.Set("window", keepGuide);
            };

            // the 3 x 3 placement grid
            var placeButtons = new Button[9];
            var placePanel = (UniformGrid)find("pnlPlace");
            Action markPlace = () =>
            {
                for (var i = 0; i < 9; i++)
                {
                    placeButtons[i].Tag = i == anchor ? Look.Selected : null;
                }
            };
            var colorRow = Ui.Segmented(new[] { "Original", "White", "Black", "Fill..." }, 0, i => { });
            ((ContentControl)find("hostColor")).Content = colorRow;
            var colorButtons = EditorParts.Buttons(colorRow);
            var fillText = (TextBlock)find("txtFill");
            Action markColor = () =>
            {
                for (var i = 0; i < 4; i++)
                {
                    colorButtons[i].Tag = i == colorMode ? Look.Selected : null;
                }

                if (colorMode == 3 && logoFill != null)
                {
                    fillText.Text = "Fill: " + logoFill.Describe() + ". Click Fill... to change it.";
                }
            };

            var valueTexts = new List<Tuple<Slider, TextBlock, Func<double, string>>>();
            Func<double, string> percent = v => Math.Round(v * 100) + "%";
            foreach (var name in new[] { "Logo", "Buffer", "Zoom", "Side", "Vignette", "Top", "Bottom", "Dark", "DarkSize", "Edge" })
            {
                valueTexts.Add(Tuple.Create((Slider)find("sld" + name), (TextBlock)find("txt" + name), percent));
            }

            valueTexts.Add(Tuple.Create(stickerSize, (TextBlock)find("txtSticker"), (Func<double, string>)(v => Math.Round(v).ToString(Inv))));
            var extraSize = (Slider)find("sldExtraSize");
            var extraAngle = (Slider)find("sldExtraAngle");
            var extraClear = (Slider)find("sldExtraClear");
            valueTexts.Add(Tuple.Create(extraSize, (TextBlock)find("txtExtraSize"), percent));
            valueTexts.Add(Tuple.Create(extraAngle, (TextBlock)find("txtExtraAngle"), (Func<double, string>)(v => Math.Round(v).ToString(Inv))));
            valueTexts.Add(Tuple.Create(extraClear, (TextBlock)find("txtExtraClear"), percent));

            // puts an extra picture back on the lines it snapped to, after its size, its angle or the edge buffer changed
            Action<ExtraPicture> seatExtra = x =>
            {
                var gap = buffer.Value * Math.Min(outW, outH);
                var box = extraBox(x);
                x.Center = new Point(
                    x.Col < 0 ? x.Center.X : x.Col == 0 ? gap + box.Width / 2 : x.Col == 1 ? outW / 2 : outW - gap - box.Width / 2,
                    x.Row < 0 ? x.Center.Y : x.Row == 0 ? gap + box.Height / 2 : x.Row == 1 ? outH / 2 : outH - gap - box.Height / 2);
            };

            Action draw = () =>
            {
                if (quiet)
                {
                    return;
                }

                updateLogo();
                applyAnchor();
                foreach (var extra in order.Where(o => o != logoLayer))
                {
                    seatExtra(extra);
                }

                foreach (var row in valueTexts)
                {
                    row.Item2.Text = row.Item3(row.Item1.Value);
                }

                if (back != null && logo != null)
                {
                    var now = measure(darken.Value);
                    if (now.Any)
                    {
                        lightLogo = now.LightLogo;
                        readout.Text = "Readability: " + (now.Worst >= 3 ? "Good" : now.Worst >= 2 ? "Fair" : "Poor") +
                                       " (" + now.Worst.ToString("0.0", Inv) + " : 1 at the weakest parts, before any edge or sticker)";
                    }
                }
                else
                {
                    readout.Text = string.Empty;
                }

                layout(shownScene, shown);
                var gap = buffer.Value * Math.Min(outW, outH) * shown;
                guide.Width = Math.Max(0, outW * shown - 2 * gap);
                guide.Height = Math.Max(0, outH * shown - 2 * gap);
                Canvas.SetLeft(guide, gap);
                Canvas.SetTop(guide, gap);

                var haveLogo = logo != null;
                gripCanvas.Visibility = haveLogo || grabbed != null ? Visibility.Visible : Visibility.Collapsed;
                outline.RenderTransform = null;
                if (grabbed != null)
                {
                    var box = extraRect(grabbed);
                    put(outline, box, shown);
                    outline.RenderTransform = new RotateTransform(grabbed.Angle, outline.Width / 2, outline.Height / 2);
                    for (var g = 0; g < 4; g++)
                    {
                        var corner = extraCorner(grabbed, g);
                        Canvas.SetLeft(grips[g], corner.X * shown - grips[g].Width / 2);
                        Canvas.SetTop(grips[g], corner.Y * shown - grips[g].Height / 2);
                    }
                }
                else if (haveLogo)
                {
                    var around = logoRect();
                    around = new Rect(around.X * shown, around.Y * shown, around.Width * shown, around.Height * shown);
                    put(outline, around, 1);
                    EditorParts.PlaceGrips(grips, around);
                }

                ((Button)find("btnNoLogo")).IsEnabled = haveLogo;
                ((Border)find("swFill")).Background = new SolidColorBrush(currentFill());
                ((Border)find("swStickerColor")).Background = new SolidColorBrush(stickerColor);
                ((Border)find("swEdgeColor")).Background = new SolidColorBrush(edgeColor ?? (edge.SelectedIndex == 1 || lightLogo ? Colors.Black : Colors.White));
                ((Border)find("swDarkColor")).Background = new SolidColorBrush(darkColor ?? (lightLogo ? Colors.Black : Colors.White));
                ((Button)find("btnFillAuto")).IsEnabled = fillColor != null;
                logoSize.IsEnabled = haveLogo;
                buffer.IsEnabled = haveLogo;
                stickerSize.IsEnabled = haveLogo && sticker.IsChecked == true;
                ((Button)find("btnStickerColor")).IsEnabled = stickerSize.IsEnabled;
                darkShape.IsEnabled = haveLogo;
                ((Button)find("btnDarkColor")).IsEnabled = haveLogo;
                ((Button)find("btnDarkColorAuto")).IsEnabled = haveLogo && darkColor != null;
                darkSize.IsEnabled = haveLogo && darkShape.SelectedIndex == 1;
                darken.IsEnabled = haveLogo;
                edge.IsEnabled = haveLogo;
                edgeStrength.IsEnabled = haveLogo && edge.SelectedIndex > 0;
                ((Button)find("btnEdgeColor")).IsEnabled = edgeStrength.IsEnabled;
                ((Button)find("btnEdgeColorAuto")).IsEnabled = edgeStrength.IsEnabled && edgeColor != null;
            };

            // something the user did: draw it and tell the window
            Action change = () =>
            {
                if (quiet)
                {
                    return;
                }

                draw();
                view.Touched = true;
                if (view.Changed != null)
                {
                    view.Changed();
                }
            };

            // the preview fills the space the window gives it
            Action resize = () =>
            {
                if (host.ActualWidth < 10 || host.ActualHeight < 10)
                {
                    return;
                }

                shown = Math.Max(0.1, Math.Min(host.ActualWidth / outW, host.ActualHeight / outH));
                preview.Width = canvas.Width = guideCanvas.Width = outW * shown;
                preview.Height = canvas.Height = guideCanvas.Height = outH * shown;
                realBrush.Viewbox = new Rect(0, 0, outW * shown, outH * shown);
                draw();
            };
            host.SizeChanged += delegate { resize(); };

            var placeStyle = EditorParts.PlaceStyle();
            for (var i = 0; i < 9; i++)
            {
                var spot = i;
                placeButtons[i] = new Button { Style = placeStyle, Margin = new Thickness(2), ToolTip = SpotNames[i] };
                placeButtons[i].Click += delegate
                {
                    anchor = spot;
                    markPlace();
                    change();
                };
                placePanel.Children.Add(placeButtons[i]);
            }

            colorButtons[3].Click += delegate
            {
                if (logoPx == null)
                {
                    fillText.Text = "Choose a logo first.";
                    markColor();
                    return;
                }

                var picked = FillDialog(api, logoFill ?? new LogoFill(), Px.From(basePx.ToBitmap(), 700), store);
                if (picked != null)
                {
                    logoFill = picked;
                    colorMode = 3;
                    markColor();
                    rebuildBase();
                    change();
                }
                else
                {
                    markColor(); // the click itself had marked Fill
                }
            };
            for (var i = 0; i < 3; i++)
            {
                var mode = i;
                colorButtons[i].Click += delegate
                {
                    colorMode = mode;
                    markColor();
                    rebuildBase();
                    change();
                };
            }

            // tabs
            var tabs = new[] { (FrameworkElement)find("tabLogo"), (FrameworkElement)find("tabBack"), (FrameworkElement)find("tabRead"), (FrameworkElement)find("tabExtra") };
            Action<int> showTab = which =>
            {
                for (var j = 0; j < tabs.Length; j++)
                {
                    tabs[j].Visibility = j == which ? Visibility.Visible : Visibility.Collapsed;
                }
            };
            var tabRow = Ui.Segmented(new[] { "Logo", "Background", "Readability", "Extras" }, 0, showTab);
            var tabButtons = EditorParts.Buttons(tabRow);
            ((ContentControl)find("hostTabs")).Content = tabRow;
            Action openExtras = () =>
            {
                EditorParts.Mark(tabButtons, 3);
                showTab(3);
            };

            // the controls always leave room for the scroll bar, so nothing is cut off when it appears
            var sideScroll = (ScrollViewer)find("scrSide");
            var sideGrid = (Grid)find("grdSide");
            sideScroll.SizeChanged += delegate { sideGrid.Width = Math.Max(50, sideScroll.ActualWidth - 24); };

            // ---- extra pictures: the list from front to back, and which one has the handles
            var layerPanel = (StackPanel)find("pnlLayers");
            var layerStyle = EditorParts.TileStyle();
            var flip = (CheckBox)find("chkFlip");
            var match = (CheckBox)find("chkMatch");
            Action<ExtraPicture> pickLayer = null;
            Action listExtras = () =>
            {
                var any = order.Count > 1;
                ((FrameworkElement)find("txtNoExtra")).Visibility = any ? Visibility.Collapsed : Visibility.Visible;
                ((FrameworkElement)find("pnlHaveExtra")).Visibility = any ? Visibility.Visible : Visibility.Collapsed;
                ((FrameworkElement)find("pnlExtra")).Visibility = grabbed != null ? Visibility.Visible : Visibility.Collapsed;
                layerPanel.Children.Clear();
                foreach (var one in order)
                {
                    var layer = one;
                    var line = new StackPanel { Orientation = Orientation.Horizontal };
                    line.Children.Add(new Image
                    {
                        Source = layer == logoLayer ? logo : layer.Picture ?? layer.Base.ToBitmap(),
                        Width = 44,
                        Height = 28,
                        Stretch = Stretch.Uniform,
                        Margin = new Thickness(0, 0, 10, 0)
                    });
                    var text = Ui.Text(layer == logoLayer ? "Logo" : System.IO.Path.GetFileName(layer.File));
                    text.TextWrapping = TextWrapping.NoWrap;
                    text.TextTrimming = TextTrimming.CharacterEllipsis;
                    text.MaxWidth = 210;
                    text.VerticalAlignment = VerticalAlignment.Center;
                    line.Children.Add(text);
                    var row = new RadioButton
                    {
                        Style = layerStyle,
                        Content = line,
                        Margin = new Thickness(0, 0, 0, 6),
                        IsChecked = layer == (grabbed ?? logoLayer)
                    };
                    row.Click += delegate { pickLayer(layer); };
                    layerPanel.Children.Add(row);
                }

                var at = order.IndexOf(grabbed ?? logoLayer);
                ((Button)find("btnLayerUp")).IsEnabled = at > 0;
                ((Button)find("btnLayerDown")).IsEnabled = at < order.Count - 1;
                ((Button)find("btnLayerOut")).IsEnabled = grabbed != null;
            };
            pickLayer = layer =>
            {
                grabbed = layer == logoLayer ? null : layer;
                if (grabbed != null)
                {
                    syncing = true;
                    extraSize.Value = grabbed.Size;
                    extraAngle.Value = grabbed.Angle;
                    extraClear.Value = grabbed.Opacity;
                    flip.IsChecked = grabbed.Flip;
                    match.IsChecked = grabbed.Match;
                    syncing = false;
                }

                listExtras();
                draw();
            };
            Action<int> moveLayer = by =>
            {
                var layer = grabbed ?? logoLayer;
                var at = order.IndexOf(layer);
                if (at + by >= 0 && at + by < order.Count)
                {
                    order.RemoveAt(at);
                    order.Insert(at + by, layer);
                    listExtras();
                    change();
                }
            };
            Action extrasChanged = () => { }; // set below: the strip shows which pictures are in use
            Action<ExtraPicture> takeOut = layer =>
            {
                order.Remove(layer);
                if (grabbed == layer)
                {
                    grabbed = null;
                }

                listExtras();
                extrasChanged();
                change();
            };
            ((Button)find("btnLayerUp")).Click += delegate { moveLayer(-1); };
            ((Button)find("btnLayerDown")).Click += delegate { moveLayer(1); };
            ((Button)find("btnLayerOut")).Click += delegate
            {
                if (grabbed != null)
                {
                    takeOut(grabbed);
                }
            };
            Action<Action> adjust = set =>
            {
                if (!syncing && grabbed != null)
                {
                    set();
                    change();
                }
            };
            extraSize.ValueChanged += delegate { adjust(() => grabbed.Size = extraSize.Value); };
            extraAngle.ValueChanged += delegate { adjust(() => grabbed.Angle = extraAngle.Value); };
            extraClear.ValueChanged += delegate { adjust(() => grabbed.Opacity = extraClear.Value); };
            flip.Click += delegate { adjust(() => grabbed.Flip = flip.IsChecked == true); };
            match.Click += delegate
            {
                adjust(() =>
                {
                    grabbed.Match = match.IsChecked == true;
                    grabbed.Picture = null;
                });
            };
            listExtras();
            tabButtons[3].Click += delegate { listExtras(); }; // the logo may have changed

            // true if a picture that covers "r" (in finished-picture units) has something at "p", not just a see-through part
            Func<Px, Rect, Point, bool> solidAt = (px, r, p) =>
            {
                var ix = (int)((p.X - r.X) / r.Width * px.W);
                var iy = (int)((p.Y - r.Y) / r.Height * px.H);
                return p.X >= r.X && p.Y >= r.Y && ix < px.W && iy < px.H && px.D[(iy * px.W + ix) * 4 + 3] > 24;
            };
            // the front picture that has something at this point; null = none
            Func<Point, ExtraPicture> hitAt = p =>
            {
                foreach (var layer in order)
                {
                    if (layer == logoLayer)
                    {
                        if (logo != null && solidAt(logoPx, new Rect(logoCenter.X - logoPx.W * logoScale() / 2, logoCenter.Y - logoPx.H * logoScale() / 2, logoPx.W * logoScale(), logoPx.H * logoScale()), p))
                        {
                            return layer;
                        }

                        continue;
                    }

                    // the point as the picture sees it, before it was mirrored and turned
                    var unturn = new Matrix();
                    unturn.Rotate(-layer.Angle);
                    var off = unturn.Transform(p - layer.Center);
                    if (solidAt(layer.Base, extraRect(layer), layer.Center + new Vector(layer.Flip ? -off.X : off.X, off.Y)))
                    {
                        return layer;
                    }
                }

                return null;
            };

            var dragging = false;
            var last = new Point();
            var free = new Point(); // where the logo would be without snapping
            // the places a picture of this size snaps to: the two buffer lines and the middle, across and down
            Func<Size, bool, double[]> snapSpots = (box, across) =>
            {
                var gap = buffer.Value * Math.Min(outW, outH);
                var whole = across ? outW : outH;
                var half = (across ? box.Width : box.Height) / 2;
                return new[] { gap + half, whole / 2, whole - gap - half };
            };
            Func<double[], double, int> closest = (spots, at) =>
            {
                var best = -1;
                for (var n = 0; n < 3; n++)
                {
                    if (Math.Abs(spots[n] - at) <= 7 / shown && (best < 0 || Math.Abs(spots[n] - at) < Math.Abs(spots[best] - at)))
                    {
                        best = n;
                    }
                }

                return best;
            };
            // the lines that show what a dragged picture snapped to
            Action<int, int> showSnap = (col, row) =>
            {
                var gap = buffer.Value * Math.Min(outW, outH);
                snapX.Visibility = col < 0 ? Visibility.Collapsed : Visibility.Visible;
                snapY.Visibility = row < 0 ? Visibility.Collapsed : Visibility.Visible;
                snapX.Height = outH * shown;
                snapY.Width = outW * shown;
                Canvas.SetLeft(snapX, (col == 0 ? gap : col == 1 ? outW / 2 : outW - gap) * shown);
                Canvas.SetTop(snapY, (row == 0 ? gap : row == 1 ? outH / 2 : outH - gap) * shown);
            };
            // moves the logo to "free", or to the center or edge buffer when that is close; a spot of the grid when both ways snap
            Action moveLogo = () =>
            {
                var box = logoRect().Size;
                var spotsX = snapSpots(box, true);
                var spotsY = snapSpots(box, false);
                var col = closest(spotsX, free.X);
                var row = closest(spotsY, free.Y);
                logoCenter = new Point(col < 0 ? free.X : spotsX[col], row < 0 ? free.Y : spotsY[row]);
                anchor = col >= 0 && row >= 0 ? row * 3 + col : -1;
                markPlace();
                showSnap(col, row);
            };
            // the same for an extra picture; each way it snapped, it stays there while its size or angle changes
            Action<ExtraPicture> moveExtra = x =>
            {
                var box = extraBox(x);
                x.Col = closest(snapSpots(box, true), free.X);
                x.Row = closest(snapSpots(box, false), free.Y);
                x.Center = free;
                seatExtra(x);
                showSnap(x.Col, x.Row);
            };
            ExtraPicture held = null; // what is being dragged; null = the background
            Action<FrameworkElement, ExtraPicture> drag = (item, own) =>
            {
                item.MouseLeftButtonDown += (s, e) =>
                {
                    host.Focus(); // for the arrow keys
                    dragging = true;
                    last = e.GetPosition(canvas);
                    held = own == null ? null : hitAt(new Point(last.X / shown, last.Y / shown)) ?? own;
                    if (held != null && held != (grabbed ?? logoLayer))
                    {
                        pickLayer(held);
                    }

                    free = held == null || held == logoLayer ? logoCenter : held.Center;
                    item.CaptureMouse();
                    e.Handled = true;
                };
                item.MouseMove += (s, e) =>
                {
                    if (!dragging || !item.IsMouseCaptured)
                    {
                        return;
                    }

                    var now = e.GetPosition(canvas);
                    var dx = (now.X - last.X) / shown;
                    var dy = (now.Y - last.Y) / shown;
                    if (Math.Abs(dx) < 0.001 && Math.Abs(dy) < 0.001)
                    {
                        return; // a plain click changes nothing
                    }

                    last = now;
                    if (held != null && held != logoLayer)
                    {
                        free = new Point(Math.Max(0, Math.Min(outW, free.X + dx)), Math.Max(0, Math.Min(outH, free.Y + dy)));
                        moveExtra(held);
                    }
                    else if (held == logoLayer)
                    {
                        free = new Point(Math.Max(0, Math.Min(outW, free.X + dx)), Math.Max(0, Math.Min(outH, free.Y + dy)));
                        moveLogo();
                    }
                    else
                    {
                        backCenter = new Point(backCenter.X + dx, backCenter.Y + dy);
                    }

                    change();
                };
                item.MouseLeftButtonUp += delegate { item.ReleaseMouseCapture(); };
                item.LostMouseCapture += delegate
                {
                    dragging = false;
                    snapX.Visibility = Visibility.Collapsed;
                    snapY.Visibility = Visibility.Collapsed;
                };
            };
            drag(shownScene.Back, null);
            drag(shownScene.Fill, null);
            drag(shownScene.Logo, logoLayer);
            shownScene.Added = (image, layer) => drag(image, layer);

            // resizes the grabbed extra picture around its middle, or away from the lines it snapped to
            Action<Point, Point, Vector, double> stretch = (to, still, before, sizeBefore) =>
            {
                var reach = to - still;
                var wanted = sizeBefore * (reach.X * before.X + reach.Y * before.Y) / before.LengthSquared;
                wanted = Math.Max(extraSize.Minimum, Math.Min(extraSize.Maximum, wanted));
                if (Math.Abs(wanted - grabbed.Size) < 0.0005)
                {
                    return;
                }

                grabbed.Size = wanted;
                syncing = true;
                extraSize.Value = wanted;
                syncing = false;
                change();
            };

            // a corner handle resizes the logo; one on a grid spot stays on that spot, any other keeps its opposite corner in place
            for (var i = 0; i < 4; i++)
            {
                var grip = grips[i];
                var right = i % 2 == 1;
                var low = i >= 2;
                var fixedAt = new Point();
                var from = new Vector();
                var startSize = 1.0;
                var startCenter = new Point();
                var which = i;
                grip.MouseLeftButtonDown += (s, e) =>
                {
                    if (grabbed != null)
                    {
                        host.Focus();
                        var space = extraBox(grabbed);
                        fixedAt = new Point(
                            grabbed.Center.X + (grabbed.Col == 0 ? -space.Width / 2 : grabbed.Col == 2 ? space.Width / 2 : 0),
                            grabbed.Center.Y + (grabbed.Row == 0 ? -space.Height / 2 : grabbed.Row == 2 ? space.Height / 2 : 0));
                        from = extraCorner(grabbed, which) - fixedAt;
                        if (from.Length < 1)
                        {
                            // the corner that sits on both lines was grabbed: let go of them
                            grabbed.Col = -1;
                            grabbed.Row = -1;
                            fixedAt = grabbed.Center;
                            from = extraCorner(grabbed, which) - fixedAt;
                        }

                        startSize = grabbed.Size;
                        grip.CaptureMouse();
                        e.Handled = true;
                        return;
                    }

                    if (logo == null)
                    {
                        return;
                    }

                    host.Focus();
                    var r = logoRect();
                    var corner = new Point(right ? r.Right : r.Left, low ? r.Bottom : r.Top);
                    if (anchor >= 0)
                    {
                        var col = anchor % 3;
                        var row = anchor / 3;
                        fixedAt = new Point(col == 0 ? r.Left : col == 1 ? r.X + r.Width / 2 : r.Right, row == 0 ? r.Top : row == 1 ? r.Y + r.Height / 2 : r.Bottom);
                        if ((corner - fixedAt).Length < 1)
                        {
                            anchor = -1; // the corner that sits on the buffer line was grabbed
                            markPlace();
                        }
                    }

                    if (anchor < 0)
                    {
                        fixedAt = new Point(right ? r.Left : r.Right, low ? r.Top : r.Bottom);
                    }

                    from = corner - fixedAt;
                    startSize = logoSize.Value;
                    startCenter = logoCenter;
                    grip.CaptureMouse();
                    e.Handled = true;
                };
                grip.MouseMove += (s, e) =>
                {
                    if (grip.IsMouseCaptured && grabbed != null)
                    {
                        stretch(new Point(e.GetPosition(canvas).X / shown, e.GetPosition(canvas).Y / shown), fixedAt, from, startSize);
                        return;
                    }

                    if (!grip.IsMouseCaptured || logo == null)
                    {
                        return;
                    }

                    var at = e.GetPosition(canvas);
                    var to = new Point(at.X / shown, at.Y / shown) - fixedAt;
                    var size = startSize * (to.X * from.X + to.Y * from.Y) / from.LengthSquared;
                    size = Math.Max(logoSize.Minimum, Math.Min(logoSize.Maximum, size));
                    if (Math.Abs(size - logoSize.Value) < 0.0005)
                    {
                        return;
                    }

                    quiet = true;
                    logoSize.Value = size;
                    quiet = false;
                    if (anchor < 0)
                    {
                        logoCenter = fixedAt + (startCenter - fixedAt) * (size / startSize);
                    }

                    change();
                };
                grip.MouseLeftButtonUp += delegate { grip.ReleaseMouseCapture(); };
            }

            // arrow keys nudge the logo by a pixel of the finished picture, Shift by 10
            host.KeyDown += (s, e) =>
            {
                var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
                var dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0;
                var dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
                if (grabbed != null && e.Key == Key.Delete)
                {
                    e.Handled = true;
                    takeOut(grabbed);
                    return;
                }

                if (grabbed != null && (dx != 0 || dy != 0))
                {
                    e.Handled = true;
                    grabbed.Col = dx != 0 ? -1 : grabbed.Col;
                    grabbed.Row = dy != 0 ? -1 : grabbed.Row;
                    grabbed.Center = new Point(Math.Max(0, Math.Min(outW, grabbed.Center.X + dx)), Math.Max(0, Math.Min(outH, grabbed.Center.Y + dy)));
                    change();
                    return;
                }

                if (logo == null || (dx == 0 && dy == 0))
                {
                    return;
                }

                e.Handled = true;
                anchor = -1;
                markPlace();
                logoCenter = new Point(Math.Max(0, Math.Min(outW, logoCenter.X + dx)), Math.Max(0, Math.Min(outH, logoCenter.Y + dy)));
                change();
            };

            foreach (var slider in new[] { logoSize, buffer, stickerSize, zoom, sideFade, vignette, topFade, bottomFade, darken, darkSize, edgeStrength })
            {
                slider.ValueChanged += delegate { change(); };
            }

            edge.SelectionChanged += delegate { change(); };
            sticker.Checked += delegate { change(); };
            sticker.Unchecked += delegate { change(); };
            trim.Checked += delegate
            {
                if (!quiet)
                {
                    rebuildBase();
                    change();
                }
            };
            trim.Unchecked += delegate
            {
                if (!quiet)
                {
                    rebuildBase();
                    change();
                }
            };
            darkShape.SelectionChanged += delegate
            {
                if (!quiet && darkShape.SelectedIndex == 1 && darken.Value < 0.001)
                {
                    darken.Value = 0.5; // so there is something to see
                }

                change();
            };
            Action<string, Func<Color>, Action<Color>> colorButton = (name, start, use) =>
            {
                ((Button)find(name)).Click += delegate
                {
                    var picked = ColorDialog(api, start());
                    if (picked != null)
                    {
                        use(picked.Value);
                        change();
                    }
                };
            };
            colorButton("btnDarkColor", () => darkColor ?? (lightLogo ? Colors.Black : Colors.White), c =>
            {
                darkColor = c;
                if (darken.Value < 0.001)
                {
                    darken.Value = 0.5;
                }
            });
            colorButton("btnEdgeColor", () => edgeColor ?? (edge.SelectedIndex == 1 || lightLogo ? Colors.Black : Colors.White), c => edgeColor = c);
            colorButton("btnFill", currentFill, c => fillColor = c);
            colorButton("btnStickerColor", () => stickerColor, c => stickerColor = c);
            ((Button)find("btnEdgeColorAuto")).Click += delegate
            {
                edgeColor = null;
                change();
            };
            ((Button)find("btnDarkColorAuto")).Click += delegate
            {
                darkColor = null;
                change();
            };
            ((Button)find("btnFillAuto")).Click += delegate
            {
                fillColor = null;
                change();
            };
            ((Button)find("btnReset")).Click += delegate
            {
                backCenter = new Point(outW / 2, outH / 2);
                zoom.Value = 1;
                change();
            };

            // Auto Readability: an edge first, then only a little darkening if the logo still blends in
            Action readability = () =>
            {
                if (back == null || logo == null)
                {
                    readout.Text = "Choose a background and a logo first.";
                    return;
                }

                var plain = measure(0);
                lightLogo = plain.LightLogo;
                if (!plain.Any || plain.Worst >= 3)
                {
                    darken.Value = 0;
                    edge.SelectedIndex = 0; // already stands out on its own
                    change();
                    return;
                }

                edge.SelectedIndex = plain.LightLogo ? 1 : 3;
                edgeStrength.Value = plain.Worst < 1.6 ? 0.8 : 0.6;
                var amount = 0.0;
                var reading = plain;
                while (reading.Worst < 2.5 && amount < 0.45)
                {
                    amount += 0.05;
                    reading = measure(amount);
                }

                darken.Value = reading.Worst > plain.Worst ? amount : 0;
                change();
            };
            ((Button)find("btnAuto")).Click += delegate { readability(); };

            // settings that presets and "Use Last Settings" carry (not the pictures)
            Func<Dictionary<string, string>> collectBasic = () => new Dictionary<string, string>
            {
                { "anchor", anchor.ToString(Inv) },
                { "buffer", buffer.Value.ToString(Inv) },
                { "size", logoSize.Value.ToString(Inv) },
                { "trim", trim.IsChecked == true ? "1" : "0" },
                { "color", (colorMode == 3 && logoFill == null ? 0 : colorMode).ToString(Inv) },
                { "sticker", sticker.IsChecked == true ? "1" : "0" },
                { "stickerSize", stickerSize.Value.ToString(Inv) },
                { "stickerColor", Hex(stickerColor) },
                { "edge", edge.SelectedIndex.ToString(Inv) },
                { "edgeStrength", edgeStrength.Value.ToString(Inv) },
                { "edgeColor", Hex(edgeColor) },
                { "zoom", zoom.Value.ToString(Inv) },
                { "fill", Hex(fillColor) },
                { "side", sideFade.Value.ToString(Inv) },
                { "vignette", vignette.Value.ToString(Inv) },
                { "top", topFade.Value.ToString(Inv) },
                { "bottom", bottomFade.Value.ToString(Inv) },
                { "dark", darken.Value.ToString(Inv) },
                { "darkShape", darkShape.SelectedIndex.ToString(Inv) },
                { "darkSize", darkSize.Value.ToString(Inv) },
                { "darkColor", Hex(darkColor) }
            };
            Func<Dictionary<string, string>> collect = () =>
            {
                var d = collectBasic();
                if (logoFill != null)
                {
                    logoFill.Save(d, "fill.");
                }

                return d;
            };
            Action<Dictionary<string, string>> apply = d =>
            {
                if (d == null)
                {
                    return;
                }

                quiet = true;
                try
                {
                    anchor = (int)Num(d, "anchor", anchor);
                    buffer.Value = Num(d, "buffer", buffer.Value);
                    logoSize.Value = Num(d, "size", logoSize.Value);
                    trim.IsChecked = Num(d, "trim", 1) > 0.5;
                    logoFill = LogoFill.Load(d, "fill.");
                    colorMode = Math.Max(0, Math.Min(logoFill == null ? 2 : 3, (int)Num(d, "color", 0)));
                    sticker.IsChecked = Num(d, "sticker", 0) > 0.5;
                    stickerSize.Value = Num(d, "stickerSize", stickerSize.Value);
                    stickerColor = ParseHex(Str(d, "stickerColor")) ?? Colors.White;
                    edge.SelectedIndex = Math.Max(0, Math.Min(3, (int)Num(d, "edge", 0)));
                    edgeStrength.Value = Num(d, "edgeStrength", edgeStrength.Value);
                    edgeColor = ParseHex(Str(d, "edgeColor"));
                    zoom.Value = Num(d, "zoom", 1);
                    fillColor = ParseHex(Str(d, "fill"));
                    sideFade.Value = Num(d, "side", 0);
                    vignette.Value = Num(d, "vignette", 0);
                    topFade.Value = Num(d, "top", 0);
                    bottomFade.Value = Num(d, "bottom", 0);
                    darkShape.SelectedIndex = Math.Max(0, Math.Min(1, (int)Num(d, "darkShape", 1)));
                    darken.Value = Num(d, "dark", 0);
                    darkSize.Value = Num(d, "darkSize", darkSize.Value);
                    darkColor = ParseHex(Str(d, "darkColor"));
                }
                finally
                {
                    quiet = false;
                }

                markPlace();
                markColor();
                rebuildBase();
                change();
            };

            var presetBox = (ComboBox)find("cmbPreset");
            var presetPrefix = "preset-" + kindKey + ":";
            var listing = false;
            Action<string> fillPresets = select =>
            {
                listing = true;
                presetBox.Items.Clear();
                foreach (var key in store.Data.Keys.Where(k => k.StartsWith(presetPrefix)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                {
                    presetBox.Items.Add(key.Substring(presetPrefix.Length));
                }

                presetBox.SelectedItem = select;
                listing = false;
                ((Button)find("btnLast")).IsEnabled = store.Get("last-" + kindKey) != null;
            };
            presetBox.SelectionChanged += delegate
            {
                var name = presetBox.SelectedItem as string;
                if (!listing && name != null)
                {
                    apply(store.Get(presetPrefix + name));
                }
            };
            Action savePreset = () =>
            {
                var answer = Dlg.Input(api, "Name This Preset", "Keeps placement, size, colors, sticker, edge, fades and darkening, not the pictures.",
                    presetBox.SelectedItem as string);
                if (string.IsNullOrWhiteSpace(answer))
                {
                    return;
                }

                var name = answer.Trim();
                store.Set(presetPrefix + name, collect());
                fillPresets(name);
            };
            Action deletePreset = () =>
            {
                var name = presetBox.SelectedItem as string;
                if (name == null)
                {
                    Dlg.Say(api, "No Preset Chosen", "Choose the preset to delete in the list first.");
                    return;
                }

                if (Dlg.Ask(api, "Delete This Preset?", "\"" + name + "\" is removed from the list. Pictures you already made stay as they are.", "Delete", "Cancel") == 0)
                {
                    store.Set(presetPrefix + name, null);
                    fillPresets(null);
                }
            };
            ((Button)find("btnLast")).Click += delegate { apply(store.Get("last-" + kindKey)); };
            ((ContentControl)find("hostMore")).Content = EditorParts.MenuButton("More", new[]
            {
                Tuple.Create("Save Preset...", savePreset),
                Tuple.Create("Delete Preset...", deletePreset)
            });
            fillPresets(null);

            // puts a picture file in as the background or the logo
            Action<BitmapSource> useLogo = picture =>
            {
                logoSource = picture;
                if (anchor < 0)
                {
                    logoCenter = new Point(outW / 2, outH / 2);
                }

                rebuildBase();
                change();
            };
            Action<string, bool> useFile = (path, isLogo) =>
            {
                try
                {
                    var picture = MediaBorders.Load(path);
                    if (isLogo)
                    {
                        useLogo(picture);
                        return;
                    }

                    back = picture;
                    backCenter = new Point(outW / 2, outH / 2);
                    change();
                }
                catch (Exception ex)
                {
                    Dlg.Say(api, "Couldn't Use That Picture", ex.Message);
                }
            };

            // an extra picture: the first click adds it, later ones pick it
            var extraFolder = ExtraPictures.Folder(sources.Folder, game.Id);
            Action<string> useExtra = path =>
            {
                try
                {
                    var file = ExtraPictures.Keep(extraFolder, path);
                    var layer = order.FirstOrDefault(o => o.File == file);
                    var isNew = layer == null;
                    if (isNew)
                    {
                        layer = new ExtraPicture { File = file, Base = Trim(Px.From(MediaBorders.Load(file), 1400)), Center = new Point(outW / 2, outH / 2) };
                        order.Insert(0, layer);
                        Util.Log("Extras: " + System.IO.Path.GetFileName(file) + " added for " + game.Name);
                    }

                    openExtras();
                    pickLayer(layer);
                    extrasChanged();
                    if (isNew)
                    {
                        change();
                    }
                }
                catch (Exception ex)
                {
                    Dlg.Say(api, "Couldn't Use That Picture", ex.Message);
                }
            };

            // the background can also be one plain color
            var plainColor = Color.FromRgb(0x20, 0x20, 0x20);
            PictureStrip strip = null;
            Action setColor = () =>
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
                backCenter = new Point(outW / 2, outH / 2);
                strip.Unmark(0);
                change();
            };

            ((Button)find("btnNoLogo")).Click += delegate
            {
                logoSource = null;
                if (strip != null)
                {
                    strip.Unmark(1);
                }

                rebuildBase();
                change();
            };

            // pasted or dropped pictures: on the strip, they go where its tab says; elsewhere a picture with see-through parts is taken as the logo
            var dropped = System.IO.Path.Combine(folder, "Pasted");
            Action<string> problem = text => Dlg.Say(api, "Couldn't Use That", text);
            Action<string> guess = path =>
            {
                if (strip != null && strip.Tab == 2)
                {
                    useExtra(path);
                    return;
                }

                bool seeThrough;
                try
                {
                    seeThrough = HasSeeThrough(MediaBorders.Load(path));
                }
                catch (Exception)
                {
                    seeThrough = false;
                }

                if (strip != null)
                {
                    strip.Unmark(seeThrough ? 1 : 0);
                }

                useFile(path, seeThrough);
            };

            if (!silent)
            {
                ImageInput.AllowDrop(preview, dropped, guess, problem);

                var backs = new StripTab { Name = "Backgrounds", Kind = ImageKind.Background, Target = cover ? new[] { 600, 900 } : new[] { 460, 215 }, Use = (path, from) => useFile(path, false) };
                backs.Steam.Add(new StripPart { Site = ImageSite.Steam, Kind = ImageKind.Background, Title = "Steam" });
                backs.Steam.Add(new StripPart { Site = ImageSite.Steam, Kind = ImageKind.Screenshot, Title = "Steam Screenshots" });
                backs.Steam.Add(Community());
                // SteamGridDB's no-logo covers make good backgrounds: first for a cover, only in its own list for a header
                var wideOnes = new StripPart { Site = ImageSite.SteamGridDb, Kind = ImageKind.Background, Title = "SteamGridDB" };
                var tallOnes = new StripPart { Site = ImageSite.SteamGridDb, Kind = ImageKind.Cover, Style = "no_logo", Title = cover ? "SteamGridDB" : "SteamGridDB Covers", OwnGroupOnly = !cover };
                backs.Sgdb.Add(cover ? tallOnes : wideOnes);
                backs.Sgdb.Add(cover ? wideOnes : tallOnes);
                backs.FindOthers = skipped => OtherParts(sources, ImageKind.Background, skipped);
                backs.Extras.Add(Tuple.Create("Color...", setColor));

                var logos = new StripTab { Name = "Logos", Kind = ImageKind.Logo, Use = (path, from) => useFile(path, true) };
                logos.Steam.Add(new StripPart { Site = ImageSite.Steam, Kind = ImageKind.Logo, Title = "Steam" });
                logos.Sgdb.Add(new StripPart { Site = ImageSite.SteamGridDb, Kind = ImageKind.Logo, Title = "SteamGridDB" });
                logos.FindOthers = skipped => OtherParts(sources, ImageKind.Logo, skipped);
                logos.Extras.Add(Tuple.Create("Text Logo...", (Action)(() =>
                {
                    var made = TextLogo(api, game, store);
                    if (made != null)
                    {
                        strip.Unmark(1);
                        useLogo(made);
                    }
                })));
                var extras = new StripTab
                {
                    Name = "Extras",
                    Use = (path, from) => useExtra(path),
                    Files = () => ExtraPictures.List(extraFolder),
                    InUse = path => order.Any(o => o.File == path),
                    Opened = () =>
                    {
                        openExtras();
                        listExtras();
                    }
                };
                extras.Paste = async () => await ImageInput.PasteNow(dropped, useExtra, problem);
                extras.Delete = path =>
                {
                    if (Dlg.Ask(api, "Delete This Picture?", "The Toolkit's copy of \"" + System.IO.Path.GetFileName(path) + "\" is deleted. Headers and covers you already made stay as they are.", "Delete", "Cancel") != 0)
                    {
                        return;
                    }

                    try
                    {
                        File.Delete(path);
                    }
                    catch (Exception ex)
                    {
                        Dlg.Say(api, "Couldn't Delete It", ex.Message);
                        return;
                    }

                    var layer = order.FirstOrDefault(o => o.File == path);
                    if (layer != null)
                    {
                        takeOut(layer);
                    }
                    else
                    {
                        extrasChanged();
                    }
                };
                strip = new PictureStrip(api, sources, game, folder, cover, new List<StripTab> { backs, logos, extras });
                extrasChanged = () => strip.RefreshFiles();
                ImageInput.AllowDrop(strip.Root, dropped, path =>
                {
                    if (strip.Tab == 2)
                    {
                        useExtra(path);
                        return;
                    }

                    var toLogo = strip.Tab == 1;
                    strip.Unmark(strip.Tab);
                    useFile(path, toLogo);
                }, problem);
            }

            Func<string> save = () =>
            {
                // the same scene again at full size, so the saved picture matches the preview
                var full = new Canvas { Width = outW, Height = outH, ClipToBounds = true };
                RenderOptions.SetBitmapScalingMode(full, BitmapScalingMode.HighQuality);
                var scene = newScene();
                addTo(full, scene);
                layout(scene, 1.0);
                full.Measure(new Size(outW, outH));
                full.Arrange(new Rect(0, 0, outW, outH));
                full.UpdateLayout();

                var target = new RenderTargetBitmap((int)outW, (int)outH, 96, 96, PixelFormats.Pbgra32);
                target.Render(full);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(target));
                var result = System.IO.Path.Combine(folder, cover ? "Built cover.png" : "Built header.png");
                Util.Log("Built a " + (cover ? "cover" : "header") + " for " + game.Name);
                using (var stream = File.Create(result))
                {
                    encoder.Save(stream);
                }

                return result;
            };

            markPlace();
            markColor();
            draw();
            if (begin != null && begin.Logo != null)
            {
                logoSource = begin.Logo;
                anchor = begin.Spot;
                markPlace();
                rebuildBase();
                draw();
                readability();
            }

            view.Save = save;
            view.Remember = () => store.Set("last-" + kindKey, collect());
            view.Logo = () => logoSource;
            view.CarryLogo = picture =>
            {
                if (logoSource == null && picture != null)
                {
                    logoSource = picture;
                    rebuildBase();
                    draw(); // not the user's change: a cover isn't made just because the header has a logo
                }
            };
            view.Missing = () => logo == null ? "Logo" : back == null ? "Background" : null;
            view.HasAny = () => logo != null || back != null || order.Count > 1;
            view.Take = guess;
            view.Small = () => new TransformedBitmap(takeShot(), new ScaleTransform(0.25, 0.25));
            view.Close = () =>
            {
                ColorPicker.Shot = null;
                if (strip != null)
                {
                    strip.Close();
                }
            };
            view.Touched = false;
            if (silent)
            {
                return view;
            }

            Func<string, FrameworkElement> lift = name =>
            {
                var part = (FrameworkElement)find(name);
                parts.Children.Remove(part);
                return part;
            };
            view.Presets = lift("partPresets");
            view.Root = EditorParts.Arrange(cover, lift("partStage"),
                EditorParts.Real(cover ? ImageKind.Cover : ImageKind.Icon, real, current, true), strip.Root, lift("partSide"));
            Sliders.Enhance(view.Root); // it may join the window after the window's own sliders were done
            view.Activate = () =>
            {
                ColorPicker.RecentFile = System.IO.Path.Combine(sources.Folder, "recent-colors.txt");
                ColorPicker.Shot = takeShot;
                strip.Start(back == null || logoSource != null ? 0 : 1);
            };
            return view;
        }

        /// <summary>The players' screenshots; only searched when the Steam group is opened, not with All.</summary>
        private static StripPart Community()
        {
            return new StripPart { Site = ImageSite.Steam, Kind = ImageKind.Screenshot, Title = "Steam Community", Community = true, OwnGroupOnly = true };
        }

        private static List<StripPart> OtherParts(ImageSources sources, ImageKind kind, List<ImageSite> skipped)
        {
            return sources.Sections(ImageSite.Others, kind, skipped)
                .Select(s => new StripPart { Site = s.Item1, Kind = s.Item2, Title = s.Item3 }).ToList();
        }

        /// <summary>The searches for a finished picture of one kind.</summary>
        public static StripTab ReadyMade(ImageSources sources, ImageKind kind, Action<string, string> use)
        {
            var tab = new StripTab { Kind = kind, Target = ImagePicker.DefaultTarget(kind), Use = use };
            tab.Steam.Add(new StripPart { Site = ImageSite.Steam, Kind = kind, Title = "Steam" });
            if (kind == ImageKind.Background)
            {
                tab.Steam.Add(Community());
            }

            tab.Sgdb.Add(new StripPart { Site = ImageSite.SteamGridDb, Kind = kind, Title = "SteamGridDB" });
            tab.FindOthers = skipped => OtherParts(sources, kind, skipped);
            return tab;
        }
    }
}
