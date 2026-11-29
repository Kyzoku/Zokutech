using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace ScreenshotGallery
{
    /// <summary>
    /// The screenshot viewer shown in the game details (theme element "ScreenshotGallery_Viewer").
    /// Rules this control follows so it never fights the details page:
    ///  - nothing in it can take keyboard focus,
    ///  - BringIntoView requests from inside it are swallowed, so the page never scrolls to it,
    ///  - the thumbnail strip is scrolled by hand (ScrollToHorizontalOffset), which doesn't bubble,
    ///  - the mouse wheel over the strip scrolls the page (hold Shift to scroll the strip).
    /// </summary>
    public class ViewerControl : PluginUserControl
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        private readonly ScreenshotGalleryPlugin plugin;
        private readonly DispatcherTimer debounce;

        private readonly Grid root;
        private readonly Border mainArea;
        private readonly Image mainImage;
        private readonly TextBlock mainStatus;
        private readonly Button prevButton;
        private readonly Button nextButton;
        private readonly TextBlock infoText;
        private readonly ScrollViewer strip;
        private readonly StackPanel stripPanel;
        private readonly TextBlock emptyText;

        private Game game;
        private List<Shot> shots = new List<Shot>();
        private string shotsSource;
        private int index = -1;
        private double aspect = 16.0 / 9.0; // width / height of the image being shown
        private int version;        // bumps on every new lookup (game change / reload)
        private int displayVersion; // bumps every time the shown set changes; image loads check it
        private CancellationTokenSource cts;

        public ViewerControl(ScreenshotGalleryPlugin plugin)
        {
            this.plugin = plugin;
            Focusable = false;
            IsTabStop = false;
            FocusVisualStyle = null;

            // Swallow every "scroll me into view" request coming from inside this control.
            AddHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(OnRequestBringIntoView), true);

            debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            debounce.Tick += delegate
            {
                debounce.Stop();
                Load(false);
            };

            root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- main image
            var mainGrid = new Grid { ClipToBounds = true };
            mainImage = new Image
            {
                Stretch = Stretch.Uniform,
                Cursor = Cursors.Hand,
                Focusable = false,
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(mainImage, BitmapScalingMode.HighQuality);
            mainImage.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OpenFullscreen();
            };
            mainImage.ToolTip = "Click to view full size";

            mainStatus = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.85,
                Text = string.Empty
            };

            prevButton = MakeNavButton("‹", HorizontalAlignment.Left);
            nextButton = MakeNavButton("›", HorizontalAlignment.Right);
            prevButton.Click += delegate { Step(-1); };
            nextButton.Click += delegate { Step(1); };

            mainGrid.Children.Add(mainStatus);
            mainGrid.Children.Add(mainImage);
            mainGrid.Children.Add(prevButton);
            mainGrid.Children.Add(nextButton);

            mainArea = new Border
            {
                Child = mainGrid,
                // No backing colour: a dark box behind the image made the panel look brighter than its neighbours.
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(3),
                Height = 200
            };
            mainArea.MouseEnter += delegate { SetNavVisible(true); };
            mainArea.MouseLeave += delegate { SetNavVisible(false); };
            Grid.SetRow(mainArea, 0);
            root.Children.Add(mainArea);

            // ---- "Steam · 3 / 12"
            infoText = new TextBlock
            {
                FontSize = 13,
                Margin = new Thickness(2, 4, 2, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(infoText, 1);
            root.Children.Add(infoText);

            // ---- thumbnails
            stripPanel = new StackPanel { Orientation = Orientation.Horizontal };
            strip = new ScrollViewer
            {
                Content = stripPanel,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.HorizontalOnly,
                Focusable = false,
                IsTabStop = false,
                Margin = new Thickness(0, 4, 0, 0)
            };
            strip.PreviewMouseWheel += OnStripMouseWheel;
            Grid.SetRow(strip, 2);
            root.Children.Add(strip);

            // ---- empty
            emptyText = new TextBlock
            {
                Text = "No screenshots found",
                Opacity = 0.85,
                Margin = new Thickness(2, 4, 2, 4),
                Visibility = Visibility.Collapsed
            };
            Grid.SetRow(emptyText, 3);
            root.Children.Add(emptyText);

            // Use the theme's normal text colour (the default was far too dark on Helium).
            infoText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            mainStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            Content = root;
            SizeChanged += delegate { UpdateMainHeight(); };
            ShowNothing(string.Empty);
        }

        private GallerySettings Settings
        {
            get { return plugin.SettingsVm.Settings; }
        }

        public Game CurrentGame
        {
            get { return game; }
        }

        // ------------------------------------------------------------ loading

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            var sameGame = oldContext != null && newContext != null && oldContext.Id == newContext.Id;
            game = newContext;
            if (sameGame && shots.Count > 0)
            {
                return;
            }

            CancelWork();
            var myVersion = ++version;
            debounce.Stop();
            shots = new List<Shot>();
            index = -1;

            if (newContext == null)
            {
                ShowNothing(string.Empty);
                return;
            }

            // Cached results show instantly (no web, no waiting); only the web lookup is delayed.
            CacheEntry cached = null;
            try
            {
                var ov = plugin.Service.GetOverride(newContext.Id);
                if (ov == null || !ov.Excluded)
                {
                    cached = plugin.Service.GetCached(newContext);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: cache read failed");
            }

            if (cached != null && cached.Shots.Count > 0)
            {
                ShowShots(newContext, myVersion, cached, null);
                if (!plugin.Service.IsStale(cached))
                {
                    return;
                }
            }
            else
            {
                ShowNothing(string.Empty);
            }

            // Wait a moment so scrolling through the list doesn't fire a lookup for every game.
            debounce.Stop();
            debounce.Start();
        }

        /// <summary>Reloads from the cache (and the web if needed). force = ignore the cache age.</summary>
        public async void Load(bool force)
        {
            var g = game;
            if (g == null)
            {
                return;
            }

            CancelWork();
            var myVersion = ++version;
            cts = new CancellationTokenSource();
            var token = cts.Token;

            try
            {
                var service = plugin.Service;
                var ov = service.GetOverride(g.Id);
                if (ov != null && ov.Excluded)
                {
                    shots = new List<Shot>();
                    ShowShots(g, myVersion, null, "Screenshots turned off for this game");
                    return;
                }

                var cached = await Task.Run(() => service.GetCached(g));
                if (myVersion != version)
                {
                    return;
                }

                if (cached != null && cached.Shots.Count > 0 && !IsShowing(cached))
                {
                    ShowShots(g, myVersion, cached, null);
                }

                var needFetch = force || (Settings.AutoFetch && service.IsStale(cached));
                if (!needFetch)
                {
                    if (cached == null || cached.Shots.Count == 0)
                    {
                        ShowShots(g, myVersion, cached, Settings.AutoFetch ? null : "Not looked up yet (right-click the game → Screenshot Gallery)");
                    }

                    return;
                }

                if (cached == null || cached.Shots.Count == 0)
                {
                    ShowNothing("Looking for screenshots…");
                    plugin.ReportState(g, 0, true);
                }

                // Not tied to this viewer's lifetime: if you click away, the result is still cached for later.
                var fresh = await service.FetchAsync(g, CancellationToken.None);
                if (myVersion != version || token.IsCancellationRequested)
                {
                    return;
                }

                if (fresh == null || !IsShowing(fresh) || fresh.Shots.Count == 0)
                {
                    ShowShots(g, myVersion, fresh,
                        fresh != null && fresh.Failed ? "Couldn't reach the screenshot sites right now; it will try again next time" : null);
                }
            }
            catch (OperationCanceledException)
            {
                // A batch lookup for this game was cancelled; show whatever is cached.
                if (myVersion == version)
                {
                    ShowShots(g, myVersion, plugin.Service.GetCached(g), null);
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "ScreenshotGallery: loading failed for " + g.Name);
                if (myVersion == version)
                {
                    ShowNothing("Couldn't load screenshots");
                }
            }
        }

        /// <summary>True when the viewer already shows exactly these screenshots (avoids rebuilding/flicker).</summary>
        private bool IsShowing(CacheEntry entry)
        {
            if (entry == null || shots.Count == 0 || entry.Shots.Count != shots.Count)
            {
                return false;
            }

            for (var i = 0; i < shots.Count; i++)
            {
                if (!string.Equals(shots[i].Full, entry.Shots[i].Full, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private void CancelWork()
        {
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch
                {
                }

                cts.Dispose();
                cts = null;
            }
        }

        // ------------------------------------------------------------ display

        private void ShowNothing(string status)
        {
            displayVersion++;
            mainImage.Source = null;
            mainStatus.Text = status;
            stripPanel.Children.Clear();
            infoText.Text = string.Empty;
            emptyText.Visibility = Visibility.Collapsed;

            var busy = !string.IsNullOrEmpty(status);
            mainArea.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            infoText.Visibility = Visibility.Collapsed;
            strip.Visibility = Visibility.Collapsed;
            SetNavVisible(false);
            UpdateMainHeight();
        }

        private void ShowShots(Game g, int myVersion, CacheEntry entry, string emptyMessage)
        {
            var shown = ++displayVersion;
            shots = entry == null ? new List<Shot>() : entry.Shots.ToList();
            shotsSource = entry == null ? null : entry.Source;
            stripPanel.Children.Clear();
            plugin.ReportState(g, shots.Count, false);

            if (shots.Count == 0)
            {
                index = -1;
                mainImage.Source = null;
                mainStatus.Text = string.Empty;
                mainArea.Visibility = Visibility.Collapsed;
                infoText.Visibility = Visibility.Collapsed;
                strip.Visibility = Visibility.Collapsed;
                emptyText.Text = emptyMessage ?? "No screenshots found";
                emptyText.Visibility = Settings.ShowEmptyMessage || emptyMessage != null ? Visibility.Visible : Visibility.Collapsed;
                return;
            }

            emptyText.Visibility = Visibility.Collapsed;
            mainArea.Visibility = Visibility.Visible;
            infoText.Visibility = Settings.ShowSourceLabel ? Visibility.Visible : Visibility.Collapsed;
            strip.Visibility = Settings.ShowThumbnails && shots.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            strip.ScrollToHorizontalOffset(0);
            UpdateMainHeight();

            var thumbHeight = Settings.ThumbHeight;
            for (var i = 0; i < shots.Count; i++)
            {
                var thumbImage = new Image { Stretch = Stretch.UniformToFill, Focusable = false };
                RenderOptions.SetBitmapScalingMode(thumbImage, BitmapScalingMode.HighQuality);
                var border = new Border
                {
                    Height = thumbHeight,
                    Width = Math.Round(thumbHeight * 16.0 / 9.0),
                    Margin = new Thickness(0, 0, 4, 0),
                    BorderThickness = new Thickness(2),
                    BorderBrush = Brushes.Transparent,
                    Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)),
                    Child = thumbImage,
                    Cursor = Cursors.Hand,
                    Focusable = false,
                    Tag = i
                };
                border.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    Select((int)((Border)s).Tag);
                };
                stripPanel.Children.Add(border);

                if (Settings.ShowThumbnails && shots.Count > 1)
                {
                    LoadInto(thumbImage, g.Id, shots[i].Thumb, (int)Math.Round(thumbHeight * 1.5), true, shown);
                }
            }

            Select(0);
        }

        private void Select(int i)
        {
            if (shots.Count == 0)
            {
                return;
            }

            if (i < 0)
            {
                i = shots.Count - 1;
            }
            else if (i >= shots.Count)
            {
                i = 0;
            }

            index = i;
            var shot = shots[i];

            for (var n = 0; n < stripPanel.Children.Count; n++)
            {
                var b = stripPanel.Children[n] as Border;
                if (b != null)
                {
                    b.BorderBrush = n == i ? AccentBrush() : Brushes.Transparent;
                }
            }

            if (Settings.ShowSourceLabel)
            {
                infoText.Text = (shot.Source ?? shotsSource ?? string.Empty) + "  ·  " + (i + 1) + " / " + shots.Count;
            }

            mainStatus.Text = "Loading…";
            mainImage.Source = null;

            // Show the (already loaded) thumbnail right away, then swap in the full image.
            var thumbBorder = i < stripPanel.Children.Count ? stripPanel.Children[i] as Border : null;
            var thumbImage = thumbBorder == null ? null : thumbBorder.Child as Image;
            if (thumbImage != null && thumbImage.Source != null)
            {
                SetMainSource(thumbImage.Source);
                mainStatus.Text = string.Empty;
            }

            var g = game;
            if (g != null)
            {
                LoadInto(mainImage, g.Id, shot.Full, 1920, false, displayVersion);
                if (i + 1 < shots.Count)
                {
                    PrefetchAsync(g.Id, shots[i + 1].Full);
                }
            }

            KeepThumbVisible(i);
        }

        private void Step(int delta)
        {
            if (shots.Count > 0)
            {
                Select(index + delta);
            }
        }

        private async void LoadInto(Image target, Guid gameId, string url, int decodeSize, bool isThumb, int myVersion)
        {
            try
            {
                var path = await plugin.Service.GetLocalImageAsync(gameId, url, isThumb ? ImageKind.Thumb : ImageKind.Display);
                if (myVersion != displayVersion || path == null)
                {
                    if (!isThumb && myVersion == displayVersion && mainImage.Source == null)
                    {
                        mainStatus.Text = "Couldn't load image";
                    }

                    return;
                }

                var bmp = await Task.Run(() => LoadBitmap(path, decodeSize, isThumb));
                if (myVersion != displayVersion)
                {
                    return;
                }

                if (!isThumb && (index < 0 || index >= shots.Count || shots[index].Full != url))
                {
                    return; // user already moved on
                }

                if (bmp != null)
                {
                    if (target == mainImage)
                    {
                        SetMainSource(bmp);
                    }
                    else
                    {
                        target.Source = bmp;
                    }
                }

                if (!isThumb)
                {
                    mainStatus.Text = target.Source == null ? "Couldn't load image" : string.Empty;
                }
                else if (bmp != null && index >= 0 && index < shots.Count && shots[index].Thumb == url && mainImage.Source == null)
                {
                    SetMainSource(bmp); // placeholder until the full image arrives
                    mainStatus.Text = string.Empty;
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: image load failed");
            }
        }

        private async void PrefetchAsync(Guid gameId, string url)
        {
            try
            {
                await plugin.Service.GetLocalImageAsync(gameId, url, ImageKind.Display);
            }
            catch
            {
            }
        }

        internal static BitmapImage LoadBitmap(string path, int decodeSize, bool byHeight)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    if (decodeSize > 0)
                    {
                        if (byHeight)
                        {
                            bmp.DecodePixelHeight = decodeSize;
                        }
                        else
                        {
                            bmp.DecodePixelWidth = decodeSize;
                        }
                    }

                    bmp.StreamSource = fs;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private void KeepThumbVisible(int i)
        {
            if (strip.Visibility != Visibility.Visible || i < 0 || i >= stripPanel.Children.Count)
            {
                return;
            }

            // Wait for layout, then scroll the strip only (never the page).
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (i >= stripPanel.Children.Count)
                {
                    return;
                }

                var item = stripPanel.Children[i] as FrameworkElement;
                if (item == null || item.ActualWidth <= 0)
                {
                    return;
                }

                double left;
                try
                {
                    left = item.TransformToAncestor(stripPanel).Transform(new Point(0, 0)).X;
                }
                catch
                {
                    return;
                }

                var right = left + item.ActualWidth + item.Margin.Right;
                if (left < strip.HorizontalOffset)
                {
                    strip.ScrollToHorizontalOffset(left);
                }
                else if (right > strip.HorizontalOffset + strip.ViewportWidth)
                {
                    strip.ScrollToHorizontalOffset(right - strip.ViewportWidth);
                }
            }), DispatcherPriority.Loaded);
        }

        private void UpdateMainHeight()
        {
            var setHeight = Settings.ImageHeight;
            double h;
            if (setHeight > 0)
            {
                h = setHeight;
            }
            else
            {
                var w = ActualWidth;
                // Match the screenshot's own shape, so there are no empty bars above/below it.
                h = w > 10 ? Math.Round(w / aspect) : 200;
            }

            if (Math.Abs(mainArea.Height - h) > 0.5)
            {
                mainArea.Height = h;
            }
        }

        private void SetMainSource(ImageSource source)
        {
            mainImage.Source = source;
            var bs = source as BitmapSource;
            if (bs != null && bs.PixelWidth > 0 && bs.PixelHeight > 0)
            {
                var a = (double)bs.PixelWidth / bs.PixelHeight;
                a = Math.Max(1.0, Math.Min(3.6, a)); // keep odd shapes (portrait, ultra-wide) sensible
                if (Math.Abs(a - aspect) > 0.01)
                {
                    aspect = a;
                    UpdateMainHeight();
                }
            }
        }

        private Brush AccentBrush()
        {
            var b = TryFindResource("GlyphBrush") as Brush;
            return b ?? Brushes.White;
        }

        private Button MakeNavButton(string text, HorizontalAlignment side)
        {
            var b = new Button
            {
                Content = text,
                FontSize = 34,
                Width = 44,
                Padding = new Thickness(0, 0, 0, 6),
                HorizontalAlignment = side,
                VerticalAlignment = VerticalAlignment.Stretch,
                Focusable = false,
                IsTabStop = false,
                Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                Opacity = 0,
                Cursor = Cursors.Hand
            };
            return b;
        }

        private void SetNavVisible(bool visible)
        {
            var show = visible && shots.Count > 1;
            prevButton.Opacity = show ? 1 : 0;
            nextButton.Opacity = show ? 1 : 0;
            prevButton.IsHitTestVisible = show;
            nextButton.IsHitTestVisible = show;
        }

        // ------------------------------------------------------------ page-friendly input

        private static void OnRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
        {
            e.Handled = true;
        }

        private void OnStripMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                strip.ScrollToHorizontalOffset(strip.HorizontalOffset - e.Delta);
                e.Handled = true;
                return;
            }

            // Hand the wheel to whatever is around us, so the details page keeps scrolling.
            e.Handled = true;
            var parent = VisualTreeHelper.GetParent(this) as UIElement;
            if (parent != null)
            {
                var args = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = this
                };
                parent.RaiseEvent(args);
            }
        }

        // ------------------------------------------------------------ fullscreen

        private void OpenFullscreen()
        {
            var g = game;
            if (g == null || shots.Count == 0 || index < 0)
            {
                return;
            }

            try
            {
                var viewer = new FullscreenViewer(plugin, g, shots, index);
                viewer.Closed += delegate
                {
                    if (game != null && game.Id == g.Id && viewer.CurrentIndex != index)
                    {
                        Select(viewer.CurrentIndex);
                    }
                };
                viewer.Show();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "ScreenshotGallery: fullscreen viewer failed");
            }
        }
    }
}
