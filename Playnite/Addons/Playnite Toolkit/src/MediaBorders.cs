using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Borders for icons (header images), covers and backgrounds:
    /// set one from Steam, SteamGridDB, IGDB or a file with crop and preview, or add / fix the border on what games already have.
    /// </summary>
    internal partial class MediaBorders
    {
        private readonly string dataPath;
        private const string Title = "Playnite Toolkit - Image Borders";

        private class Change
        {
            public Game Game;
            public ImageKind Kind;
            public CheckBox Box;
        }

        private readonly IPlayniteAPI api;
        private readonly string backupDir;
        private readonly ImageSources sources;

        public MediaBorders(IPlayniteAPI api, string dataPath, ImageSources sources)
        {
            this.sources = sources;
            this.api = api;
            backupDir = System.IO.Path.Combine(dataPath, "image-backups");
            this.dataPath = dataPath;
            ArtMarks.Init(dataPath);
        }

        // ------------------------------------------------------------ one image from a site or a file (the window is in ImageEditor.cs)

        // where Set Image starts when opened from the Art Queue
        private ImageKind startKind = ImageKind.Icon;
        private bool startBuild;

        /// <summary>Set Image with one picture type already chosen; build opens the header or cover builder straight away.</summary>
        public void SetImage(Game game, ImageKind kind, bool build)
        {
            startKind = kind;
            startBuild = build && kind != ImageKind.Background;
            try
            {
                SetImage(game);
            }
            finally
            {
                startKind = ImageKind.Icon;
                startBuild = false;
            }
        }

        public void SetImage(Game game)
        {
            var temp = Util.NewTempDir(); // downloads wait here until saved
            try
            {
                SetImage(game, temp);
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        // ------------------------------------------------------------ what games already have

        private const string BatchXaml = @"
<DockPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
           xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" DockPanel.Dock=""Top"" Text=""Pick a game to see its picture. Untick anything you don't want changed."" Margin=""0,0,0,10""/>
    <StackPanel DockPanel.Dock=""Bottom"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,12,0,0"">
        <Button x:Name=""btnOk"" Content=""Apply"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
    <DockPanel DockPanel.Dock=""Left"" Width=""280"" Margin=""0,0,14,0"">
        <TextBlock x:Name=""txtCount"" DockPanel.Dock=""Top"" Foreground=""{DynamicResource TextBrush}"" Opacity=""0.8"" Margin=""0,0,0,6""/>
        <StackPanel DockPanel.Dock=""Top"" Orientation=""Horizontal"" Margin=""0,0,0,8"">
            <Button x:Name=""btnAll"" Content=""Select All"" Padding=""8,2""/>
            <Button x:Name=""btnNone"" Content=""Deselect All"" Padding=""8,2"" Margin=""6,0,0,0""/>
        </StackPanel>
        <ListBox x:Name=""lstRows"" Background=""#40000000"" BorderThickness=""0"" HorizontalContentAlignment=""Stretch""
                 ScrollViewer.HorizontalScrollBarVisibility=""Disabled""/>
    </DockPanel>
    <DockPanel>
        <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,8"">
            <ContentControl x:Name=""hostView"" DockPanel.Dock=""Right"" Margin=""12,0,0,0""/>
            <TextBlock x:Name=""txtTitle"" Foreground=""{DynamicResource TextBrush}"" FontSize=""16"" FontWeight=""Bold""
                       VerticalAlignment=""Center"" TextTrimming=""CharacterEllipsis""/>
        </DockPanel>
        <Border Background=""#40000000"" CornerRadius=""6"" Padding=""8"">
            <UniformGrid x:Name=""pnlView"" Rows=""1""/>
        </Border>
    </DockPanel>
</DockPanel>";

        /// <summary>Gives the other copies of a game (same name, e.g. from another store) its images.</summary>
        // the "Apply to Copies" switch in Set Image stays as you left it until Playnite closes
        private static bool applyToCopies = true;

        private List<Game> SameNameCopies(Game game)
        {
            var name = SeriesDates.Key(game.Name);
            return api.Database.Games.Where(other => other.Id != game.Id && SeriesDates.Key(other.Name) == name).ToList();
        }

        public void CopyImages(Game source)
        {
            var name = SeriesDates.Key(source.Name);
            var copies = api.Database.Games.Where(g => g.Id != source.Id && SeriesDates.Key(g.Name) == name).ToList();
            if (copies.Count == 0)
            {
                Toast.Show(api, "No other game has the same name as " + source.Name + ".");
                return;
            }

            var panel = new StackPanel { Margin = new Thickness(16), MinWidth = 360 };
            Func<string, bool, CheckBox> tick = (text, enabled) =>
            {
                var label = new TextBlock { Text = text };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var box = new CheckBox { Content = label, IsChecked = enabled, IsEnabled = enabled, Margin = new Thickness(0, 3, 0, 3) };
                panel.Children.Add(box);
                return box;
            };
            Action<string> heading = text =>
            {
                var label = new TextBlock { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 4) };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                panel.Children.Add(label);
            };

            heading("Copy from " + source.Name + " (" + SourceName(source) + "):");
            var kinds = new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
            var kindBoxes = kinds.Select(k => tick(k.ToString(), FilePath(Current(source, k)) != null)).ToList();
            heading("To:");
            var gameBoxes = copies.Select(g => tick(g.Name + " (" + SourceName(g) + ")", true)).ToList();

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var ok = new Button { Content = "Copy", Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(0, 0, 10, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(15, 5, 15, 5) });
            panel.Children.Add(buttons);

            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            Look.Apply(window);
            window.Title = "Copy Images to Other Copies";
            window.Content = panel;
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.ResizeMode = ResizeMode.NoResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ok.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true)
            {
                return;
            }

            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            var count = 0;
            using (api.Database.BufferedUpdate())
            {
                for (var i = 0; i < copies.Count; i++)
                {
                    if (gameBoxes[i].IsChecked != true)
                    {
                        continue;
                    }

                    for (var k = 0; k < kinds.Length; k++)
                    {
                        var path = FilePath(Current(source, kinds[k]));
                        if (kindBoxes[k].IsChecked == true && path != null)
                        {
                            Save(copies[i], kinds[k], null, path, stamp);
                            count++;
                        }
                    }
                }
            }

            Toast.Show(api, count + " image(s) copied." + (count > 0 ? " The replaced pictures are backed up." : ""), count > 0 ? backupDir : null);
        }

        private static string SourceName(Game game)
        {
            return game.Source != null ? game.Source.Name : "no source";
        }

        public void FixCurrent(List<Game> games)
        {
            var changes = new List<Change>();
            
            var done = 0;
            var skipped = new List<string>();

            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = games.Count;
                foreach (var game in games)
                {
                    if (progress.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    progress.Text = "Checking " + game.Name;
                    foreach (var kind in new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background })
                    {
                        var path = FilePath(Current(game, kind));
                        if (path == null)
                        {
                            continue;
                        }

                        try
                        {
                            string problem;
                            var result = Build(path, kind, out problem);
                            if (result != null)
                            {
                                changes.Add(new Change { Game = game, Kind = kind });
                            }
                            else if (problem == null)
                            {
                                done++;
                            }
                            else
                            {
                                skipped.Add(game.Name + " - " + kind + " " + problem);
                            }
                        }
                        catch (Exception ex)
                        {
                            skipped.Add(game.Name + " - " + kind + ": " + ex.Message);
                        }
                    }

                    progress.CurrentProgressValue++;
                }
            }, new GlobalProgressOptions("Checking images...", true) { IsIndeterminate = false });

            var summary = done + " already correct.";
            if (skipped.Count > 0)
            {
                summary += "\n\nSkipped (use Set image):\n" + string.Join("\n", skipped.Take(15).ToArray());
                if (skipped.Count > 15)
                {
                    summary += "\n...and " + (skipped.Count - 15) + " more.";
                }
            }

            if (changes.Count == 0)
            {
                if (summary.Contains("\n"))
                {
                    api.Dialogs.ShowMessage("Nothing to change. " + summary, Title);
                }
                else
                {
                    Toast.Show(api, "Nothing to change. " + summary);
                }
                return;
            }

            if (!ShowBatch(changes))
            {
                return;
            }

            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            var count = 0;
            using (api.Database.BufferedUpdate())
            {
                foreach (var change in changes.Where(c => c.Box.IsChecked == true))
                {
                    var path = FilePath(Current(change.Game, change.Kind));
                    string problem;
                    var result = path == null ? null : Build(path, change.Kind, out problem);
                    if (result != null)
                    {
                        Save(change.Game, change.Kind, result, null, stamp, false); // a border alone isn't choosing the art
                        count++;
                    }
                }
            }

            if (summary.Contains("\n"))
            {
                api.Dialogs.ShowMessage(count + " image(s) changed, " + summary + "\n\nThe old pictures are in:\n" + backupDir, Title);
            }
            else
            {
                Toast.Show(api, count + " image(s) changed, " + summary + " The old pictures are backed up.", backupDir);
            }
        }

        /// <summary>
        /// The bordered or repaired version of a game's picture. null with no problem = already correct;
        /// null with a problem = can't be done without cropping.
        /// </summary>
        private static Pixels Build(string path, ImageKind kind, out string problem)
        {
            problem = null;
            var source = Load(path);
            // headers saved at 920 x 430 by earlier versions: drop the old frame, then frame again at 460 x 215
            if (kind == ImageKind.Icon && source.PixelWidth == 920 && source.PixelHeight == 430
                && BorderPixels.Inspect(ToPixels(source), true) != BorderState.Plain)
            {
                source = new CroppedBitmap(source, new Int32Rect(2, 2, 916, 426));
            }

            var size = TargetSize(kind);
            var exact = source.PixelWidth == size.Item1 && source.PixelHeight == size.Item2;
            var state = exact ? BorderPixels.Inspect(ToPixels(source), kind == ImageKind.Icon) : BorderState.Plain;
            if (state == BorderState.Done)
            {
                return null;
            }

            if (state == BorderState.OldCorners)
            {
                return BorderPixels.RepairCorners(ToPixels(source));
            }

            var shape = (source.PixelWidth / (double)source.PixelHeight) / (size.Item1 / (double)size.Item2);
            if (Math.Abs(shape - 1) > 0.03)
            {
                problem = "is " + source.PixelWidth + " x " + source.PixelHeight + " (needs cropping)";
                return null;
            }

            var whole = new Rect(0, 0, source.PixelWidth, source.PixelHeight);
            return BorderPixels.Frame(Scale(source, whole, size.Item1, size.Item2), Radius(kind));
        }

        private static BitmapSource Small(BitmapSource source)
        {
            var factor = Math.Min(1.0, Math.Min(320.0 / source.PixelWidth, 160.0 / source.PixelHeight));
            var small = new CachedBitmap(new TransformedBitmap(source, new ScaleTransform(factor, factor)),
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            small.Freeze();
            return small;
        }

        // 0 = Current, 1 = New, 2 = Compare; stays as you left it until Playnite closes
        private static int borderView = 1;

        private static string KindWord(ImageKind kind)
        {
            return kind == ImageKind.Icon ? "Header" : (kind == ImageKind.Cover ? "Cover" : "Background");
        }

        private bool ShowBatch(List<Change> changes)
        {
            var content = (FrameworkElement)XamlReader.Parse(BatchXaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            window.Title = Title;
            window.Content = content;
            window.Width = 1100;
            window.Height = 720;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "border-review-2");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var list = (ListBox)content.FindName("lstRows");
            var title = (TextBlock)content.FindName("txtTitle");
            var view = (System.Windows.Controls.Primitives.UniformGrid)content.FindName("pnlView");
            var host = (ContentControl)content.FindName("hostView");

            // one heading per game, then a clickable row for each of its pictures
            var map = new List<Change>(); // same order as the list; null for a heading
            Guid lastGame = Guid.Empty;
            foreach (var change in changes)
            {
                if (map.Count == 0 || lastGame != change.Game.Id)
                {
                    lastGame = change.Game.Id;
                    var heading = new TextBlock { Text = change.Game.Name, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 2, 2) };
                    heading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    list.Items.Add(new ListBoxItem { Content = heading, IsHitTestVisible = false, Focusable = false });
                    map.Add(null);
                }

                change.Box = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 8, 0) };
                var word = new TextBlock { Text = KindWord(change.Kind), VerticalAlignment = VerticalAlignment.Center };
                word.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent };
                row.Children.Add(change.Box);
                row.Children.Add(word);
                list.Items.Add(row);
                map.Add(change);
            }

            Func<string, Image, UIElement> pane = (text, image) =>
            {
                var box = new DockPanel { Margin = new Thickness(4) };
                var caption = new TextBlock { Text = text, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Center };
                caption.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                DockPanel.SetDock(caption, Dock.Top);
                box.Children.Add(caption);
                box.Children.Add(image);
                return box;
            };

            BitmapSource before = null;
            BitmapSource after = null;
            var wide = true; // headers and backgrounds are wide, so side by side stacks them
            Action draw = () =>
            {
                view.Children.Clear();
                Func<BitmapSource, Image> picture = source =>
                {
                    var image = new Image { Source = source, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                    return image;
                };
                if (borderView == 2)
                {
                    view.Rows = wide ? 2 : 1;
                    view.Columns = wide ? 1 : 2;
                    view.Children.Add(pane("Current", picture(before)));
                    view.Children.Add(pane("New", picture(after)));
                }
                else
                {
                    view.Rows = 1;
                    view.Columns = 1;
                    view.Children.Add(picture(borderView == 0 ? before : after));
                }
            };

            var lastIndex = -1;
            list.SelectionChanged += delegate
            {
                var index = list.SelectedIndex;
                if (index < 0)
                {
                    return;
                }

                if (map[index] == null)
                {
                    list.SelectedIndex = lastIndex >= 0 ? lastIndex : index + 1;
                    return;
                }

                lastIndex = index;
                var change = map[index];
                title.Text = change.Game.Name + " - " + KindWord(change.Kind);
                wide = change.Kind != ImageKind.Cover;
                before = null;
                after = null;
                try
                {
                    var path = FilePath(Current(change.Game, change.Kind));
                    if (path != null)
                    {
                        before = Load(path);
                        string problem;
                        var result = Build(path, change.Kind, out problem);
                        after = result == null ? before : ToBitmap(result);
                    }
                }
                catch (Exception)
                {
                    // leave the preview empty; the tick still works
                }

                draw();
            };

            host.Content = Ui.Segmented(new[] { "Current", "New", "Compare" }, borderView, i =>
            {
                borderView = i;
                if (before != null)
                {
                    draw();
                }
            });

            var all = changes.Select(c => c.Box).ToList();
            ListTools.Track(all, (TextBlock)content.FindName("txtCount"), (Button)content.FindName("btnOk"), "Apply");
            ((Button)content.FindName("btnAll")).Click += delegate { all.ForEach(b => b.IsChecked = true); };
            ((Button)content.FindName("btnNone")).Click += delegate { all.ForEach(b => b.IsChecked = false); };
            ((Button)content.FindName("btnOk")).Click += delegate { window.DialogResult = true; };
            list.SelectedIndex = 1;
            return window.ShowDialog() == true;
        }

        private static Image Thumb(BitmapSource source)
        {
            return new Image { Source = source, Width = 320, Height = 160, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 16, 0) };
        }

        // ------------------------------------------------------------ helpers

        private static double Radius(ImageKind kind)
        {
            return kind == ImageKind.Icon ? BorderPixels.IconRadius : 0;
        }

        private static Tuple<int, int> TargetSize(ImageKind kind)
        {
            if (kind == ImageKind.Cover)
            {
                return Tuple.Create(600, 900);
            }

            if (kind == ImageKind.Background)
            {
                return Tuple.Create(1920, 620);
            }

            return Tuple.Create(460, 215);
        }

        /// <summary>A background file as the builder should start with it (without its old frame); null if there is none or it can't be read.</summary>
        private static BitmapSource BuilderBackground(string path)
        {
            if (path == null)
            {
                return null;
            }

            try
            {
                var picture = Load(path);
                if (picture.PixelWidth == 1920 && picture.PixelHeight == 620 && BorderPixels.Inspect(ToPixels(picture), false) == BorderState.Done)
                {
                    return new CroppedBitmap(picture, new Int32Rect(2, 2, 1916, 616));
                }

                return picture;
            }
            catch (Exception)
            {
                return null; // unreadable: pick another in the builder
            }
        }

        private static string Current(Game game, ImageKind kind)
        {
            return kind == ImageKind.Icon ? game.Icon : (kind == ImageKind.Cover ? game.CoverImage : game.BackgroundImage);
        }

        /// <summary>The file behind a game's image, or null for none or a web address.</summary>
        private string FilePath(string value)
        {
            if (string.IsNullOrEmpty(value) || Util.IsUrl(value))
            {
                return null;
            }

            var path = System.IO.Path.IsPathRooted(value) ? value : api.Database.GetFullFilePath(value);
            return File.Exists(path) ? path : null;
        }

        internal static BitmapSource Load(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                // .ico files hold several sizes; take the biggest
                BitmapSource frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
                var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                converted.Freeze();
                return converted;
            }
        }

        private static Pixels ToPixels(BitmapSource source)
        {
            var bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var pixels = new Pixels(bgra.PixelWidth, bgra.PixelHeight);
            bgra.CopyPixels(pixels.Data, pixels.Width * 4, 0);
            return pixels;
        }

        private static BitmapSource ToBitmap(Pixels p)
        {
            var bitmap = BitmapSource.Create(p.Width, p.Height, 96, 96, PixelFormats.Bgra32, null, p.Data, p.Width * 4);
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>Cuts "crop" out of the picture and resizes it to width x height.</summary>
        private static Pixels Scale(BitmapSource source, Rect crop, int width, int height)
        {
            var x = Math.Max(0, (int)Math.Round(crop.X));
            var y = Math.Max(0, (int)Math.Round(crop.Y));
            var w = Math.Max(1, Math.Min(source.PixelWidth - x, (int)Math.Round(crop.Width)));
            var h = Math.Max(1, Math.Min(source.PixelHeight - y, (int)Math.Round(crop.Height)));
            var part = new CroppedBitmap(source, new Int32Rect(x, y, w, h));

            // The art fills the space inside the border, so nothing is covered by it.
            var inside = new Rect(BorderPixels.Border, BorderPixels.Border, width - 2 * BorderPixels.Border, height - 2 * BorderPixels.Border);
            var group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
            group.Children.Add(new ImageDrawing(part, inside));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawDrawing(group);
            }

            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            return ToPixels(target);
        }

        /// <summary>Puts a new picture on a game, keeping a copy of the old one.</summary>
        private void Save(Game game, ImageKind kind, Pixels picture, string readyFile, string stamp, bool markDone = true)
        {
            Util.Log("Saving " + kind + " for " + game.Name + (readyFile != null ? " from " + System.IO.Path.GetFileName(readyFile) : " (bordered)"));
            var current = api.Database.Games.Get(game.Id);
            if (current == null)
            {
                return;
            }

            var old = Current(current, kind);
            var oldPath = FilePath(old);
            if (oldPath != null)
            {
                var folder = System.IO.Path.Combine(backupDir, stamp);
                Directory.CreateDirectory(folder);
                File.Copy(oldPath, Util.FreePath(folder, Util.SafeFileName(current.Name) + " - " + kind, System.IO.Path.GetExtension(oldPath)));
            }

            var temp = Util.NewTempDir();
            try
            {
                var path = readyFile;
                if (path == null)
                {
                    // icons need see-through corners (PNG); covers and backgrounds are much smaller as JPG
                    BitmapEncoder encoder = kind == ImageKind.Icon
                        ? (BitmapEncoder)new PngBitmapEncoder()
                        : new JpegBitmapEncoder { QualityLevel = 95 };
                    path = System.IO.Path.Combine(temp, kind.ToString().ToLowerInvariant() + (kind == ImageKind.Icon ? ".png" : ".jpg"));
                    encoder.Frames.Add(BitmapFrame.Create(ToBitmap(picture)));
                    using (var stream = File.Create(path))
                    {
                        encoder.Save(stream);
                    }
                }

                var id = api.Database.AddFile(path, current.Id);
                if (kind == ImageKind.Icon)
                {
                    current.Icon = id;
                }
                else if (kind == ImageKind.Cover)
                {
                    current.CoverImage = id;
                }
                else
                {
                    current.BackgroundImage = id;
                }

                current.Modified = DateTime.Now;
                api.Database.Games.Update(current);
                if (markDone)
                {
                    ArtMarks.Set(current.Id, kind, true);
                }

                if (oldPath != null && !System.IO.Path.IsPathRooted(old) &&
                    old != current.Icon && old != current.CoverImage && old != current.BackgroundImage)
                {
                    api.Database.RemoveFile(old);
                }
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }
    }
}
