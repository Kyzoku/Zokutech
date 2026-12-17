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

        /// <summary>What has been chosen for one image type while the window is open.</summary>
        private class Choice
        {
            public BitmapSource Source;
            public string File;
            public string Label;
            public Rect Crop;
            public double Size;
            public bool Border;
        }

        private class Change
        {
            public Game Game;
            public ImageKind Kind;
            public BitmapSource Before;
            public BitmapSource After;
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

        // ------------------------------------------------------------ one image from a site or a file

        private const string FileXaml = @"
<Grid xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"" Width=""880"">
    <Grid.Resources>
        <Style x:Key=""Tile"" TargetType=""RadioButton"">
            <Setter Property=""Margin"" Value=""0,0,12,0""/>
            <Setter Property=""Cursor"" Value=""Hand""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""RadioButton"">
                        <Border x:Name=""frame"" BorderThickness=""2"" CornerRadius=""8"" Padding=""8"" BorderBrush=""#55FFFFFF"" Background=""#18FFFFFF"">
                            <ContentPresenter/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsChecked"" Value=""True"">
                                <Setter TargetName=""frame"" Property=""BorderBrush"" Value=""#1E90FF""/>
                                <Setter TargetName=""frame"" Property=""Background"" Value=""#801668C4""/>
                            </Trigger>
                            <Trigger Property=""IsMouseOver"" Value=""True"">
                                <Setter TargetName=""frame"" Property=""Background"" Value=""#30FFFFFF""/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Grid.Resources>
    <StackPanel>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtGame"" FontSize=""16"" FontWeight=""Bold"" TextWrapping=""Wrap""/>
        <UniformGrid Columns=""3"" Margin=""0,10,-12,0"">
            <RadioButton x:Name=""rdoIcon"" Style=""{StaticResource Tile}"" IsChecked=""True"">
                <StackPanel>
                    <Border Height=""64"" CornerRadius=""5"" Background=""#40000000"" ClipToBounds=""True"">
                        <Image x:Name=""imgTileIcon"" Stretch=""Uniform""/>
                    </Border>
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Icon (Header)"" FontWeight=""Bold"" Margin=""0,6,0,0""/>
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtTileIcon"" FontSize=""12"" Opacity=""0.8""/>
                </StackPanel>
            </RadioButton>
            <RadioButton x:Name=""rdoCover"" Style=""{StaticResource Tile}"">
                <StackPanel>
                    <Border Height=""64"" CornerRadius=""5"" Background=""#40000000"" ClipToBounds=""True"">
                        <Image x:Name=""imgTileCover"" Stretch=""Uniform""/>
                    </Border>
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Cover"" FontWeight=""Bold"" Margin=""0,6,0,0""/>
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtTileCover"" FontSize=""12"" Opacity=""0.8""/>
                </StackPanel>
            </RadioButton>
            <RadioButton x:Name=""rdoBackground"" Style=""{StaticResource Tile}"">
                <StackPanel>
                    <Border Height=""64"" CornerRadius=""5"" Background=""#40000000"" ClipToBounds=""True"">
                        <Image x:Name=""imgTileBackground"" Stretch=""Uniform""/>
                    </Border>
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Background"" FontWeight=""Bold"" Margin=""0,6,0,0""/>
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtTileBackground"" FontSize=""12"" Opacity=""0.8""/>
                </StackPanel>
            </RadioButton>
        </UniformGrid>
        <WrapPanel Margin=""0,12,0,0"">
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Get a picture from:"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
            <Button x:Name=""btnSteam"" Content=""Steam"" Padding=""12,4"" Margin=""0,0,8,0""/>
            <Button x:Name=""btnSgdb"" Content=""SteamGridDB"" Padding=""12,4"" Margin=""0,0,8,0""/>
            <Button x:Name=""btnOthers"" Content=""Other Sources"" Padding=""12,4"" Margin=""0,0,8,0""/>
            <Button x:Name=""btnFile"" Content=""File..."" Padding=""12,4"" Margin=""0,0,8,0""/>
            <Button x:Name=""btnBuild"" Content=""Build a Header..."" Padding=""12,4"" Margin=""0,0,8,0""/>
            <Button x:Name=""btnWeb"" Content=""Search the Web"" Padding=""12,4""
                    ToolTip=""Opens a Google image search for large pictures of this game in your browser. Copy or drag a picture you like back into this window.""/>
        </WrapPanel>
        <CheckBox x:Name=""chkBorder"" Content=""Add the border (untick for a picture that is already finished)"" IsChecked=""True"" Margin=""0,10,0,0""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtFile"" Margin=""0,8,0,4"" TextWrapping=""Wrap"" Text=""No picture chosen yet. You can also paste (Ctrl+V) or drop a picture anywhere in this window.""/>
        <StackPanel Orientation=""Horizontal"">
            <StackPanel Width=""600"">
                <Canvas x:Name=""cnvCrop"" Width=""600"" Height=""270"" Background=""#40000000"" ClipToBounds=""True""/>
                <DockPanel Margin=""0,8,0,0"">
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Crop size"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                    <Slider x:Name=""sldSize"" Minimum=""0.1"" Maximum=""1"" Value=""1""/>
                </DockPanel>
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Drag the box to move it."" Opacity=""0.7"" Margin=""0,4,0,0""/>
            </StackPanel>
            <StackPanel Width=""266"" Margin=""14,0,0,0"">
                <Border Background=""#808080"" Height=""270"" Padding=""8"">
                    <Image x:Name=""imgPreview"" Stretch=""Uniform"" StretchDirection=""DownOnly""/>
                </Border>
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Result"" Opacity=""0.7"" Margin=""0,8,0,0""/>
            </StackPanel>
        </StackPanel>
        <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,12,0,0"">
            <Button x:Name=""btnOk"" Content=""Save All Chosen"" Padding=""15,5"" Margin=""0,0,10,0"" IsEnabled=""False""/>
            <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
        </StackPanel>
    </StackPanel>
</Grid>";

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

        private void SetImage(Game game, string temp)
        {
            var kind = ImageKind.Icon;
            string file = null;
            BitmapSource source = null;
            Pixels result = null;
            var crop = new Rect();
            var scale = 1.0;
            var offset = new Point();
            var dragging = false;
            var last = new Point();
            var choices = new Dictionary<ImageKind, Choice>();
            var restoring = false; // the slider is being set from a remembered choice
            var box = new Rectangle
            {
                Stroke = Brushes.Yellow,
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(30, 255, 255, 0)),
                Cursor = Cursors.SizeAll
            };

            var content = Util.ShowXamlDialog(api, Title, FileXaml, root =>
            {
                var canvas = (Canvas)root.FindName("cnvCrop");
                var slider = (Slider)root.FindName("sldSize");
                var border = (CheckBox)root.FindName("chkBorder");
                var preview = (Image)root.FindName("imgPreview");
                var ok = (Button)root.FindName("btnOk");
                var label = (TextBlock)root.FindName("txtFile");
                ((TextBlock)root.FindName("txtGame")).Text = game.Name;

                Action place = () =>
                {
                    box.Width = crop.Width * scale;
                    box.Height = crop.Height * scale;
                    Canvas.SetLeft(box, offset.X + crop.X * scale);
                    Canvas.SetTop(box, offset.Y + crop.Y * scale);
                };

                Action render = () =>
                {
                    result = null;
                    preview.Source = null;
                    if (source != null && border.IsChecked == true)
                    {
                        var size = TargetSize(kind);
                        result = BorderPixels.Frame(Scale(source, crop, size.Item1, size.Item2), Radius(kind));
                        preview.Source = ToBitmap(result);
                    }
                    else if (source != null)
                    {
                        preview.Source = source;
                    }

                    ok.IsEnabled = source != null || choices.Count > 0;
                };

                // largest box of the right shape, then shrunk by the slider around the same center
                Action<bool> resize = recenter =>
                {
                    if (source == null)
                    {
                        return;
                    }

                    var size = TargetSize(kind);
                    var aspect = size.Item1 / (double)size.Item2;
                    var width = Math.Min(source.PixelWidth, source.PixelHeight * aspect) * slider.Value;
                    var height = width / aspect;
                    var centerX = recenter ? source.PixelWidth / 2.0 : crop.X + crop.Width / 2;
                    var centerY = recenter ? source.PixelHeight / 2.0 : crop.Y + crop.Height / 2;
                    crop = new Rect(
                        Math.Max(0, Math.Min(source.PixelWidth - width, centerX - width / 2)),
                        Math.Max(0, Math.Min(source.PixelHeight - height, centerY - height / 2)),
                        width, height);
                    place();
                };

                // the three tiles: the picture the game has now (or the new one), and a short status
                var tileKinds = new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
                var currentThumbs = new Dictionary<ImageKind, BitmapSource>();
                var newThumbs = new Dictionary<BitmapSource, BitmapSource>();
                Action updateTiles = () =>
                {
                    foreach (var tile in tileKinds)
                    {
                        var name = tile.ToString();
                        var image = (Image)root.FindName("imgTile" + name);
                        var status = (TextBlock)root.FindName("txtTile" + name);
                        Choice chosen;
                        if (choices.TryGetValue(tile, out chosen))
                        {
                            BitmapSource thumb;
                            if (!newThumbs.TryGetValue(chosen.Source, out thumb))
                            {
                                thumb = Small(chosen.Source);
                                newThumbs[chosen.Source] = thumb;
                            }

                            image.Source = thumb;
                        }
                        else
                        {
                            if (!currentThumbs.ContainsKey(tile))
                            {
                                BitmapSource thumb = null;
                                var path = FilePath(Current(game, tile));
                                if (path != null)
                                {
                                    try
                                    {
                                        thumb = Small(Load(path));
                                    }
                                    catch (Exception)
                                    {
                                        thumb = null;
                                    }
                                }

                                currentThumbs[tile] = thumb;
                            }

                            image.Source = currentThumbs[tile];
                        }

                        var editing = tile == kind;
                        status.Text = choices.ContainsKey(tile)
                            ? (editing ? "Editing now - new picture chosen" : "New picture chosen")
                            : (editing ? "Editing now" : "Unchanged");
                        status.Foreground = choices.ContainsKey(tile)
                            ? new SolidColorBrush(Color.FromRgb(0x6F, 0xD9, 0x8A))
                            : (root.TryFindResource("TextBrush") as Brush ?? Brushes.White);
                    }
                };

                // keeps what is on screen for the current type
                Action remember = () =>
                {
                    if (source != null)
                    {
                        choices[kind] = new Choice
                        {
                            Source = source,
                            File = file,
                            Label = label.Text,
                            Crop = crop,
                            Size = slider.Value,
                            Border = border.IsChecked == true
                        };
                        ok.IsEnabled = true;
                    }

                    updateTiles();
                };

                // draws the picture and crop box; a remembered crop is kept, a new picture starts centered
                Action<Choice> show = saved =>
                {
                    canvas.Children.Clear();
                    box.Visibility = border.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                    slider.IsEnabled = border.IsChecked == true;
                    if (source != null)
                    {
                        scale = Math.Min(canvas.Width / source.PixelWidth, canvas.Height / source.PixelHeight);
                        offset = new Point((canvas.Width - source.PixelWidth * scale) / 2, (canvas.Height - source.PixelHeight * scale) / 2);
                        var image = new Image
                        {
                            Source = source,
                            Width = source.PixelWidth * scale,
                            Height = source.PixelHeight * scale,
                            Stretch = Stretch.Fill
                        };
                        Canvas.SetLeft(image, offset.X);
                        Canvas.SetTop(image, offset.Y);
                        canvas.Children.Add(image);
                        canvas.Children.Add(box);
                        restoring = true;
                        slider.Value = saved == null ? 1 : saved.Size;
                        restoring = false;
                        if (saved == null)
                        {
                            resize(true);
                        }
                        else
                        {
                            crop = saved.Crop;
                            place();
                        }
                    }

                    render();
                };

                // a picture from anywhere ends up here
                Action<string, string> open = (chosen, from) =>
                {
                    try
                    {
                        source = Load(chosen);
                        file = chosen;
                        var size = TargetSize(kind);
                        label.Text = from + "  (" + source.PixelWidth + " x " + source.PixelHeight + ")" +
                                     (ImageSize.TooSmall(source.PixelWidth, source.PixelHeight, size.Item1, size.Item2)
                                         ? "  - smaller than " + size.Item1 + " x " + size.Item2 + ", so it will look blurry"
                                         : string.Empty);
                        show(null);
                        remember();
                    }
                    catch (Exception ex)
                    {
                        api.Dialogs.ShowErrorMessage("Windows couldn't read that picture. Save it as PNG or JPG and try again.\n\n" + ex.Message, Title);
                    }
                };

                // pasted or dropped pictures, and an image search in the browser
                var pasted = System.IO.Path.Combine(temp, "Pasted");
                Action<string> useDropped = chosen => open(chosen, chosen.StartsWith(pasted, StringComparison.OrdinalIgnoreCase)
                    ? "Pasted picture"
                    : System.IO.Path.GetFileName(chosen));
                Action<string> problem = text => api.Dialogs.ShowMessage(text, Title);
                ImageInput.AllowDrop(root, pasted, useDropped, problem);
                ImageInput.AllowPaste(root, pasted, useDropped, problem);
                ((Button)root.FindName("btnWeb")).Click += delegate { ImageInput.SearchWeb(game.Name, kind); };

                ((Button)root.FindName("btnFile")).Click += delegate
                {
                    var chosen = api.Dialogs.SelectFile("Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.ico");
                    if (!string.IsNullOrEmpty(chosen))
                    {
                        open(chosen, System.IO.Path.GetFileName(chosen));
                    }
                };

                // headers and covers: a logo on a background
                var build = (Button)root.FindName("btnBuild");
                build.Click += delegate
                {
                    // start from the background picked here, else the game's own (without its old frame)
                    Choice chosenBack;
                    BitmapSource start = null;
                    var cover = kind == ImageKind.Cover;
                    if (cover)
                    {
                        // a wide background makes a poor cover, so you pick one in the builder
                    }
                    else if (choices.TryGetValue(ImageKind.Background, out chosenBack))
                    {
                        start = chosenBack.Source;
                    }
                    else
                    {
                        start = BuilderBackground(FilePath(game.BackgroundImage));
                    }

                    var folder = System.IO.Path.Combine(temp, cover ? "BuiltCover" : "Header");
                    Directory.CreateDirectory(folder);
                    var made = HeaderBuilder.Build(api, sources, game, start, folder, cover);
                    if (made != null)
                    {
                        border.IsChecked = true;
                        open(made, cover ? "Built cover" : "Built header");
                    }
                };
                ((RadioButton)root.FindName("rdoIcon")).Checked += delegate
                {
                    build.IsEnabled = true;
                    build.Content = "Build a Header...";
                };
                ((RadioButton)root.FindName("rdoCover")).Checked += delegate
                {
                    build.IsEnabled = true;
                    build.Content = "Build a Cover...";
                };
                ((RadioButton)root.FindName("rdoBackground")).Checked += delegate { build.IsEnabled = false; };

                Action<string, ImageSite> online = (button, site) => ((Button)root.FindName(button)).Click += delegate
                {
                    if (!sources.IsReady(site))
                    {
                        sources.Setup(site);
                        if (!sources.IsReady(site))
                        {
                            return;
                        }
                    }

                    // a folder per type, so one download can't overwrite another
                    var folder = System.IO.Path.Combine(temp, kind.ToString());
                    Directory.CreateDirectory(folder);
                    var chosen = ImagePicker.Pick(api, sources, site, game, kind, folder);
                    if (chosen != null)
                    {
                        open(chosen, "From " + System.IO.Path.GetFileNameWithoutExtension(chosen));
                    }
                };
                online("btnSteam", ImageSite.Steam);
                online("btnSgdb", ImageSite.SteamGridDb);
                online("btnOthers", ImageSite.Others);

                Action<string, ImageKind> pick = (name, value) => ((RadioButton)root.FindName(name)).Checked += delegate
                {
                    remember();
                    kind = value;
                    Choice saved;
                    choices.TryGetValue(kind, out saved);
                    source = saved == null ? null : saved.Source;
                    file = saved == null ? null : saved.File;
                    label.Text = saved == null ? "No picture chosen yet." : saved.Label;
                    border.IsChecked = saved == null || saved.Border;
                    show(saved);
                    updateTiles();
                };
                pick("rdoIcon", ImageKind.Icon);
                pick("rdoCover", ImageKind.Cover);
                pick("rdoBackground", ImageKind.Background);
                border.Click += delegate
                {
                    show(null);
                    remember();
                };
                ((Button)root.FindName("btnOk")).Click += delegate { remember(); };
                updateTiles();

                slider.ValueChanged += delegate
                {
                    if (restoring)
                    {
                        return;
                    }

                    resize(false);
                    if (!dragging)
                    {
                        render();
                    }
                };

                box.MouseLeftButtonDown += (s, e) =>
                {
                    dragging = true;
                    last = e.GetPosition(canvas);
                    box.CaptureMouse();
                };
                box.MouseMove += (s, e) =>
                {
                    if (!dragging || source == null)
                    {
                        return;
                    }

                    var now = e.GetPosition(canvas);
                    crop.X = Math.Max(0, Math.Min(source.PixelWidth - crop.Width, crop.X + (now.X - last.X) / scale));
                    crop.Y = Math.Max(0, Math.Min(source.PixelHeight - crop.Height, crop.Y + (now.Y - last.Y) / scale));
                    last = now;
                    place();
                };
                box.MouseLeftButtonUp += delegate
                {
                    dragging = false;
                    box.ReleaseMouseCapture();
                    render();
                };

                if (startKind != ImageKind.Icon)
                {
                    ((RadioButton)root.FindName(startKind == ImageKind.Cover ? "rdoCover" : "rdoBackground")).IsChecked = true;
                }

                if (startBuild)
                {
                    var buildOnce = true;
                    root.Loaded += delegate
                    {
                        if (buildOnce)
                        {
                            buildOnce = false;
                            root.Dispatcher.BeginInvoke(new Action(() => build.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
                        }
                    };
                }
            });

            if (content == null || choices.Count == 0)
            {
                return;
            }

            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            var written = new List<string>();
            foreach (var pair in choices.OrderBy(c => c.Key))
            {
                var choice = pair.Value;
                if (choice.Border)
                {
                    var size = TargetSize(pair.Key);
                    var picture = BorderPixels.Frame(Scale(choice.Source, choice.Crop, size.Item1, size.Item2), Radius(pair.Key));
                    Save(game, pair.Key, picture, null, stamp);
                }
                else
                {
                    Save(game, pair.Key, null, choice.File, stamp);
                }

                written.Add(pair.Key.ToString());
            }

            Toast.Show(api, string.Join(", ", written.ToArray()) + " saved for " + game.Name + ".");
        }

        // ------------------------------------------------------------ what games already have

        private const string BatchXaml = @"
<DockPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
           xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" DockPanel.Dock=""Top"" Text=""Left: now. Right: after. Untick anything you don't want changed."" Margin=""0,0,0,8""/>
    <DockPanel DockPanel.Dock=""Top"" LastChildFill=""False"" Margin=""0,0,0,8"">
        <TextBlock x:Name=""txtCount"" Foreground=""{DynamicResource TextBrush}"" Opacity=""0.8"" VerticalAlignment=""Center""/>
        <Button x:Name=""btnNone"" DockPanel.Dock=""Right"" Content=""Deselect All"" Padding=""8,2"" Margin=""6,0,0,0""/>
        <Button x:Name=""btnAll"" DockPanel.Dock=""Right"" Content=""Select All"" Padding=""8,2""/>
    </DockPanel>
    <StackPanel DockPanel.Dock=""Bottom"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,12,0,0"">
        <Button x:Name=""btnOk"" Content=""Apply"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
    <ScrollViewer VerticalScrollBarVisibility=""Auto"" Background=""#40000000"">
        <StackPanel x:Name=""pnlRows"" Margin=""8""/>
    </ScrollViewer>
</DockPanel>";

        /// <summary>Gives the other copies of a game (same name, e.g. from another store) its images.</summary>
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
                                changes.Add(new Change { Game = game, Kind = kind, Before = Small(Load(path)), After = Small(ToBitmap(result)) });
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

        private bool ShowBatch(List<Change> changes)
        {
            var content = (FrameworkElement)XamlReader.Parse(BatchXaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            window.Title = Title;
            window.Content = content;
            window.Width = 760;
            window.Height = 700;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "border-review");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var rows = (StackPanel)content.FindName("pnlRows");
            foreach (var change in changes)
            {
                change.Box = new CheckBox
                {
                    IsChecked = true,
                    Content = change.Game.Name + " - " + change.Kind,
                    Margin = new Thickness(0, 8, 0, 4)
                };
                change.Box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                rows.Children.Add(change.Box);

                var pair = new StackPanel { Orientation = Orientation.Horizontal };
                pair.Children.Add(Thumb(change.Before));
                pair.Children.Add(Thumb(change.After));
                rows.Children.Add(pair);
            }

            var all = changes.Select(c => c.Box).ToList();
            ListTools.Track(all, (TextBlock)content.FindName("txtCount"), (Button)content.FindName("btnOk"), "Apply");
            ((Button)content.FindName("btnAll")).Click += delegate { all.ForEach(b => b.IsChecked = true); };
            ((Button)content.FindName("btnNone")).Click += delegate { all.ForEach(b => b.IsChecked = false); };
            ((Button)content.FindName("btnOk")).Click += delegate { window.DialogResult = true; };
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
