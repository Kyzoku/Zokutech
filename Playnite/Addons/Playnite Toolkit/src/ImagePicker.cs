using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Thumbnails from one site (or a section per site); clicking one downloads the full picture.</summary>
    internal static class ImagePicker
    {
        private const string Xaml = @"
<DockPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
           xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"">
    <DockPanel DockPanel.Dock=""Top"">
        <Button x:Name=""btnWeb"" DockPanel.Dock=""Right"" Content=""Search the Web"" Padding=""12,3"" Margin=""8,0,0,0""
                ToolTip=""Opens a Google image search for large pictures of this game in your browser. Copy or drag a picture you like into Set Image or the builder.""/>
        <Button x:Name=""btnSearch"" DockPanel.Dock=""Right"" Content=""Search"" Padding=""12,3"" Margin=""8,0,0,0""/>
        <TextBox x:Name=""txtName""/>
    </DockPanel>
    <DockPanel x:Name=""pnlMatch"" DockPanel.Dock=""Top"" Margin=""0,8,0,0"">
        <Button x:Name=""btnMore"" DockPanel.Dock=""Right"" Content=""Load More"" Padding=""12,3"" Margin=""8,0,0,0"" Visibility=""Collapsed""/>
        <ComboBox x:Name=""cmbStyle"" DockPanel.Dock=""Right"" Width=""150"" Margin=""8,0,0,0"" Visibility=""Collapsed""/>
        <ComboBox x:Name=""cmbGames""/>
    </DockPanel>
    <TextBlock x:Name=""txtStatus"" DockPanel.Dock=""Top"" Foreground=""{DynamicResource TextBrush}"" TextWrapping=""Wrap"" Margin=""0,8,0,8""/>
    <Button DockPanel.Dock=""Bottom"" Content=""Cancel"" IsCancel=""True"" Padding=""15,5"" Margin=""0,12,0,0"" HorizontalAlignment=""Right""/>
    <ScrollViewer x:Name=""scrImages"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"" Background=""#40000000""/>
</DockPanel>";

        private static readonly Brush SmallBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xA5, 0x40));

        /// <summary>The size a picture of this kind ends up as; a smaller one gets stretched. Logos have none.</summary>
        public static int[] DefaultTarget(ImageKind kind)
        {
            switch (kind)
            {
                case ImageKind.Icon: return new[] { 460, 215 };
                case ImageKind.Cover: return new[] { 600, 900 };
                case ImageKind.Logo: return null;
                default: return new[] { 1920, 620 };
            }
        }

        /// <summary>The chosen picture saved into "folder", or null if nothing was chosen. With ImageSite.Others every other source gets its own section.</summary>
        public static string Pick(IPlayniteAPI api, ImageSources sources, ImageSite site, Game game, ImageKind kind, string folder)
        {
            return Pick(api, sources, site, game, kind, folder, DefaultTarget(kind));
        }

        /// <summary>As above; "target" is the size the picture will be used at (null: don't mark small pictures).</summary>
        public static string Pick(IPlayniteAPI api, ImageSources sources, ImageSite site, Game game, ImageKind kind, string folder, int[] target)
        {
            var content = (FrameworkElement)XamlReader.Parse(Xaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var siteName = ImageSources.SiteName(site);
            var others = site == ImageSite.Others || site == ImageSite.SteamPlus; // a window with a section for each search
            window.Title = siteName + " - " + kind + " for " + game.Name;
            window.Content = content;
            var sizeFile = Path.Combine(sources.Folder, "picker-size.txt");
            var size = LoadSize(sizeFile);
            window.Width = Math.Min(size[0], SystemParameters.WorkArea.Width - 40);
            window.Height = Math.Min(size[1], SystemParameters.WorkArea.Height - 40);
            window.MinWidth = 640;
            window.MinHeight = 420;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "picker");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.Closing += delegate
            {
                if (window.WindowState == WindowState.Normal)
                {
                    SaveSize(sizeFile, window.ActualWidth, window.ActualHeight);
                }
            };

            var name = (TextBox)content.FindName("txtName");
            var games = (ComboBox)content.FindName("cmbGames");
            var styles = (ComboBox)content.FindName("cmbStyle");
            var more = (Button)content.FindName("btnMore");
            var status = (TextBlock)content.FindName("txtStatus");
            var scroll = (ScrollViewer)content.FindName("scrImages");
            var panel = new WrapPanel();
            scroll.Content = panel;
            if (others)
            {
                ((FrameworkElement)content.FindName("pnlMatch")).Visibility = Visibility.Collapsed; // each section has its own match list
            }

            var sgdb = site == ImageSite.SteamGridDb;
            if (sgdb)
            {
                styles.Visibility = Visibility.Visible;
                styles.DisplayMemberPath = "Item1";
                styles.ItemsSource = ImageParsing.SgdbStyles(kind);
                styles.SelectedIndex = 0;
                styles.ToolTip = "Only pictures in this style. \"No Logo\" covers make good backgrounds.";
                more.ToolTip = "SteamGridDB sends " + ImageParsing.SgdbPageSize + " pictures at a time.";
            }

            ((Button)content.FindName("btnWeb")).Click += delegate { ImageInput.SearchWeb(name.Text.Trim().Length > 0 ? name.Text.Trim() : game.Name, kind); };

            string chosen = null;
            var version = 0; // answers to an older search or game choice are ignored
            var busy = false;
            var gate = new SemaphoreSlim(6);
            var probeGate = new SemaphoreSlim(4);
            var fullCache = new Dictionary<string, byte[]>(); // full pictures already downloaded for a thumbnail
            var thumbWidth = kind == ImageKind.Cover ? 170.0 : 320.0;
            var thumbHeight = kind == ImageKind.Cover ? 255.0 : 160.0;

            // a clickable picture: shown at once with an empty frame, filled in when its thumbnail arrives, removed if it has none
            Func<Panel, string, RemoteImage, Func<bool>, Task<bool>> addImage = async (target2, origin, image, current) =>
            {
                var picture = new Image { Width = thumbWidth, Height = thumbHeight, Stretch = Stretch.Uniform };
                var frame = new Grid { Width = thumbWidth, Height = thumbHeight };
                var waiting = new TextBlock { Text = "Loading...", Opacity = 0.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                waiting.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                frame.Children.Add(waiting);
                frame.Children.Add(picture);
                var stack = new StackPanel();
                stack.Children.Add(frame);
                var label = new TextBlock { Text = image.Label, MaxWidth = thumbWidth, TextTrimming = TextTrimming.CharacterEllipsis };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                stack.Children.Add(label);
                var sizeText = new TextBlock { MaxWidth = thumbWidth, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.85, FontSize = 12 };
                sizeText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                stack.Children.Add(sizeText);
                var button = new Button { Content = stack, Margin = new Thickness(6), Padding = new Thickness(4) };
                if (kind == ImageKind.Logo)
                {
                    // grey shows both white and black logos
                    button.Background = Brushes.Gray;
                }

                Action<int, int> showSize = (w, h) =>
                {
                    image.Width = w;
                    image.Height = h;
                    var small = target != null && ImageSize.TooSmall(w, h, target[0], target[1]);
                    sizeText.Text = ImageSize.Text(w, h) + (small ? "  - small, will look blurry" : string.Empty);
                    if (small)
                    {
                        sizeText.Foreground = SmallBrush;
                        sizeText.Opacity = 1;
                    }

                    button.ToolTip = image.Label + "\n" + ImageSize.Text(w, h) +
                                     (target == null ? string.Empty : "\nUsed at " + ImageSize.Text(target[0], target[1]) + (small ? ": smaller than that, so it gets stretched" : string.Empty));
                };

                button.Click += async delegate
                {
                    if (busy)
                    {
                        return;
                    }

                    busy = true;
                    status.Text = "Downloading...";
                    byte[] bytes;
                    if (!fullCache.TryGetValue(image.Full, out bytes))
                    {
                        bytes = await ImageSources.Download(image.Full);
                        if (bytes == null && image.Fallback != null)
                        {
                            bytes = await ImageSources.Download(image.Fallback);
                        }
                    }

                    busy = false;
                    if (!window.IsVisible)
                    {
                        return;
                    }

                    if (bytes == null)
                    {
                        status.Text = "That picture couldn't be downloaded. Pick another.";
                        return;
                    }

                    try
                    {
                        var png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
                        chosen = Path.Combine(folder, Util.SafeFileName(origin) + (png ? ".png" : ".jpg"));
                        File.WriteAllBytes(chosen, bytes);
                        Util.Log("Picked a " + kind + " for " + game.Name + " from " + origin + ": " + image.Full);
                        window.DialogResult = true;
                    }
                    catch (Exception ex)
                    {
                        status.Text = "That picture couldn't be saved: " + ex.Message;
                    }
                };
                target2.Children.Add(button);

                // the thumbnail: the small copy, else a medium one, else the full picture (kept, so a click needn't download it again)
                BitmapSource thumb = null;
                int[] dims = null;
                await gate.WaitAsync();
                try
                {
                    if (current())
                    {
                        var bytes = await ImageSources.Download(image.Thumb);
                        if (bytes != null && image.Thumb == image.Full)
                        {
                            dims = ImageSize.Read(bytes);
                            fullCache[image.Full] = bytes;
                        }

                        thumb = Thumb(bytes);
                        if (thumb == null && image.Fallback != null && image.Fallback != image.Thumb)
                        {
                            thumb = Thumb(await ImageSources.Download(image.Fallback));
                        }

                        if (thumb == null && image.Full != image.Thumb)
                        {
                            bytes = await ImageSources.Download(image.Full);
                            thumb = Thumb(bytes);
                            if (thumb != null)
                            {
                                fullCache[image.Full] = bytes;
                                dims = ImageSize.Read(bytes);
                            }
                        }
                    }
                }
                finally
                {
                    gate.Release();
                }

                if (thumb == null || !current())
                {
                    target2.Children.Remove(button);
                    return false;
                }

                frame.Children.Remove(waiting);
                picture.Source = thumb;
                if (image.Width > 0 && image.Height > 0)
                {
                    showSize(image.Width, image.Height);
                }
                else if (dims != null)
                {
                    showSize(dims[0], dims[1]);
                }
                else
                {
                    // read the size from the start of the full file
                    sizeText.Text = "measuring...";
                    await probeGate.WaitAsync();
                    try
                    {
                        dims = current() ? await ImageSize.Probe(image.Full) : null;
                    }
                    finally
                    {
                        probeGate.Release();
                    }

                    if (dims != null)
                    {
                        showSize(dims[0], dims[1]);
                    }
                    else
                    {
                        sizeText.Text = "size unknown";
                    }
                }

                return true;
            };

            // several pictures in order; true if any could be shown
            Func<Panel, string, List<RemoteImage>, Func<bool>, Task<bool>> addAll = async (target2, origin, images, current) =>
            {
                var results = await Task.WhenAll(images.Select(i => addImage(target2, origin, i, current)).ToList());
                return results.Any(r => r);
            };

            var page = 0; // SteamGridDB: the last page shown
            Func<string> style = () =>
            {
                var item = styles.SelectedItem as Tuple<string, string>;
                return item == null ? null : item.Item2;
            };

            Func<Task> show = async () =>
            {
                var found = games.SelectedItem as RemoteGame;
                if (found == null)
                {
                    return;
                }

                var mine = ++version;
                Func<bool> current = () => mine == version;
                panel.Children.Clear();
                more.Visibility = Visibility.Collapsed;
                page = 0;
                status.Text = "Loading pictures...";
                try
                {
                    var images = sgdb && style() != null
                        ? await sources.SgdbPage(found, kind, style(), 0)
                        : await sources.Images(site, found, kind);
                    if (!current())
                    {
                        return;
                    }

                    if (sgdb && images.Count >= ImageParsing.SgdbPageSize)
                    {
                        more.Visibility = Visibility.Visible;
                    }

                    var any = await addAll(panel, siteName, images, current);
                    if (!current())
                    {
                        return;
                    }

                    status.Text = !any
                        ? "No pictures of this type for this game. Try another match above, or another name."
                        : "Click a picture to use it. Sizes in orange are smaller than where the picture is used, so they'd look blurry." +
                          (site == ImageSite.Rawg ? " Pictures from RAWG (rawg.io)." : string.Empty);
                }
                catch (Exception ex)
                {
                    if (current())
                    {
                        status.Text = ex.Message;
                    }
                }
            };

            more.Click += async delegate
            {
                var found = games.SelectedItem as RemoteGame;
                if (found == null)
                {
                    return;
                }

                var mine = version;
                Func<bool> current = () => mine == version;
                more.IsEnabled = false;
                status.Text = "Loading more pictures...";
                try
                {
                    var next = await sources.SgdbPage(found, kind, style(), page + 1);
                    if (!current())
                    {
                        return;
                    }

                    page++;
                    if (next.Count < ImageParsing.SgdbPageSize)
                    {
                        more.Visibility = Visibility.Collapsed;
                    }

                    var any = await addAll(panel, siteName, next, current);
                    if (current())
                    {
                        status.Text = any ? "Click a picture to use it." : "SteamGridDB has no more pictures in this style.";
                    }
                }
                catch (Exception ex)
                {
                    if (current())
                    {
                        status.Text = ex.Message;
                    }
                }
                finally
                {
                    more.IsEnabled = true;
                }
            };

            Func<Task> search = async () =>
            {
                var mine = ++version;
                games.ItemsSource = null;
                panel.Children.Clear();
                more.Visibility = Visibility.Collapsed;
                status.Text = "Searching " + siteName + "...";
                try
                {
                    var found = await sources.Search(site, game, name.Text.Trim(), kind);
                    if (mine != version)
                    {
                        return;
                    }

                    games.ItemsSource = found;
                    if (found.Count == 0)
                    {
                        status.Text = "Nothing found. Try a shorter or different name.";
                    }
                    else
                    {
                        games.SelectedIndex = 0;
                    }
                }
                catch (Exception ex)
                {
                    if (mine == version)
                    {
                        status.Text = ex.Message;
                    }
                }
            };

            // every other source in turn: a heading you can click to fold it away, a match list, then its pictures
            Func<Task> searchOthers = async () =>
            {
                var mine = ++version;
                Func<bool> current = () => mine == version;
                var sections = new StackPanel();
                scroll.Content = sections;
                var skipped = new List<ImageSite>();
                var sites = sources.Sections(site, kind, skipped);
                status.Text = "Searching...";
                var tasks = new List<Task>();
                foreach (var one in sites)
                {
                    var section = new Section(one.Item3);
                    sections.Children.Add(section.Root);
                    tasks.Add(Fill(sources, one.Item1, game, name.Text.Trim(), one.Item2, section, addAll, current));
                }

                await Task.WhenAll(tasks);
                if (!current())
                {
                    return;
                }

                var text = sites.Count == 0 ? "No other source has pictures of this type."
                    : "Click a picture to use it. Click a heading to fold that source away; pick another match beside it if the first is the wrong game.";
                if (sites.Any(s => s.Item1 == ImageSite.Rawg))
                {
                    text += " Pictures from RAWG (rawg.io).";
                }

                if (skipped.Count > 0)
                {
                    text += " Not searched (no key or database): " + string.Join(", ", skipped.Select(s => ImageSources.SiteName(s))) + ". Keys go in Open Toolkit, Setup, Image Sources Setup.";
                }

                status.Text = text;
            };

            games.SelectionChanged += async delegate { await show(); };
            styles.SelectionChanged += async delegate { await show(); };
            Func<Task> run = others ? searchOthers : search;
            ((Button)content.FindName("btnSearch")).Click += async delegate { await run(); };
            name.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await run();
                }
            };
            name.Text = game.Name;
            window.Loaded += async delegate { await run(); };

            return window.ShowDialog() == true ? chosen : null;
        }

        /// <summary>One source's part of the window: a heading that folds the pictures away, a list of the games it found, and its pictures.</summary>
        private class Section
        {
            public readonly StackPanel Root = new StackPanel();
            public readonly TextBlock Arrow = new TextBlock { Text = "▼", FontSize = 12, Width = 18, VerticalAlignment = VerticalAlignment.Center };
            public readonly TextBlock Heading = new TextBlock { FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            public readonly ComboBox Matches = new ComboBox { Width = 300, Visibility = Visibility.Collapsed, Margin = new Thickness(12, 0, 0, 0) };
            public readonly WrapPanel Pictures = new WrapPanel();
            private readonly string title;

            public Section(string title)
            {
                this.title = title;
                Arrow.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                Heading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                Heading.Text = title + " - searching...";
                Matches.ToolTip = "The game this source found. Pick another if it's the wrong one.";

                var clickable = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = Cursors.Hand };
                clickable.Children.Add(Arrow);
                clickable.Children.Add(Heading);
                clickable.MouseLeftButtonUp += delegate { Fold(Pictures.Visibility == Visibility.Visible); };
                clickable.ToolTip = "Click to fold or unfold this source";

                var top = new DockPanel { Margin = new Thickness(6, 10, 6, 2), LastChildFill = false };
                top.Children.Add(clickable);
                DockPanel.SetDock(Matches, Dock.Right);
                top.Children.Add(Matches);
                Root.Children.Add(top);
                Root.Children.Add(new Border
                {
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)),
                    Margin = new Thickness(6, 0, 6, 8)
                });
                Root.Children.Add(Pictures);
            }

            public void Fold(bool folded)
            {
                Pictures.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
                Arrow.Text = folded ? "▶" : "▼";
            }

            public void Say(string text, bool faded)
            {
                Heading.Text = title + " - " + text;
                Heading.Opacity = faded ? 0.6 : 1;
            }
        }

        /// <summary>One source's section: its best match, then that game's pictures; another match can be picked from the list.</summary>
        private static async Task Fill(ImageSources sources, ImageSite site, Game game, string name, ImageKind kind, Section section,
            Func<Panel, string, List<RemoteImage>, Func<bool>, Task<bool>> addAll, Func<bool> current)
        {
            var title = ImageSources.SiteName(site);
            if (site == ImageSite.Steam && kind == ImageKind.Screenshot)
            {
                title = "Steam Screenshots";
            }

            try
            {
                var found = await sources.Search(site, game, name, kind);
                if (!current())
                {
                    return;
                }

                if (found.Count == 0)
                {
                    section.Say("nothing found", true);
                    return;
                }

                var version = 0;
                Func<RemoteGame, Task> load = async match =>
                {
                    var mine = ++version;
                    Func<bool> stillHere = () => current() && mine == version;
                    section.Pictures.Children.Clear();
                    section.Say("loading " + match.Name + "...", false);
                    try
                    {
                        var images = await sources.Images(site, match, kind);
                        if (!stillHere())
                        {
                            return;
                        }

                        if (images.Count == 0)
                        {
                            section.Say("no pictures of this type (" + match.Name + ")", true);
                            return;
                        }

                        section.Say(match.Name, false);
                        var any = await addAll(section.Pictures, title, images, stillHere);
                        if (stillHere() && !any)
                        {
                            section.Say("no pictures could be loaded (" + match.Name + ")", true);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (stillHere())
                        {
                            section.Say(ex.Message, true);
                        }
                    }
                };

                if (found.Count > 1)
                {
                    section.Matches.ItemsSource = found;
                    section.Matches.SelectedIndex = 0;
                    section.Matches.Visibility = Visibility.Visible;
                    section.Matches.SelectionChanged += async delegate
                    {
                        var match = section.Matches.SelectedItem as RemoteGame;
                        if (match != null)
                        {
                            section.Fold(false);
                            await load(match);
                        }
                    };
                }

                await load(found[0]);
            }
            catch (Exception ex)
            {
                if (current())
                {
                    section.Say(ex.Message, true);
                }
            }
        }

        internal static BitmapSource Thumb(byte[] bytes)
        {
            if (bytes == null)
            {
                return null;
            }

            try
            {
                var image = new BitmapImage();
                using (var stream = new MemoryStream(bytes))
                {
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 480;
                    image.StreamSource = stream;
                    image.EndInit();
                }

                image.Freeze();
                return image;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static double[] LoadSize(string file)
        {
            try
            {
                if (File.Exists(file))
                {
                    var parts = File.ReadAllText(file).Split(',');
                    double w, h;
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (parts.Length == 2 && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, inv, out w)
                        && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out h) && w >= 640 && h >= 420)
                    {
                        return new[] { w, h };
                    }
                }
            }
            catch (Exception)
            {
            }

            return new[] { 1180.0, 820.0 };
        }

        private static void SaveSize(string file, double width, double height)
        {
            try
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                File.WriteAllText(file, Math.Round(width).ToString(inv) + "," + Math.Round(height).ToString(inv));
            }
            catch (Exception)
            {
            }
        }
    }
}
