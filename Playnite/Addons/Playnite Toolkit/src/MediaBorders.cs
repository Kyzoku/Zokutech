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
            Webp.Init(dataPath);
            ArtMarks.MarkedDone = WhenDone;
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

            var kinds = new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
            var names = new[] { "Header", "Cover", "Background" };
            var kindBoxes = new List<CheckBox>();
            var pictures = new StackPanel();
            pictures.Children.Add(Ui.Bold("Images"));
            for (var i = 0; i < kinds.Length; i++)
            {
                var file = FilePath(Current(source, kinds[i]));
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                var small = new Image { Width = 84, Height = 40, Stretch = Stretch.Uniform, Margin = new Thickness(4, 0, 12, 0) };
                RenderOptions.SetBitmapScalingMode(small, BitmapScalingMode.HighQuality);
                try
                {
                    small.Source = file == null ? null : Load(file);
                }
                catch (Exception ex)
                {
                    Util.Log("Copy Images: couldn't show " + file + ": " + ex.Message);
                }

                line.Children.Add(small);
                var label = Ui.Text(file == null ? names[i] + " (none)" : names[i]);
                label.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(label);
                var box = new CheckBox { Content = line, IsChecked = file != null, IsEnabled = file != null, Margin = new Thickness(0, 10, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
                pictures.Children.Add(box);
                kindBoxes.Add(box);
            }

            var gameBoxes = new List<CheckBox>();
            var targets = new StackPanel();
            targets.Children.Add(Ui.Bold("Copy To"));
            foreach (var copy in copies)
            {
                var box = new CheckBox { Content = Ui.Text(copy.Name + " (" + SourceName(copy) + ")"), IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
                targets.Children.Add(box);
                gameBoxes.Add(box);
            }

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.Children.Add(Dlg.Tile(pictures, new Thickness(14, 12, 14, 14)));
            var right = Dlg.Tile(PageParts.Scroll(targets), new Thickness(14, 12, 14, 14));
            right.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(right, 1);
            body.Children.Add(right);

            var ok = new Button { Content = "Copy", Tag = Look.Primary };
            Action usable = () => ok.IsEnabled = kindBoxes.Any(b => b.IsChecked == true) && gameBoxes.Any(b => b.IsChecked == true);
            foreach (var box in kindBoxes.Concat(gameBoxes))
            {
                box.Checked += delegate { usable(); };
                box.Unchecked += delegate { usable(); };
            }

            usable();
            var window = Dlg.Shell(api, "Copy Images to Other Copies", "From " + source.Name + " (" + SourceName(source) + ")", body, null, ok, new Button { Content = "Cancel", IsCancel = true });
            window.Width = 640;
            window.MaxHeight = SystemParameters.WorkArea.Height * 0.85;
            window.SizeToContent = SizeToContent.Height;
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
                    Dlg.Say(api, "Nothing to Change", summary);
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
                Dlg.Say(api, "Images Changed", count + " image(s) changed, " + summary + "\n\nThe old pictures are in:\n" + backupDir);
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

        // 0 = Before, 1 = After, 2 = Side by Side; stays as you left it until Playnite closes
        private static int borderView = 1;

        private static string KindWord(ImageKind kind)
        {
            return kind == ImageKind.Icon ? "Header" : (kind == ImageKind.Cover ? "Cover" : "Background");
        }

        private bool ShowBatch(List<Change> changes)
        {
            // one entry per game, with a line for each of its pictures: the box ticks it, the word shows it
            var list = Dlg.Rows(new ListBox());
            list.ItemContainerStyle = EditorParts.GameRowStyle();
            list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            var words = new Dictionary<Change, TextBlock>();
            var title = Ui.Bold(string.Empty);
            title.VerticalAlignment = VerticalAlignment.Center;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.TextWrapping = TextWrapping.NoWrap;
            var view = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };

            Func<string, BitmapSource, UIElement> pane = (text, source) =>
            {
                var box = new DockPanel { Margin = new Thickness(4) };
                var caption = Ui.Muted(text);
                caption.Margin = new Thickness(0, 0, 0, 6);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                DockPanel.SetDock(caption, Dock.Top);
                box.Children.Add(caption);
                var image = new Image { Source = source, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                box.Children.Add(image);
                return box;
            };

            Change shown = null;
            BitmapSource before = null;
            BitmapSource after = null;
            Action draw = () =>
            {
                view.Children.Clear();
                if (before == null)
                {
                    return;
                }

                var both = borderView == 2;
                var wide = shown.Kind != ImageKind.Cover; // headers and backgrounds are wide, so side by side stacks them
                view.Rows = both && wide ? 2 : 1;
                view.Columns = both && !wide ? 2 : 1;
                if (borderView != 1)
                {
                    view.Children.Add(pane("Before", before));
                }

                if (borderView != 0)
                {
                    view.Children.Add(pane("After", after));
                }
            };
            Action<Change> show = change =>
            {
                shown = change;
                foreach (var pair in words)
                {
                    pair.Value.FontWeight = pair.Key == change ? FontWeights.Bold : FontWeights.Normal;
                }

                title.Text = change.Game.Name + " \u00B7 " + KindWord(change.Kind);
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
                catch (Exception ex)
                {
                    Util.Log("Border review: couldn't show a picture of " + change.Game.Name + ": " + ex.Message); // the tick still works
                }

                draw();
            };

            Change wanted = null; // the picture whose line was clicked, shown together with its game
            foreach (var one in changes.GroupBy(c => c.Game.Id))
            {
                var group = one.ToList();
                var entry = new StackPanel();
                var name = Ui.Text(group[0].Game.Name);
                name.FontWeight = FontWeights.SemiBold;
                entry.Children.Add(name);
                var row = new ListBoxItem { Content = entry, Tag = group };
                foreach (var each in group)
                {
                    var change = each;
                    Action open = () =>
                    {
                        if (row.IsSelected)
                        {
                            show(change);
                            return;
                        }

                        wanted = change;
                        row.IsSelected = true;
                        wanted = null;
                    };
                    change.Box = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
                    change.Box.Click += delegate { open(); };
                    var word = Ui.Text(KindWord(change.Kind));
                    word.VerticalAlignment = VerticalAlignment.Center;
                    words[change] = word;
                    var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
                    line.Children.Add(change.Box);
                    line.Children.Add(word);
                    line.MouseLeftButtonUp += delegate { open(); };
                    entry.Children.Add(line);
                }

                list.Items.Add(row);
            }

            list.SelectionChanged += delegate
            {
                var picked = list.SelectedItem as ListBoxItem;
                if (picked != null)
                {
                    show(wanted ?? ((List<Change>)picked.Tag)[0]);
                }
            };

            var ok = new Button { Tag = Look.Primary };
            var all = changes.Select(c => c.Box).ToList();
            var tally = Ui.Muted(string.Empty);
            tally.VerticalAlignment = VerticalAlignment.Center;
            ListTools.Track(all, tally, ok, "Apply");
            var left = new DockPanel();
            var bar = EditorParts.TickBar(tally, all);
            DockPanel.SetDock(bar, Dock.Top);
            left.Children.Add(bar);
            left.Children.Add(list);

            var choice = Ui.Segmented(new[] { "Before", "After", "Side by Side" }, borderView, i =>
            {
                borderView = i;
                draw();
            });
            DockPanel.SetDock(choice, Dock.Right);
            var head = new DockPanel();
            head.Children.Add(choice);
            head.Children.Add(title);
            DockPanel.SetDock(head, Dock.Top);
            var right = new DockPanel();
            right.Children.Add(head);
            right.Children.Add(view);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(282) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            var listTile = Dlg.Tile(left, new Thickness(8, 10, 8, 8));
            listTile.Margin = new Thickness(0, 0, 14, 0);
            var viewTile = Dlg.Tile(right, new Thickness(14, 12, 14, 12));
            Grid.SetColumn(viewTile, 1);
            body.Children.Add(listTile);
            body.Children.Add(viewTile);

            var window = Dlg.Shell(api, "Add or Fix Image Borders", "Click a picture's name to see it. Untick anything you don't want changed.", body, null,
                ok, new Button { Content = "Cancel", IsCancel = true });
            ok.Click += delegate { window.DialogResult = true; };
            window.Width = 1100;
            window.Height = 720;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "border-review-2");
            list.SelectedIndex = 0;
            return window.ShowDialog() == true;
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
            // Windows only reads WebP with an extension from the Store, and not every file
            if (Webp.Is(path))
            {
                try
                {
                    return ToBitmap(FromWebp(path));
                }
                catch (Exception ex)
                {
                    Util.Log("WebP: couldn't read " + path + ", so Windows tries: " + ex.Message);
                }
            }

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

        /// <summary>A picture at most "width" wide.</summary>
        internal static BitmapSource Shrink(Pixels picture, double width)
        {
            var source = ToBitmap(picture);
            if (source.PixelWidth <= width)
            {
                return source;
            }

            var factor = width / source.PixelWidth;
            var small = new CachedBitmap(new TransformedBitmap(source, new ScaleTransform(factor, factor)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            small.Freeze();
            return small;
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
                var path = readyFile == null ? WritePicture(picture, kind, temp) : ForLibrary(readyFile, kind, temp);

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
