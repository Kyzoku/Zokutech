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
    /// <summary>Thumbnails from one site; clicking one downloads the full picture.</summary>
    internal static class ImagePicker
    {
        private const string Xaml = @"
<DockPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
           xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"">
    <DockPanel DockPanel.Dock=""Top"">
        <Button x:Name=""btnSearch"" DockPanel.Dock=""Right"" Content=""Search"" Padding=""12,3"" Margin=""8,0,0,0""/>
        <TextBox x:Name=""txtName""/>
    </DockPanel>
    <ComboBox x:Name=""cmbGames"" DockPanel.Dock=""Top"" Margin=""0,8,0,0""/>
    <TextBlock x:Name=""txtStatus"" DockPanel.Dock=""Top"" Foreground=""{DynamicResource TextBrush}"" TextWrapping=""Wrap"" Margin=""0,8,0,8""/>
    <Button DockPanel.Dock=""Bottom"" Content=""Cancel"" IsCancel=""True"" Padding=""15,5"" Margin=""0,12,0,0"" HorizontalAlignment=""Right""/>
    <ScrollViewer x:Name=""scrImages"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"" Background=""#40000000""/>
</DockPanel>";

        /// <summary>The chosen picture saved into "folder", or null if nothing was chosen. With ImageSite.Others every other source gets its own section.</summary>
        public static string Pick(IPlayniteAPI api, ImageSources sources, ImageSite site, Game game, ImageKind kind, string folder)
        {
            var content = (FrameworkElement)XamlReader.Parse(Xaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var siteName = ImageSources.SiteName(site);
            var others = site == ImageSite.Others || site == ImageSite.SteamPlus; // a window with a section for each search
            window.Title = siteName + " - " + kind + " for " + game.Name;
            window.Content = content;
            window.Width = 900;
            window.Height = 700;
            window.ResizeMode = ResizeMode.CanResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var name = (TextBox)content.FindName("txtName");
            var games = (ComboBox)content.FindName("cmbGames");
            var status = (TextBlock)content.FindName("txtStatus");
            var scroll = (ScrollViewer)content.FindName("scrImages");
            var panel = new WrapPanel();
            scroll.Content = panel;
            if (others)
            {
                games.Visibility = Visibility.Collapsed; // each source uses its best match; the name box above changes the search
            }

            string chosen = null;
            var version = 0; // answers to an older search or game choice are ignored
            var busy = false;
            var gate = new SemaphoreSlim(6);

            // a clickable picture; clicking downloads the full size
            Action<Panel, string, RemoteImage, BitmapSource> addImage = (target, origin, image, thumb) =>
            {
                var stack = new StackPanel();
                stack.Children.Add(new Image
                {
                    Source = thumb,
                    Width = kind == ImageKind.Cover ? 150 : 260,
                    Height = kind == ImageKind.Cover ? 225 : 146,
                    Stretch = Stretch.Uniform
                });
                var label = new TextBlock
                {
                    Text = image.Label,
                    MaxWidth = kind == ImageKind.Cover ? 150 : 260,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                stack.Children.Add(label);
                var button = new Button { Content = stack, Margin = new Thickness(6), Padding = new Thickness(4) };
                if (kind == ImageKind.Logo)
                {
                    // grey shows both white and black logos
                    button.Background = Brushes.Gray;
                }

                button.Click += async delegate
                {
                    if (busy)
                    {
                        return;
                    }

                    busy = true;
                    status.Text = "Downloading...";
                    var bytes = await ImageSources.Download(image.Full);
                    if (bytes == null && image.Fallback != null)
                    {
                        bytes = await ImageSources.Download(image.Fallback);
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

                    var png = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
                    chosen = System.IO.Path.Combine(folder, origin + (png ? ".png" : ".jpg"));
                    File.WriteAllBytes(chosen, bytes);
                    window.DialogResult = true;
                };
                target.Children.Add(button);
            };

            Func<Task> show = async () =>
            {
                var found = games.SelectedItem as RemoteGame;
                if (found == null)
                {
                    return;
                }

                var mine = ++version;
                panel.Children.Clear();
                status.Text = "Loading pictures...";
                try
                {
                    var images = await sources.Images(site, found, kind);
                    var thumbs = await Thumbs(images, gate);
                    if (mine != version)
                    {
                        return;
                    }

                    for (var i = 0; i < images.Count; i++)
                    {
                        if (thumbs[i] != null)
                        {
                            addImage(panel, siteName, images[i], thumbs[i]);
                        }
                    }

                    status.Text = panel.Children.Count == 0
                        ? "No pictures of this type for this game. Try another match above, or another name."
                        : "Click a picture to use it." + (site == ImageSite.Rawg ? " Pictures from RAWG (rawg.io)." : string.Empty);
                }
                catch (Exception ex)
                {
                    if (mine == version)
                    {
                        status.Text = ex.Message;
                    }
                }
            };

            Func<Task> search = async () =>
            {
                var mine = ++version;
                games.ItemsSource = null;
                panel.Children.Clear();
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

            // every other source in turn: a heading and a line, then its pictures, filled in as each one answers
            Func<Task> searchOthers = async () =>
            {
                var mine = ++version;
                var sections = new StackPanel();
                scroll.Content = sections;
                var skipped = new List<ImageSite>();
                var sites = sources.Sections(site, kind, skipped);
                status.Text = "Searching...";
                var tasks = new List<Task>();
                foreach (var one in sites)
                {
                    var current = one.Item1;
                    var currentKind = one.Item2;
                    var title = one.Item3;
                    var heading = new TextBlock { FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(6, 10, 0, 2), Text = title + " - searching..." };
                    heading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    var line = new Border
                    {
                        BorderThickness = new Thickness(0, 0, 0, 1),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)),
                        Margin = new Thickness(6, 0, 6, 8)
                    };
                    var wrap = new WrapPanel();
                    sections.Children.Add(heading);
                    sections.Children.Add(line);
                    sections.Children.Add(wrap);
                    tasks.Add(Fill(sources, current, game, name.Text.Trim(), currentKind, gate, heading, wrap, title, addImage, () => mine == version));
                }

                await Task.WhenAll(tasks);
                if (mine != version)
                {
                    return;
                }

                var text = sites.Count == 0 ? "No other source has pictures of this type." : "Click a picture to use it.";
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

        /// <summary>One source's section: its best match, then that game's pictures.</summary>
        private static async Task Fill(ImageSources sources, ImageSite site, Game game, string name, ImageKind kind, SemaphoreSlim gate,
            TextBlock heading, WrapPanel wrap, string title, Action<Panel, string, RemoteImage, BitmapSource> addImage, Func<bool> current)
        {
            try
            {
                var found = await sources.Search(site, game, name, kind);
                if (!current())
                {
                    return;
                }

                if (found.Count == 0)
                {
                    heading.Text = title + " - nothing found";
                    heading.Opacity = 0.6;
                    return;
                }

                var best = found[0];
                var images = await sources.Images(site, best, kind);
                if (!current())
                {
                    return;
                }

                if (images.Count == 0)
                {
                    heading.Text = title + " - no pictures of this type (" + best.Name + ")";
                    heading.Opacity = 0.6;
                    return;
                }

                heading.Text = title + " - " + best.Name;
                var thumbs = await Thumbs(images, gate);
                if (!current())
                {
                    return;
                }

                for (var i = 0; i < images.Count; i++)
                {
                    if (thumbs[i] != null)
                    {
                        addImage(wrap, title, images[i], thumbs[i]);
                    }
                }
            }
            catch (Exception ex)
            {
                if (current())
                {
                    heading.Text = title + " - " + ex.Message;
                    heading.Opacity = 0.6;
                }
            }
        }

        private static Task<BitmapSource[]> Thumbs(List<RemoteImage> images, SemaphoreSlim gate)
        {
            return Task.WhenAll(images.Select(async image =>
            {
                await gate.WaitAsync();
                try
                {
                    var thumb = Thumb(await ImageSources.Download(image.Thumb));
                    return thumb ?? Thumb(await ImageSources.Download(image.Full));
                }
                finally
                {
                    gate.Release();
                }
            }));
        }

        private static BitmapSource Thumb(byte[] bytes)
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
                    image.DecodePixelWidth = 320;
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
    }
}
