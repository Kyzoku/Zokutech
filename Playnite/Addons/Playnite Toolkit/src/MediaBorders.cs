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
      xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"" Width=""726"">
    <Grid.Resources>
        <Style x:Key=""Tile"" TargetType=""RadioButton"">
            <Setter Property=""Margin"" Value=""0,0,12,0""/>
            <Setter Property=""Cursor"" Value=""Hand""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""RadioButton"">
                        <Border x:Name=""frame"" BorderThickness=""2"" CornerRadius=""8"" Padding=""8,6"" BorderBrush=""@TILEBORDER@"" Background=""@TILE@"">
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
        <Style x:Key=""Seg"" TargetType=""Button"">
            <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
            <Setter Property=""Cursor"" Value=""Hand""/>
            <Setter Property=""Padding"" Value=""14,5""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""Button"">
                        <Border x:Name=""bg"" Background=""Transparent"" CornerRadius=""0"">
                            <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsMouseOver"" Value=""True"">
                                <Setter TargetName=""bg"" Property=""Background"" Value=""@MENUHOVER@""/>
                            </Trigger>
                            <Trigger Property=""Tag"" Value=""Selected"">
                                <Setter TargetName=""bg"" Property=""Background"" Value=""@MENUHOVER@""/>
                                <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
                                <Setter Property=""FontWeight"" Value=""Bold""/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key=""SegFirst"" TargetType=""Button"">
            <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
            <Setter Property=""Cursor"" Value=""Hand""/>
            <Setter Property=""Padding"" Value=""14,5""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""Button"">
                        <Border x:Name=""bg"" Background=""Transparent"" CornerRadius=""7,0,0,7"">
                            <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsMouseOver"" Value=""True"">
                                <Setter TargetName=""bg"" Property=""Background"" Value=""@MENUHOVER@""/>
                            </Trigger>
                            <Trigger Property=""Tag"" Value=""Selected"">
                                <Setter TargetName=""bg"" Property=""Background"" Value=""@MENUHOVER@""/>
                                <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
                                <Setter Property=""FontWeight"" Value=""Bold""/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key=""SegLast"" TargetType=""Button"">
            <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
            <Setter Property=""Cursor"" Value=""Hand""/>
            <Setter Property=""Padding"" Value=""14,5""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""Button"">
                        <Border x:Name=""bg"" Background=""Transparent"" CornerRadius=""0,7,7,0"">
                            <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsMouseOver"" Value=""True"">
                                <Setter TargetName=""bg"" Property=""Background"" Value=""@MENUHOVER@""/>
                            </Trigger>
                            <Trigger Property=""Tag"" Value=""Selected"">
                                <Setter TargetName=""bg"" Property=""Background"" Value=""@MENUHOVER@""/>
                                <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
                                <Setter Property=""FontWeight"" Value=""Bold""/>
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
        <Style x:Key=""MenuBox"" TargetType=""ContextMenu"">
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""ContextMenu"">
                        <Border Background=""@MENU@"" BorderBrush=""@MENUBORDER@"" BorderThickness=""1"" CornerRadius=""10"" Padding=""6"" MinWidth=""210"">
                            <StackPanel IsItemsHost=""True""/>
                        </Border>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key=""MenuRow"" TargetType=""MenuItem"">
            <Setter Property=""Foreground"" Value=""@TEXT@""/>
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""MenuItem"">
                        <Border x:Name=""bd"" CornerRadius=""6"" Padding=""10,7"" Background=""Transparent"" SnapsToDevicePixels=""True"">
                            <DockPanel>
                                <ContentPresenter ContentSource=""Icon"" DockPanel.Dock=""Left"" Width=""26"" VerticalAlignment=""Center""/>
                                <ContentPresenter ContentSource=""Header"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                            </DockPanel>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property=""IsHighlighted"" Value=""True"">
                                <Setter TargetName=""bd"" Property=""Background"" Value=""@MENUHOVER@""/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key=""MenuLine"" TargetType=""Separator"">
            <Setter Property=""Template"">
                <Setter.Value>
                    <ControlTemplate TargetType=""Separator"">
                        <Border Height=""1"" Margin=""8,4"" Background=""@TILEBORDER@""/>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Grid.Resources>
    <StackPanel>
        <DockPanel>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" DockPanel.Dock=""Right"" Text=""Set Image"" Opacity=""0.6"" VerticalAlignment=""Center""/>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtGame"" FontSize=""16"" FontWeight=""Bold"" TextWrapping=""Wrap""/>
        </DockPanel>
        <UniformGrid Columns=""3"" Margin=""0,10,-12,0"">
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
        <DockPanel Margin=""0,14,0,0"">
            <Border DockPanel.Dock=""Right"" CornerRadius=""8"" BorderThickness=""1"" BorderBrush=""@TILEBORDER@"" Background=""@CONTROL@"" VerticalAlignment=""Center"">
                <StackPanel Orientation=""Horizontal"">
                    <Button x:Name=""btnViewCurrent"" Content=""Current"" Style=""{StaticResource SegFirst}""/>
                    <Border Width=""1"" Background=""@TILEBORDER@""/>
                    <Button x:Name=""btnViewNew"" Content=""New"" Style=""{StaticResource Seg}""/>
                    <Border Width=""1"" Background=""@TILEBORDER@""/>
                    <Button x:Name=""btnViewBoth"" Content=""Side by Side"" Style=""{StaticResource Seg}""/>
                    <Border Width=""1"" Background=""@TILEBORDER@""/>
                    <Button x:Name=""btnViewReal"" Content=""Real Size"" Style=""{StaticResource SegLast}""
                            ToolTip=""Shows the pictures the size they have in Playnite's lists.""/>
                </StackPanel>
            </Border>
            <StackPanel Orientation=""Horizontal"">
                <Button x:Name=""btnGet"" Padding=""14,5"" Margin=""0,0,8,0""
                        ToolTip=""Find a picture on Steam, SteamGridDB or other sources, pick a file, or search the web. You can also paste (Ctrl+V) or drop a picture anywhere in this window."">
                    <StackPanel Orientation=""Horizontal"">
                        <TextBlock Text=""&#xE8B9;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""14"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                        <TextBlock Text=""Get Picture"" VerticalAlignment=""Center""/>
                        <TextBlock Text=""&#xE70D;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""9"" VerticalAlignment=""Center"" Margin=""8,1,0,0""/>
                    </StackPanel>
                    <Button.ContextMenu>
                        <ContextMenu Style=""{StaticResource MenuBox}"">
                            <MenuItem x:Name=""mnuSteam"" Header=""Steam"" Style=""{StaticResource MenuRow}"">
                                <MenuItem.Icon><TextBlock Text=""&#xE774;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""14"" VerticalAlignment=""Center"" Foreground=""@ACCENT@""/></MenuItem.Icon>
                            </MenuItem>
                            <MenuItem x:Name=""mnuSgdb"" Header=""SteamGridDB"" Style=""{StaticResource MenuRow}"">
                                <MenuItem.Icon><TextBlock Text=""&#xE8B9;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""14"" VerticalAlignment=""Center"" Foreground=""@ACCENT@""/></MenuItem.Icon>
                            </MenuItem>
                            <MenuItem x:Name=""mnuOthers"" Header=""Other Sources"" Style=""{StaticResource MenuRow}"">
                                <MenuItem.Icon><TextBlock Text=""&#xE71D;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""14"" VerticalAlignment=""Center"" Foreground=""@ACCENT@""/></MenuItem.Icon>
                            </MenuItem>
                            <Separator Style=""{StaticResource MenuLine}""/>
                            <MenuItem x:Name=""mnuFile"" Header=""File..."" Style=""{StaticResource MenuRow}"">
                                <MenuItem.Icon><TextBlock Text=""&#xE8E5;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""14"" VerticalAlignment=""Center"" Foreground=""@ACCENT@""/></MenuItem.Icon>
                            </MenuItem>
                            <MenuItem x:Name=""mnuWeb"" Header=""Search the Web"" Style=""{StaticResource MenuRow}"" ToolTip=""Opens a Google image search for large pictures of this game in your browser. Copy or drag a picture you like back into this window."">
                                <MenuItem.Icon><TextBlock Text=""&#xE721;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""14"" VerticalAlignment=""Center"" Foreground=""@ACCENT@""/></MenuItem.Icon>
                            </MenuItem>
                        </ContextMenu>
                    </Button.ContextMenu>
                </Button>
                <Button x:Name=""btnBuild"" Padding=""14,5""
                        ToolTip=""Make a picture from a logo on a background."">
                    <StackPanel Orientation=""Horizontal"">
                        <TextBlock Text=""&#xE790;"" FontFamily=""Segoe MDL2 Assets"" FontSize=""14"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                        <TextBlock x:Name=""txtBuild"" Text=""Build Header..."" VerticalAlignment=""Center""/>
                    </StackPanel>
                </Button>
            </StackPanel>
        </DockPanel>
        <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtFile"" Margin=""0,10,0,8"" Opacity=""0.7"" FontSize=""12"" TextWrapping=""Wrap"" Text=""No new picture yet. Drop or paste one here, or use Get Picture.""/>
        <Border x:Name=""brdStage"" Height=""412"" CornerRadius=""12"" BorderThickness=""1"" BorderBrush=""@TILEBORDER@"" Background=""@TILE@"" Padding=""12,12,12,6"">
        <ScrollViewer VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
        <WrapPanel x:Name=""pnlStage"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"">
            <StackPanel x:Name=""pnlCurrent"" Margin=""0,0,12,6"">
                <Border x:Name=""brdCurrent"" BorderBrush=""#70808080"" BorderThickness=""0"" CornerRadius=""8"">
                    <Grid>
                        <Image x:Name=""imgCurrent"" Stretch=""Uniform""/>
                        <TextBlock x:Name=""txtNoCurrent"" Text=""No picture yet"" Foreground=""{DynamicResource TextBrush}"" Opacity=""0.6"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Grid>
                </Border>
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Current"" Opacity=""0.7"" Margin=""0,6,0,0""/>
            </StackPanel>
            <StackPanel x:Name=""pnlCrop"" Margin=""0,0,12,6"">
                <Canvas x:Name=""cnvCrop"" Background=""#40000000"" ClipToBounds=""True""/>
                <DockPanel Margin=""0,8,0,0"">
                    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Crop size"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                    <Slider x:Name=""sldSize"" Minimum=""0.1"" Maximum=""1"" Value=""1""/>
                </DockPanel>
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""New: drag the box to move it."" Opacity=""0.7"" Margin=""0,4,0,0""/>
            </StackPanel>
            <StackPanel x:Name=""pnlResult"" Margin=""0,0,0,6"">
                <Border x:Name=""brdResult"" BorderBrush=""#70808080"" BorderThickness=""0"" CornerRadius=""8"">
                    <Grid>
                        <Image x:Name=""imgPreview"" Stretch=""Uniform""/>
                        <TextBlock x:Name=""txtNoResult"" Text=""Pick a picture to see it here"" Foreground=""White"" Opacity=""0.75"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Grid>
                </Border>
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""New, as it will be saved"" Opacity=""0.7"" Margin=""0,6,0,0""/>
            </StackPanel>
        </WrapPanel>
        </ScrollViewer>
        </Border>
        <DockPanel Margin=""2,8,0,0"">
            <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" VerticalAlignment=""Center""
                        ToolTip=""Adds the 2px black border. Turn it off for a picture that is already finished."">
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Add Border"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
                <CheckBox x:Name=""chkBorder"" Style=""{StaticResource Switch}"" IsChecked=""True"" Cursor=""Hand"" VerticalAlignment=""Center""/>
            </StackPanel>
            <StackPanel x:Name=""pnlCopies"" DockPanel.Dock=""Right"" Orientation=""Horizontal"" VerticalAlignment=""Center"" Margin=""0,0,22,0"" Visibility=""Collapsed"">
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Apply to Copies"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
                <CheckBox x:Name=""chkCopies"" Style=""{StaticResource Switch}"" IsChecked=""True"" Cursor=""Hand"" VerticalAlignment=""Center""/>
            </StackPanel>
            <WrapPanel x:Name=""pnlChips"" VerticalAlignment=""Center""/>
        </DockPanel>
        <DockPanel Margin=""0,12,0,0"">
            <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"">
                <Button x:Name=""btnOk"" Tag=""Selected"" Content=""Save New Pictures"" Padding=""15,5"" Margin=""0,0,10,0"" IsEnabled=""False""
                        ToolTip=""Saves the new pictures you picked here and marks them done. Greyed out until you pick one.""/>
                <Button Content=""Close"" IsCancel=""True"" Padding=""15,5""
                        ToolTip=""Closes this window. Marks you already set stay; new pictures you haven't saved are discarded.""/>
            </StackPanel>
            <StackPanel Orientation=""Horizontal"">
                <Button x:Name=""btnDone"" Content=""Mark Done"" Padding=""15,5"" Margin=""0,0,8,0""/>
                <Button x:Name=""btnNeeds"" Content=""Needs Work"" Padding=""15,5""/>
            </StackPanel>
        </DockPanel>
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

            var sameName = SameNameCopies(game);
            var content = Util.ShowXamlDialog(api, Title, FileXaml, root =>
            {
                var copiesBox = (CheckBox)root.FindName("chkCopies");
                var copiesPanel = (FrameworkElement)root.FindName("pnlCopies");
                if (sameName.Count > 0)
                {
                    copiesPanel.Visibility = Visibility.Visible;
                    copiesBox.IsChecked = applyToCopies;
                    copiesPanel.ToolTip = "Also saves new pictures, and the Done and Needs Work marks, for the other copies of this game: " +
                        string.Join(", ", sameName.Select(twin => SourceName(twin)).ToArray()) + ".";
                    copiesBox.Click += delegate { applyToCopies = copiesBox.IsChecked == true; };
                }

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
                    ((TextBlock)root.FindName("txtNoResult")).Visibility = preview.Source == null ? Visibility.Visible : Visibility.Collapsed;
                    ((Border)root.FindName("brdResult")).BorderThickness = new Thickness(preview.Source == null ? 1 : 0);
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

                // ---- what the game has now, the stage (current / new / side by side / real size), and the Mark Done buttons
                var pnlCurrent = (FrameworkElement)root.FindName("pnlCurrent");
                var pnlCrop = (FrameworkElement)root.FindName("pnlCrop");
                var pnlResult = (FrameworkElement)root.FindName("pnlResult");
                var brdCurrent = (Border)root.FindName("brdCurrent");
                var brdResult = (Border)root.FindName("brdResult");
                var imgCurrent = (Image)root.FindName("imgCurrent");
                var noCurrent = (TextBlock)root.FindName("txtNoCurrent");
                var chips = (WrapPanel)root.FindName("pnlChips");
                var buildText = (TextBlock)root.FindName("txtBuild");
                var doneButton = (Button)root.FindName("btnDone");
                var needsButton = (Button)root.FindName("btnNeeds");
                var view = 1; // 0 current, 1 new (crop), 2 side by side, 3 real size
                var currentFull = new Dictionary<ImageKind, BitmapSource>();
                var borderNote = new Dictionary<ImageKind, string>();

                Func<ImageKind, BitmapSource> currentPicture = k =>
                {
                    BitmapSource got;
                    if (currentFull.TryGetValue(k, out got))
                    {
                        return got;
                    }

                    got = null;
                    var gotPath = FilePath(Current(game, k));
                    if (gotPath != null)
                    {
                        try
                        {
                            got = Load(gotPath);
                        }
                        catch (Exception ex)
                        {
                            Util.Log("Set Image: couldn't read the current " + k + " of " + game.Name + ": " + ex.Message);
                            got = null;
                        }
                    }

                    currentFull[k] = got;
                    return got;
                };

                Func<ImageKind, string> markWord = k => ArtMarks.IsDone(game.Id, k) ? "Done" : (ArtMarks.NeedsWork(game.Id, k) ? "Needs Work" : "Not Done");

                // small coloured chips about the picture the game has now: size, border, mark
                Action<string, int> addChip = (chipText, tone) =>
                {
                    var back = tone == 1 ? Color.FromRgb(0x2E, 0x7D, 0x4F) : (tone == 2 ? Color.FromRgb(0xC9, 0x6A, 0x12) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
                    var chipLabel = new TextBlock { Text = chipText, FontSize = 12, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
                    chips.Children.Add(new Border
                    {
                        Child = chipLabel,
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(10, 2, 10, 2),
                        Margin = new Thickness(0, 0, 6, 0),
                        Background = new SolidColorBrush(back)
                    });
                };

                Action updateSlotText = () =>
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

                    addChip(pic.PixelWidth + " x " + pic.PixelHeight, 0);
                    addChip(note, note == "Border OK" ? 1 : 2);
                    var mark = markWord(kind);
                    addChip(mark, mark == "Done" ? 1 : (mark == "Needs Work" ? 2 : 0));
                };

                Action updateMarkButtons = () =>
                {
                    doneButton.Content = ArtMarks.IsDone(game.Id, kind) ? "Mark Not Done" : "Mark Done";
                    needsButton.Content = ArtMarks.NeedsWork(game.Id, kind) ? "Clear Needs Work" : "Needs Work";
                    var any = currentPicture(kind) != null || choices.ContainsKey(kind);
                    doneButton.IsEnabled = any;
                    needsButton.IsEnabled = any;
                };

                // pane size for this picture type: the real shape, as large as fits
                Func<int, Tuple<double, double>> fit = count =>
                {
                    var want = TargetSize(kind);
                    var ratio = want.Item1 / (double)want.Item2;
                    var maxHeight = 310.0;
                    var paneWidth = (666.0 - 12 * (count - 1)) / count;
                    var paneHeight = paneWidth / ratio;
                    if (paneHeight > maxHeight)
                    {
                        paneHeight = maxHeight;
                        paneWidth = paneHeight * ratio;
                    }

                    return Tuple.Create(paneWidth, paneHeight);
                };

                // the crop area keeps one size per picture type, so the crop box stays put when the view changes
                Action sizeCrop = () =>
                {
                    var two = fit(2);
                    canvas.Width = two.Item1;
                    canvas.Height = two.Item2;
                    pnlCrop.Width = two.Item1;
                };

                Action layout = () =>
                {
                    var real = kind == ImageKind.Cover ? Tuple.Create(175.0, 262.0)
                        : (kind == ImageKind.Background ? Tuple.Create(511.0, 165.0) : Tuple.Create(314.0, 147.0));
                    var pane = view == 3 ? real : fit(view == 0 ? 1 : 2);
                    brdCurrent.Width = pane.Item1;
                    brdCurrent.Height = pane.Item2;
                    brdResult.Width = pane.Item1;
                    brdResult.Height = pane.Item2;
                    pnlCurrent.Margin = new Thickness(0, 0, view == 0 ? 0 : 12, 6);
                    pnlCurrent.Visibility = view == 1 ? Visibility.Collapsed : Visibility.Visible;
                    pnlCrop.Visibility = view == 1 ? Visibility.Visible : Visibility.Collapsed;
                    pnlResult.Visibility = view == 0 ? Visibility.Collapsed : Visibility.Visible;
                };

                Action showCurrent = () =>
                {
                    var pic = currentPicture(kind);
                    imgCurrent.Source = pic;
                    noCurrent.Visibility = pic == null ? Visibility.Visible : Visibility.Collapsed;
                    brdCurrent.BorderThickness = new Thickness(pic == null ? 1 : 0);
                };

                var viewButtons = new[]
                {
                    (Button)root.FindName("btnViewCurrent"), (Button)root.FindName("btnViewNew"),
                    (Button)root.FindName("btnViewBoth"), (Button)root.FindName("btnViewReal")
                };
                Action<int> setView = v =>
                {
                    view = v;
                    for (var i = 0; i < viewButtons.Length; i++)
                    {
                        viewButtons[i].Tag = i == v ? Look.Selected : null;
                    }

                    layout();
                    Util.Log("Set Image: view " + v + " (" + kind + ") for " + game.Name);
                };
                for (var i = 0; i < viewButtons.Length; i++)
                {
                    var which = i;
                    viewButtons[i].Click += delegate { setView(which); };
                }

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

                        var hasPicture = FilePath(Current(game, tile)) != null;
                        var word = choices.ContainsKey(tile) ? "New Picture Chosen" : (!hasPicture ? "Missing" : markWord(tile));
                        status.Text = word;
                        var chip = (Border)root.FindName("bdrTile" + name);
                        chip.Background = word == "Done" || word == "New Picture Chosen" ? new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x4F))
                            : (word == "Needs Work" ? new SolidColorBrush(Color.FromRgb(0xC9, 0x6A, 0x12))
                            : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
                    }

                    updateSlotText();
                    updateMarkButtons();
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
                        Util.Log("Set Image: picture for " + kind + " from " + from + " (" + source.PixelWidth + " x " + source.PixelHeight + ")");
                        show(null);
                        remember();
                        setView(1);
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
                ((MenuItem)root.FindName("mnuWeb")).Click += delegate { ImageInput.SearchWeb(game.Name, kind); };
                var get = (Button)root.FindName("btnGet");
                get.Click += delegate
                {
                    get.ContextMenu.PlacementTarget = get;
                    get.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                    get.ContextMenu.IsOpen = true;
                };

                ((MenuItem)root.FindName("mnuFile")).Click += delegate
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
                    build.Visibility = Visibility.Visible;
                    buildText.Text = "Build Header...";
                };
                ((RadioButton)root.FindName("rdoCover")).Checked += delegate
                {
                    build.Visibility = Visibility.Visible;
                    buildText.Text = "Build Cover...";
                };
                ((RadioButton)root.FindName("rdoBackground")).Checked += delegate { build.Visibility = Visibility.Collapsed; };

                Action<string, ImageSite> online = (button, site) => ((MenuItem)root.FindName(button)).Click += delegate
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
                online("mnuSteam", ImageSite.Steam);
                online("mnuSgdb", ImageSite.SteamGridDb);
                online("mnuOthers", ImageSite.Others);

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
                    Util.Log("Set Image: tab " + kind + " for " + game.Name);
                    sizeCrop();
                    showCurrent();
                    layout();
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

                // the window grows and shrinks with the view (a cover is taller than a header): keep it centered on the screen
                root.SizeChanged += delegate
                {
                    var host = Window.GetWindow(root);
                    if (host == null)
                    {
                        return;
                    }

                    host.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var area = SystemParameters.WorkArea;
                        host.Left = Math.Max(area.Left, area.Left + (area.Width - host.ActualWidth) / 2);
                        host.Top = Math.Max(area.Top, area.Top + (area.Height - host.ActualHeight) / 2);
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                };

                // open on the game's current picture, shown large; with none, on the New view
                Util.Log("Set Image: opened for " + game.Name);
                sizeCrop();
                showCurrent();
                render();
                setView(currentPicture(kind) != null ? 0 : 1);
                updateTiles();
            });

            if (content == null || choices.Count == 0)
            {
                return;
            }

            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            var written = new List<string>();
            var toCopies = applyToCopies && sameName.Count > 0;
            foreach (var pair in choices.OrderBy(c => c.Key))
            {
                var choice = pair.Value;
                if (choice.Border)
                {
                    var size = TargetSize(pair.Key);
                    var picture = BorderPixels.Frame(Scale(choice.Source, choice.Crop, size.Item1, size.Item2), Radius(pair.Key));
                    Save(game, pair.Key, picture, null, stamp);
                    if (toCopies)
                    {
                        foreach (var copyOf in sameName)
                        {
                            Save(copyOf, pair.Key, picture, null, stamp);
                        }
                    }
                }
                else
                {
                    Save(game, pair.Key, null, choice.File, stamp);
                    if (toCopies)
                    {
                        foreach (var copyOf in sameName)
                        {
                            Save(copyOf, pair.Key, null, choice.File, stamp);
                        }
                    }
                }

                written.Add(pair.Key.ToString());
            }

            Toast.Show(api, string.Join(", ", written.ToArray()) + " saved for " + game.Name +
                (toCopies ? " and " + sameName.Count + (sameName.Count == 1 ? " other copy" : " other copies") : string.Empty) + ".");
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
