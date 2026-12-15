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
    <ScrollViewer VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"" Background=""#40000000"">
        <WrapPanel x:Name=""pnlImages""/>
    </ScrollViewer>
</DockPanel>";

        /// <summary>The chosen picture saved into "folder", or null if nothing was chosen.</summary>
        public static string Pick(IPlayniteAPI api, ImageSources sources, ImageSite site, Game game, ImageKind kind, string folder)
        {
            var content = (FrameworkElement)XamlReader.Parse(Xaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            var siteName = ImageSources.SiteName(site);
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
            var panel = (WrapPanel)content.FindName("pnlImages");
            string chosen = null;
            var version = 0; // answers to an older search or game choice are ignored
            var busy = false;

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
                    var gate = new SemaphoreSlim(6);
                    var thumbs = await Task.WhenAll(images.Select(async image =>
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

                    if (mine != version)
                    {
                        return;
                    }

                    for (var i = 0; i < images.Count; i++)
                    {
                        if (thumbs[i] == null)
                        {
                            continue;
                        }

                        var image = images[i];
                        var stack = new StackPanel();
                        stack.Children.Add(new Image
                        {
                            Source = thumbs[i],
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
                            chosen = Path.Combine(folder, siteName + (png ? ".png" : ".jpg"));
                            File.WriteAllBytes(chosen, bytes);
                            window.DialogResult = true;
                        };
                        panel.Children.Add(button);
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

            games.SelectionChanged += async delegate { await show(); };
            ((Button)content.FindName("btnSearch")).Click += async delegate { await search(); };
            name.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await search();
                }
            };
            name.Text = game.Name;
            window.Loaded += async delegate { await search(); };

            return window.ShowDialog() == true ? chosen : null;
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
