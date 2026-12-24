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
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>The Set Image window: one window to pick a picture or build one from a logo, for the header, cover and background.</summary>
    internal partial class MediaBorders
    {
        private const string EditorXaml = @"
<Grid xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""14"">
    <Grid.Resources>
        <Style x:Key=""Tile"" TargetType=""RadioButton"">
            <Setter Property=""Margin"" Value=""0,0,14,0""/>
            <Setter Property=""Cursor"" Value=""Hand""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""RadioButton"">
                        <Border x:Name=""frame"" BorderThickness=""2"" CornerRadius=""10"" Padding=""8,6"" BorderBrush=""@TILEBORDER@"" Background=""@TILE@"">
                            <ContentPresenter/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsChecked"" Value=""True"">
                                <Setter TargetName=""frame"" Property=""BorderBrush"" Value=""@ACCENT@""/>
                                <Setter TargetName=""frame"" Property=""Background"" Value=""@TINT@""/>
                            </Trigger>
                            <Trigger Property=""IsMouseOver"" Value=""True"">
                                <Setter TargetName=""frame"" Property=""Background"" Value=""@TILEHOVER@""/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key=""Switch"" TargetType=""CheckBox"">
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""CheckBox"">
                        <Border x:Name=""track"" Width=""38"" Height=""20"" CornerRadius=""10"" Background=""@CONTROL@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"">
                            <Ellipse x:Name=""thumb"" Width=""14"" Height=""14"" Fill=""@MUTED@"" HorizontalAlignment=""Left"" Margin=""2,0,0,0""/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsChecked"" Value=""True"">
                                <Setter TargetName=""track"" Property=""Background"" Value=""@MENUHOVER@""/>
                                <Setter TargetName=""track"" Property=""BorderBrush"" Value=""@TILEBORDER@""/>
                                <Setter TargetName=""thumb"" Property=""HorizontalAlignment"" Value=""Right""/>
                                <Setter TargetName=""thumb"" Property=""Margin"" Value=""0,0,2,0""/>
                                <Setter TargetName=""thumb"" Property=""Fill"" Value=""White""/>
                            </Trigger>
                            <Trigger Property=""IsEnabled"" Value=""False"">
                                <Setter Property=""Opacity"" Value=""0.4""/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Grid.Resources>
    <Grid.RowDefinitions>
        <RowDefinition Height=""Auto""/>
        <RowDefinition Height=""Auto""/>
        <RowDefinition Height=""Auto""/>
        <RowDefinition Height=""*""/>
        <RowDefinition Height=""Auto""/>
    </Grid.RowDefinitions>
    <DockPanel>
        <TextBlock Foreground=""@MUTED@"" FontSize=""12"" DockPanel.Dock=""Right"" Text=""Ctrl+V or drop a picture anywhere"" VerticalAlignment=""Center"" Margin=""14,0,0,0""/>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtGame"" FontSize=""18"" FontWeight=""SemiBold"" TextTrimming=""CharacterEllipsis""/>
    </DockPanel>
        <UniformGrid Grid.Row=""1"" Columns=""3"" Margin=""0,12,-14,0"">
            <RadioButton x:Name=""rdoIcon"" Style=""{StaticResource Tile}"" IsChecked=""True"">
                <DockPanel>
                    <Border DockPanel.Dock=""Left"" Width=""84"" Height=""38"" Margin=""0,0,10,0"">
                        <Image x:Name=""imgTileIcon"" Stretch=""Uniform""/>
                    </Border>
                    <StackPanel VerticalAlignment=""Center"">
                        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Header"" FontWeight=""Bold""/>
                        <Border x:Name=""bdrTileIcon"" CornerRadius=""9"" Padding=""8,1"" Margin=""0,3,0,0"" HorizontalAlignment=""Left"" Background=""#33FFFFFF"">
                            <TextBlock x:Name=""txtTileIcon"" FontSize=""11"" Foreground=""White""/>
                        </Border>
                    </StackPanel>
                </DockPanel>
            </RadioButton>
            <RadioButton x:Name=""rdoCover"" Style=""{StaticResource Tile}"">
                <DockPanel>
                    <Border DockPanel.Dock=""Left"" Width=""84"" Height=""38"" Margin=""0,0,10,0"">
                        <Image x:Name=""imgTileCover"" Stretch=""Uniform""/>
                    </Border>
                    <StackPanel VerticalAlignment=""Center"">
                        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Cover"" FontWeight=""Bold""/>
                        <Border x:Name=""bdrTileCover"" CornerRadius=""9"" Padding=""8,1"" Margin=""0,3,0,0"" HorizontalAlignment=""Left"" Background=""#33FFFFFF"">
                            <TextBlock x:Name=""txtTileCover"" FontSize=""11"" Foreground=""White""/>
                        </Border>
                    </StackPanel>
                </DockPanel>
            </RadioButton>
            <RadioButton x:Name=""rdoBackground"" Style=""{StaticResource Tile}"">
                <DockPanel>
                    <Border DockPanel.Dock=""Left"" Width=""84"" Height=""38"" Margin=""0,0,10,0"">
                        <Image x:Name=""imgTileBackground"" Stretch=""Uniform""/>
                    </Border>
                    <StackPanel VerticalAlignment=""Center"">
                        <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Background"" FontWeight=""Bold""/>
                        <Border x:Name=""bdrTileBackground"" CornerRadius=""9"" Padding=""8,1"" Margin=""0,3,0,0"" HorizontalAlignment=""Left"" Background=""#33FFFFFF"">
                            <TextBlock x:Name=""txtTileBackground"" FontSize=""11"" Foreground=""White""/>
                        </Border>
                    </StackPanel>
                </DockPanel>
            </RadioButton>
        </UniformGrid>
    <DockPanel Grid.Row=""2"" Margin=""0,14,0,0"" MinHeight=""32"">
        <ContentControl x:Name=""hostExtra"" Focusable=""False"" DockPanel.Dock=""Right"" VerticalAlignment=""Center""/>
        <ContentControl x:Name=""hostMode"" Focusable=""False"" HorizontalAlignment=""Left"" VerticalAlignment=""Center""/>
    </DockPanel>
    <ContentControl x:Name=""hostBody"" Focusable=""False"" Grid.Row=""3"" Margin=""0,14,0,14""
                    HorizontalContentAlignment=""Stretch"" VerticalContentAlignment=""Stretch""/>
    <DockPanel Grid.Row=""4"">
        <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"">
            <StackPanel x:Name=""pnlCopies"" Orientation=""Horizontal"" VerticalAlignment=""Center"" Margin=""0,0,22,0"" Visibility=""Collapsed"">
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Apply to Copies"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
                <CheckBox x:Name=""chkCopies"" Style=""{StaticResource Switch}"" IsChecked=""True"" Cursor=""Hand"" VerticalAlignment=""Center""/>
            </StackPanel>
            <Button x:Name=""btnSave"" Tag=""Primary"" Content=""Save New Pictures"" Padding=""15,5"" Margin=""0,0,8,0"" IsEnabled=""False""
                    ToolTip=""Saves every new picture chosen here and marks it done.""/>
            <Button Content=""Close"" IsCancel=""True"" Padding=""15,5""
                    ToolTip=""New pictures you haven't saved are discarded. Marks stay.""/>
        </StackPanel>
        <StackPanel Orientation=""Horizontal"">
            <Button x:Name=""btnDone"" Content=""Mark Done"" Padding=""15,5"" Margin=""0,0,8,0""/>
            <Button x:Name=""btnNeeds"" Content=""Needs Work"" Padding=""15,5""/>
        </StackPanel>
    </DockPanel>
</Grid>";

        /// <summary>A picture ready to be saved: cut to shape with the border, or the file as it is.</summary>
        private class Ready
        {
            public Pixels Picture;
            public string File;
        }

        /// <summary>Pick a Picture for one kind: the picture with its crop box, the strip and the crop controls.</summary>
        private class PickView
        {
            private readonly ImageKind kind;
            private readonly BitmapSource current;
            private readonly Tuple<int, int> size;
            private readonly double aspect;
            private readonly Grid host = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
            private readonly Canvas canvas = new Canvas();
            private readonly Image picture = new Image { Stretch = Stretch.Fill };
            private readonly System.Windows.Shapes.Path shade = new System.Windows.Shapes.Path { IsHitTestVisible = false };
            private readonly Rectangle box = new Rectangle { StrokeThickness = 2, Fill = Brushes.Transparent, Cursor = Cursors.SizeAll };
            private readonly Rectangle[] grips;
            private readonly TextBlock hint = Ui.Muted(string.Empty);
            private readonly TextBlock info = Ui.Muted(string.Empty);
            private readonly Image result = new Image { Stretch = Stretch.Uniform };
            private readonly Slider slider = new Slider { Minimum = 0.1, Maximum = 1, Value = 1, VerticalAlignment = VerticalAlignment.Center };
            private readonly CheckBox border;
            private readonly PictureStrip strip;
            private BitmapSource source;
            private string file;
            private Rect crop;
            private double scale = 1;
            private Point offset;
            private bool settling; // the slider or switch is being set by the code

            public readonly FrameworkElement Root;

            /// <summary>The user chose a picture or changed how it is cut.</summary>
            public Action Changed;

            public PickView(IPlayniteAPI api, ImageSources sources, Game game, ImageKind kind, BitmapSource current, string temp)
            {
                this.kind = kind;
                this.current = current;
                size = TargetSize(kind);
                aspect = size.Item1 / (double)size.Item2;

                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                RenderOptions.SetBitmapScalingMode(result, BitmapScalingMode.HighQuality);
                shade.Fill = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0));
                box.Stroke = Tk.AccentBrush;
                canvas.Children.Add(picture);
                canvas.Children.Add(shade);
                canvas.Children.Add(box);
                grips = EditorParts.Grips(canvas);
                host.Children.Add(canvas);
                host.SizeChanged += delegate { Place(); };
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                hint.Margin = new Thickness(0, 8, 0, 0);
                var stage = new DockPanel();
                DockPanel.SetDock(hint, Dock.Bottom);
                stage.Children.Add(hint);
                stage.Children.Add(host);

                var controls = new StackPanel();
                var heading = Ui.Bold("Crop");
                controls.Children.Add(heading);
                var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var label = Ui.Text("Crop Size");
                label.Width = 100;
                label.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(label);
                row.Children.Add(slider);
                controls.Children.Add(row);
                border = Ui.Switch(true, on =>
                {
                    if (!settling)
                    {
                        Render();
                        Place();
                        Tell();
                    }

                    return on;
                });
                var borderRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false, ToolTip = "Adds the 2px black border. Turn it off for a picture that is already finished." };
                DockPanel.SetDock(border, Dock.Right);
                borderRow.Children.Add(Ui.Text("Add Border"));
                borderRow.Children.Add(border);
                controls.Children.Add(borderRow);
                info.TextWrapping = TextWrapping.Wrap;
                info.Margin = new Thickness(0, 14, 0, 0);
                controls.Children.Add(info);

                strip = new PictureStrip(api, sources, game, temp, kind == ImageKind.Cover,
                    new List<StripTab> { HeaderBuilder.ReadyMade(sources, kind, (path, from) => Open(api, path, "From " + from)) });
                Root = EditorParts.Arrange(kind == ImageKind.Cover, stage, EditorParts.Real(kind, result, current, false), strip.Root,
                    new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
                Sliders.Enhance(Root);

                slider.ValueChanged += delegate
                {
                    if (settling || source == null)
                    {
                        return;
                    }

                    var width = MaxWidth() * slider.Value;
                    var middle = new Point(crop.X + crop.Width / 2, crop.Y + crop.Height / 2);
                    crop = Inside(middle.X - width / 2, middle.Y - width / aspect / 2, width);
                    Place();
                    Render();
                    Tell();
                };
                HookMouse();
                Show();
            }

            public bool HasPicture
            {
                get { return source != null; }
            }

            public BitmapSource Source
            {
                get { return source; }
            }

            public void Start()
            {
                strip.Start(0);
            }

            public void Close()
            {
                strip.Close();
            }

            /// <summary>A pasted, dropped or chosen file.</summary>
            public void Take(IPlayniteAPI api, string path, string from)
            {
                strip.Unmark(0);
                Open(api, path, from);
            }

            /// <summary>Shows what the builder made, without counting it as a choice made here.</summary>
            public void ShowBuilt(string path)
            {
                source = Load(path);
                file = path;
                strip.Unmark(0);
                settling = true;
                border.IsChecked = true;
                settling = false;
                info.Text = "Built with a logo.";
                info.Foreground = Tk.MutedBrush;
                Whole();
                Show();
            }

            public Ready Finish()
            {
                return border.IsChecked == true
                    ? new Ready { Picture = BorderPixels.Frame(Scale(source, crop, size.Item1, size.Item2), Radius(kind)) }
                    : new Ready { File = file };
            }

            private void Open(IPlayniteAPI api, string path, string from)
            {
                try
                {
                    var opened = Load(path);
                    source = opened;
                    file = path;
                    var small = ImageSize.TooSmall(source.PixelWidth, source.PixelHeight, size.Item1, size.Item2);
                    info.Text = from + ", " + ImageSize.Text(source.PixelWidth, source.PixelHeight) +
                        (small ? ". Smaller than " + ImageSize.Text(size.Item1, size.Item2) + ", so it will look blurry." : ".");
                    info.Foreground = small ? new SolidColorBrush(Ui.Warn) : Tk.MutedBrush;
                    Util.Log("Set Image: picture for " + kind + ": " + from + " (" + source.PixelWidth + " x " + source.PixelHeight + ")");
                    Whole();
                    Show();
                    Tell();
                }
                catch (Exception ex)
                {
                    api.Dialogs.ShowErrorMessage("Windows couldn't read that picture. Save it as PNG or JPG and try again.\n\n" + ex.Message, Title);
                }
            }

            private void Tell()
            {
                if (source != null && Changed != null)
                {
                    Changed();
                }
            }

            private double MaxWidth()
            {
                return Math.Min(source.PixelWidth, source.PixelHeight * aspect);
            }

            private Rect Inside(double x, double y, double width)
            {
                var height = width / aspect;
                return new Rect(Math.Max(0, Math.Min(source.PixelWidth - width, x)), Math.Max(0, Math.Min(source.PixelHeight - height, y)), width, height);
            }

            /// <summary>The largest crop box, in the middle.</summary>
            private void Whole()
            {
                var width = MaxWidth();
                crop = Inside((source.PixelWidth - width) / 2, (source.PixelHeight - width / aspect) / 2, width);
                settling = true;
                slider.Value = 1;
                settling = false;
            }

            private void Show()
            {
                picture.Source = source ?? current;
                hint.Text = source != null ? "Drag the box to move it, drag a corner to resize."
                    : current != null ? "This is the current picture. Pick a new one from the pictures shown, or paste one."
                    : "No picture yet. Pick one from the pictures shown, or paste one.";
                Place();
                Render();
            }

            /// <summary>Fits the picture and the crop box into the space there is.</summary>
            private void Place()
            {
                var shown = source ?? current;
                var cutting = source != null && border.IsChecked == true;
                slider.IsEnabled = cutting;
                border.IsEnabled = source != null;
                box.Visibility = shade.Visibility = cutting ? Visibility.Visible : Visibility.Collapsed;
                foreach (var grip in grips)
                {
                    grip.Visibility = box.Visibility;
                }

                if (shown == null || host.ActualWidth < 20 || host.ActualHeight < 20)
                {
                    return;
                }

                // a little room around it, so the corner handles aren't cut off
                var room = new Size(host.ActualWidth - 14, host.ActualHeight - 14);
                scale = Math.Min(room.Width / shown.PixelWidth, room.Height / shown.PixelHeight);
                offset = new Point((host.ActualWidth - shown.PixelWidth * scale) / 2, (host.ActualHeight - shown.PixelHeight * scale) / 2);
                picture.Width = shown.PixelWidth * scale;
                picture.Height = shown.PixelHeight * scale;
                Canvas.SetLeft(picture, offset.X);
                Canvas.SetTop(picture, offset.Y);
                if (!cutting)
                {
                    return;
                }

                var r = new Rect(offset.X + crop.X * scale, offset.Y + crop.Y * scale, crop.Width * scale, crop.Height * scale);
                box.Width = r.Width;
                box.Height = r.Height;
                Canvas.SetLeft(box, r.X);
                Canvas.SetTop(box, r.Y);
                EditorParts.PlaceGrips(grips, r);
                var hole = new GeometryGroup { FillRule = FillRule.EvenOdd };
                hole.Children.Add(new RectangleGeometry(new Rect(offset.X, offset.Y, picture.Width, picture.Height)));
                hole.Children.Add(new RectangleGeometry(r));
                shade.Data = hole;
            }

            /// <summary>Draws the picture as it will be saved.</summary>
            private void Render()
            {
                result.Source = source == null ? null
                    : border.IsChecked == true ? ToBitmap(BorderPixels.Frame(Scale(source, crop, size.Item1, size.Item2), Radius(kind)))
                    : source;
            }

            private void HookMouse()
            {
                var last = new Point();
                box.MouseLeftButtonDown += (s, e) =>
                {
                    last = e.GetPosition(host);
                    box.CaptureMouse();
                };
                box.MouseMove += (s, e) =>
                {
                    if (!box.IsMouseCaptured || source == null)
                    {
                        return;
                    }

                    var now = e.GetPosition(host);
                    crop = Inside(crop.X + (now.X - last.X) / scale, crop.Y + (now.Y - last.Y) / scale, crop.Width);
                    last = now;
                    Place();
                };
                var before = new Rect();
                box.PreviewMouseLeftButtonDown += delegate { before = crop; };
                box.MouseLeftButtonUp += delegate
                {
                    box.ReleaseMouseCapture();
                    if (before != crop)
                    {
                        Render();
                        Tell();
                    }
                };

                for (var i = 0; i < 4; i++)
                {
                    var grip = grips[i];
                    var right = i % 2 == 1;
                    var low = i >= 2;
                    var fixedAt = new Point();
                    var start = new Rect();
                    grip.MouseLeftButtonDown += (s, e) =>
                    {
                        start = crop;
                        fixedAt = new Point(right ? crop.Left : crop.Right, low ? crop.Top : crop.Bottom);
                        grip.CaptureMouse();
                        e.Handled = true;
                    };
                    grip.MouseMove += (s, e) =>
                    {
                        if (!grip.IsMouseCaptured || source == null)
                        {
                            return;
                        }

                        var at = e.GetPosition(host);
                        var x = (at.X - offset.X) / scale;
                        var y = (at.Y - offset.Y) / scale;
                        // the opposite corner stays; the box keeps its shape and stays inside the picture
                        var width = Math.Max(right ? x - fixedAt.X : fixedAt.X - x, (low ? y - fixedAt.Y : fixedAt.Y - y) * aspect);
                        var room = Math.Min(right ? source.PixelWidth - fixedAt.X : fixedAt.X, (low ? source.PixelHeight - fixedAt.Y : fixedAt.Y) * aspect);
                        width = Math.Max(MaxWidth() * slider.Minimum, Math.Min(room, width));
                        crop = Inside(right ? fixedAt.X : fixedAt.X - width, low ? fixedAt.Y : fixedAt.Y - width / aspect, width);
                        settling = true;
                        slider.Value = width / MaxWidth();
                        settling = false;
                        Place();
                    };
                    grip.MouseLeftButtonUp += delegate
                    {
                        grip.ReleaseMouseCapture();
                        if (start != crop)
                        {
                            Render();
                            Tell();
                        }
                    };
                }
            }
        }

        private void SetImage(Game game, string temp)
        {
            var root = (FrameworkElement)XamlReader.Parse(Tk.Fill(EditorXaml));
            Dlg.Dress(root);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            window.Title = "Set Image";
            window.Content = root;
            window.SizeToContent = SizeToContent.Manual;
            window.ResizeMode = ResizeMode.CanResize;
            var screen = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(1080, screen.Width - 40);
            window.MinHeight = Math.Min(680, screen.Height - 40);
            window.Width = Math.Min(1240, screen.Width - 40);
            window.Height = Math.Min(910, screen.Height - 40);
            WindowSize.Keep(window, "set-image");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var kind = startKind;
            var building = false; // the open mode
            var wantsBuild = startBuild; // the mode last clicked, kept when switching between header and cover
            var picks = new Dictionary<ImageKind, PickView>();
            var builders = new Dictionary<ImageKind, BuilderView>();
            var fromBuild = new HashSet<ImageKind>(); // the new picture of these kinds is the built one
            var chosen = new HashSet<ImageKind>(); // the new picture of these kinds was picked
            var sameName = SameNameCopies(game);
            var hostBody = (ContentControl)root.FindName("hostBody");
            var hostExtra = (ContentControl)root.FindName("hostExtra");
            var hostMode = (ContentControl)root.FindName("hostMode");
            var save = (Button)root.FindName("btnSave");
            var doneButton = (Button)root.FindName("btnDone");
            var needsButton = (Button)root.FindName("btnNeeds");
            var copiesBox = (CheckBox)root.FindName("chkCopies");
            var chips = new WrapPanel();
            ((TextBlock)root.FindName("txtGame")).Text = game.Name;
            if (sameName.Count > 0)
            {
                var copiesPanel = (FrameworkElement)root.FindName("pnlCopies");
                copiesPanel.Visibility = Visibility.Visible;
                copiesBox.IsChecked = applyToCopies;
                copiesPanel.ToolTip = "Also saves new pictures and marks for the other copies: " + string.Join(", ", sameName.Select(twin => SourceName(twin)).ToArray()) + ".";
                copiesBox.Click += delegate { applyToCopies = copiesBox.IsChecked == true; };
            }

            // ---- what the game has now
            var currentFull = new Dictionary<ImageKind, BitmapSource>();
            var borderNote = new Dictionary<ImageKind, string>();
            Func<ImageKind, BitmapSource> currentPicture = k =>
            {
                BitmapSource got;
                if (currentFull.TryGetValue(k, out got))
                {
                    return got;
                }

                var path = FilePath(Current(game, k));
                if (path != null)
                {
                    try
                    {
                        got = Load(path);
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Set Image: couldn't read the current " + k + " of " + game.Name + ": " + ex.Message);
                    }
                }

                currentFull[k] = got;
                return got;
            };
            Func<ImageKind, string> markWord = k => ArtMarks.IsDone(game.Id, k) ? "Done" : (ArtMarks.NeedsWork(game.Id, k) ? "Needs Work" : "Not Done");
            Func<int, Brush> tone = t => new SolidColorBrush(t == 1 ? Color.FromRgb(0x2E, 0x7D, 0x4F) : (t == 2 ? Color.FromRgb(0xC9, 0x6A, 0x12) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
            Func<ImageKind, bool> isNew = k => fromBuild.Contains(k) || chosen.Contains(k);

            // small coloured chips about the picture the game has now: size, border, mark
            Action<string, int> addChip = (text, t) => chips.Children.Add(new Border
            {
                Child = new TextBlock { Text = text, FontSize = 12, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(6, 0, 0, 0),
                Background = tone(t)
            });
            Action updateChips = () =>
            {
                chips.Children.Clear();
                var pic = currentPicture(kind);
                if (pic == null)
                {
                    addChip("No Picture Yet", 0);
                    return;
                }

                string note;
                if (!borderNote.TryGetValue(kind, out note))
                {
                    var want = TargetSize(kind);
                    if (pic.PixelWidth != want.Item1 || pic.PixelHeight != want.Item2)
                    {
                        note = "Wrong Size (Needs " + want.Item1 + " x " + want.Item2 + ")";
                    }
                    else
                    {
                        var found = BorderPixels.Inspect(ToPixels(pic), kind == ImageKind.Icon);
                        note = found == BorderState.Done ? "Border OK" : (found == BorderState.OldCorners ? "Corners Need Repair" : "No Border");
                    }

                    borderNote[kind] = note;
                }

                var title = Ui.Muted("Current");
                title.VerticalAlignment = VerticalAlignment.Center;
                chips.Children.Add(title);
                addChip(pic.PixelWidth + " x " + pic.PixelHeight, 0);
                addChip(note, note == "Border OK" ? 1 : 2);
                var mark = markWord(kind);
                addChip(mark, mark == "Done" ? 1 : (mark == "Needs Work" ? 2 : 0));
            };

            // ---- the three tiles and the buttons below
            var tileKinds = new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
            var currentThumbs = new Dictionary<ImageKind, BitmapSource>();
            Action<ImageKind> updateThumb = k =>
            {
                BitmapSource thumb;
                if (fromBuild.Contains(k))
                {
                    thumb = builders[k].Small();
                }
                else if (chosen.Contains(k))
                {
                    thumb = Small(picks[k].Source);
                }
                else if (!currentThumbs.TryGetValue(k, out thumb))
                {
                    var pic = currentPicture(k);
                    thumb = pic == null ? null : Small(pic);
                    currentThumbs[k] = thumb;
                }

                ((Image)root.FindName("imgTile" + k)).Source = thumb;
            };
            Action updateTiles = () =>
            {
                foreach (var tile in tileKinds)
                {
                    var word = isNew(tile) ? "New" : (FilePath(Current(game, tile)) == null ? "Missing" : markWord(tile));
                    ((TextBlock)root.FindName("txtTile" + tile)).Text = word;
                    ((Border)root.FindName("bdrTile" + tile)).Background = tone(word == "Done" || word == "New" ? 1 : (word == "Needs Work" ? 2 : 0));
                }

                updateChips();
                doneButton.Content = ArtMarks.IsDone(game.Id, kind) ? "Mark Not Done" : "Mark Done";
                needsButton.Content = ArtMarks.NeedsWork(game.Id, kind) ? "Clear Needs Work" : "Needs Work";
                doneButton.IsEnabled = needsButton.IsEnabled = currentPicture(kind) != null || isNew(kind);
                save.IsEnabled = tileKinds.Any(isNew);
            };

            // while building, the tile follows a moment after the last change
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            var laterKind = kind;
            later.Tick += delegate
            {
                later.Stop();
                updateThumb(laterKind);
            };

            Func<ImageKind, PickView> pickFor = k =>
            {
                PickView view;
                if (!picks.TryGetValue(k, out view))
                {
                    view = new PickView(api, sources, game, k, currentPicture(k), System.IO.Path.Combine(temp, "Picked " + k));
                    view.Changed = () =>
                    {
                        fromBuild.Remove(k);
                        chosen.Add(k);
                        updateThumb(k);
                        updateTiles();
                    };
                    picks[k] = view;
                }

                return view;
            };
            Func<ImageKind, BuilderView> builderFor = k =>
            {
                BuilderView view;
                if (!builders.TryGetValue(k, out view))
                {
                    // a header starts on the background picked here, else the game's own (without its old frame);
                    // a wide background makes a poor cover, so a cover starts empty
                    var cover = k == ImageKind.Cover;
                    BitmapSource start = null;
                    if (!cover)
                    {
                        start = chosen.Contains(ImageKind.Background) ? picks[ImageKind.Background].Source : BuilderBackground(FilePath(game.BackgroundImage));
                    }

                    var folder = System.IO.Path.Combine(temp, cover ? "BuiltCover" : "Header");
                    Directory.CreateDirectory(folder);
                    view = HeaderBuilder.Create(api, sources, game, start, currentPicture(k), folder, cover, null);
                    var made = view;
                    view.Changed = () =>
                    {
                        if (made.HasAny())
                        {
                            chosen.Remove(k);
                            fromBuild.Add(k);
                            laterKind = k;
                            later.Stop();
                            later.Start();
                        }
                        else if (fromBuild.Remove(k))
                        {
                            updateThumb(k);
                        }

                        updateTiles();
                    };
                    builders[k] = view;
                }

                return view;
            };

            // ---- opening a kind in one of the two modes
            var modeRow = Ui.Segmented(new[] { "Pick a Picture", "Build with Logo" }, 0, i => { });
            var modeButtons = ((Panel)((Border)modeRow).Child).Children.OfType<Button>().ToList();
            hostMode.Content = modeRow;
            Action<bool> open = build =>
            {
                building = build && kind != ImageKind.Background;
                EditorParts.Mark(modeButtons, building ? 1 : 0);
                modeRow.Visibility = kind == ImageKind.Background ? Visibility.Hidden : Visibility.Visible;
                Util.Log("Set Image: " + kind + (building ? ", building" : ", picking") + " for " + game.Name);
                if (building)
                {
                    var view = builderFor(kind);
                    if (view.Logo() == null && !view.Touched)
                    {
                        // the logo used for the other picture
                        var other = builders.Where(b => b.Key != kind).Select(b => b.Value.Logo()).FirstOrDefault(l => l != null);
                        view.CarryLogo(other);
                    }

                    hostBody.Content = view.Root;
                    hostExtra.Content = view.Presets;
                    view.Activate();
                }
                else
                {
                    var view = pickFor(kind);
                    if (fromBuild.Contains(kind))
                    {
                        try
                        {
                            view.ShowBuilt(builders[kind].Save());
                        }
                        catch (Exception ex)
                        {
                            Util.Log("Set Image: couldn't show the built " + kind + ": " + ex.Message);
                        }
                    }

                    hostBody.Content = view.Root;
                    hostExtra.Content = chips;
                    view.Start();
                }

                updateTiles();
            };
            modeButtons[0].Click += delegate
            {
                wantsBuild = false;
                open(false);
            };
            modeButtons[1].Click += delegate
            {
                wantsBuild = true;
                open(true);
            };
            foreach (var tile in tileKinds)
            {
                var which = tile;
                var button = (RadioButton)root.FindName("rdo" + tile);
                button.IsChecked = tile == kind;
                button.Checked += delegate
                {
                    kind = which;
                    open(fromBuild.Contains(which) || (wantsBuild && !chosen.Contains(which)));
                };
                updateThumb(tile);
            }

            // pasted or dropped pictures
            var pasted = System.IO.Path.Combine(temp, "Pasted");
            Action<string> take = path =>
            {
                if (building)
                {
                    builders[kind].Take(path);
                }
                else
                {
                    pickFor(kind).Take(api, path, path.StartsWith(pasted, StringComparison.OrdinalIgnoreCase) ? "Pasted picture" : System.IO.Path.GetFileName(path));
                }
            };
            Action<string> problem = text => api.Dialogs.ShowMessage(text, Title);
            ImageInput.AllowDrop(root, pasted, take, problem);
            ImageInput.AllowPaste(root, pasted, take, problem);

            // Mark Done and Needs Work take effect at once; they don't wait for Save
            doneButton.Click += delegate
            {
                var wasDone = ArtMarks.IsDone(game.Id, kind);
                ArtMarks.Set(game.Id, kind, !wasDone);
                if (sameName.Count > 0 && copiesBox.IsChecked == true)
                {
                    foreach (var copyOf in sameName)
                    {
                        if (wasDone || !string.IsNullOrEmpty(Current(copyOf, kind)))
                        {
                            ArtMarks.Set(copyOf.Id, kind, !wasDone);
                        }
                    }
                }

                Util.Log("Set Image: " + kind + " marked " + (wasDone ? "not done" : "done") + " for " + game.Name);
                updateTiles();
            };
            needsButton.Click += delegate
            {
                var wasFlagged = ArtMarks.NeedsWork(game.Id, kind);
                ArtMarks.SetNeedsWork(game.Id, kind, !wasFlagged);
                if (sameName.Count > 0 && copiesBox.IsChecked == true)
                {
                    foreach (var copyOf in sameName)
                    {
                        if (wasFlagged || !string.IsNullOrEmpty(Current(copyOf, kind)))
                        {
                            ArtMarks.SetNeedsWork(copyOf.Id, kind, !wasFlagged);
                        }
                    }
                }

                Util.Log("Set Image: " + kind + (wasFlagged ? " needs-work flag cleared" : " flagged Needs Work") + " for " + game.Name);
                updateTiles();
            };

            // ---- saving
            var ready = new SortedDictionary<ImageKind, Ready>();
            save.Click += delegate
            {
                ready.Clear();
                try
                {
                    foreach (var k in tileKinds.Where(isNew))
                    {
                        if (!fromBuild.Contains(k))
                        {
                            ready[k] = picks[k].Finish();
                            continue;
                        }

                        var missing = builders[k].Missing();
                        if (missing != null)
                        {
                            if (k != kind || !building)
                            {
                                // show the one the question is about
                                if (k == kind)
                                {
                                    open(true);
                                }
                                else
                                {
                                    ((RadioButton)root.FindName("rdo" + k)).IsChecked = true;
                                }
                            }

                            if (!HeaderBuilder.AskMissing(api, missing))
                            {
                                return;
                            }
                        }

                        var built = Load(builders[k].Save());
                        var size = TargetSize(k);
                        var whole = Math.Min(built.PixelWidth, built.PixelHeight * size.Item1 / (double)size.Item2);
                        var high = whole * size.Item2 / size.Item1;
                        var cut = new Rect((built.PixelWidth - whole) / 2, (built.PixelHeight - high) / 2, whole, high);
                        ready[k] = new Ready { Picture = BorderPixels.Frame(Scale(built, cut, size.Item1, size.Item2), Radius(k)) };
                        builders[k].Remember();
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Set Image: saving failed: " + ex.Message);
                    api.Dialogs.ShowErrorMessage("Couldn't make that picture, so nothing was saved.\n\n" + ex.Message, Title);
                    return;
                }

                window.DialogResult = true;
            };
            window.Closed += delegate
            {
                later.Stop();
                foreach (var view in picks.Values)
                {
                    view.Close();
                }

                foreach (var view in builders.Values)
                {
                    view.Close();
                }
            };

            Util.Log("Set Image: opened for " + game.Name);
            open(startBuild);
            if (window.ShowDialog() != true || ready.Count == 0)
            {
                return;
            }

            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            var targets = new List<Game> { game };
            if (applyToCopies)
            {
                targets.AddRange(sameName);
            }

            foreach (var pair in ready)
            {
                foreach (var target in targets)
                {
                    Save(target, pair.Key, pair.Value.Picture, pair.Value.File, stamp);
                }
            }

            var others = targets.Count - 1;
            Toast.Show(api, string.Join(", ", ready.Keys.Select(k => k == ImageKind.Icon ? "Header" : k.ToString()).ToArray()) + " saved for " + game.Name +
                (others > 0 ? " and " + others + (others == 1 ? " other copy" : " other copies") : string.Empty) + ".");
        }
    }
}
