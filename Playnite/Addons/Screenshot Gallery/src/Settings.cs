using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace ScreenshotGallery
{
    public class SourceEntry : ObservableObject
    {
        private string key;
        private bool enabled;

        public string Key
        {
            get { return key; }
            set { SetValue(ref key, value); }
        }

        public bool Enabled
        {
            get { return enabled; }
            set { SetValue(ref enabled, value); }
        }

        [DontSerialize]
        public string DisplayName
        {
            get
            {
                switch (Key)
                {
                    case "steam": return "Steam";
                    case "gog": return "GOG";
                    case "igdb": return "IGDB (needs Twitch client ID + secret)";
                    case "rawg": return "RAWG (needs API key)";
                    case "local": return "Local folders";
                    default: return Key;
                }
            }
        }
    }

    public class GallerySettings : ObservableObject
    {
        public static readonly string[] AllSourceKeys = { "steam", "gog", "igdb", "rawg", "local" };

        private ObservableCollection<SourceEntry> sources;
        private bool combineSources;
        private bool autoFetch = true;
        private bool steamNameSearch = true;
        private int maxShots;
        private int refreshDays = 30;
        private int emptyRetryDays = 7;
        private string igdbClientId;
        private string igdbClientSecret;
        private string rawgApiKey;
        private string localFolders;
        private double imageHeight;
        private double thumbHeight = 64;
        private bool showThumbnails = true;
        private bool showSourceLabel = true;
        private bool showEmptyMessage = true;
        private int minShots = 4;
        private bool localSubfolders;
        private int maxCacheMB = 2048;

        /// <summary>Order = the order sources are tried. Not created in the constructor on purpose (see Normalize).</summary>
        public ObservableCollection<SourceEntry> Sources
        {
            get { return sources; }
            set { SetValue(ref sources, value); }
        }

        public bool CombineSources { get { return combineSources; } set { SetValue(ref combineSources, value); } }
        public bool AutoFetch { get { return autoFetch; } set { SetValue(ref autoFetch, value); } }
        public bool SteamNameSearch { get { return steamNameSearch; } set { SetValue(ref steamNameSearch, value); } }
        public int MaxShots { get { return maxShots; } set { SetValue(ref maxShots, value); } }
        public int RefreshDays { get { return refreshDays; } set { SetValue(ref refreshDays, value); } }
        public int EmptyRetryDays { get { return emptyRetryDays; } set { SetValue(ref emptyRetryDays, value); } }
        public string IgdbClientId { get { return igdbClientId; } set { SetValue(ref igdbClientId, value); } }
        public string IgdbClientSecret { get { return igdbClientSecret; } set { SetValue(ref igdbClientSecret, value); } }
        public string RawgApiKey { get { return rawgApiKey; } set { SetValue(ref rawgApiKey, value); } }
        public string LocalFolders { get { return localFolders; } set { SetValue(ref localFolders, value); } }

        /// <summary>0 = automatic (height follows the screenshot's shape).</summary>
        public double ImageHeight { get { return imageHeight; } set { SetValue(ref imageHeight, value); } }
        public double ThumbHeight { get { return thumbHeight; } set { SetValue(ref thumbHeight, value); } }
        public bool ShowThumbnails { get { return showThumbnails; } set { SetValue(ref showThumbnails, value); } }
        public bool ShowSourceLabel { get { return showSourceLabel; } set { SetValue(ref showSourceLabel, value); } }
        public bool ShowEmptyMessage { get { return showEmptyMessage; } set { SetValue(ref showEmptyMessage, value); } }

        /// <summary>If the first source has fewer than this, keep trying the next ones (0 = off).</summary>
        public int MinShots { get { return minShots; } set { SetValue(ref minShots, value); } }
        public bool LocalSubfolders { get { return localSubfolders; } set { SetValue(ref localSubfolders, value); } }

        /// <summary>Disk space limit for downloaded images, in MB (0 = no limit). Least recently used go first.</summary>
        public int MaxCacheMB { get { return maxCacheMB; } set { SetValue(ref maxCacheMB, value); } }

        /// <summary>Fills in defaults and removes duplicates/unknown sources after loading.</summary>
        public void Normalize()
        {
            var list = new ObservableCollection<SourceEntry>();
            var seen = new HashSet<string>();
            if (Sources != null)
            {
                foreach (var s in Sources)
                {
                    if (s != null && s.Key != null && AllSourceKeys.Contains(s.Key) && seen.Add(s.Key))
                    {
                        list.Add(s);
                    }
                }
            }

            foreach (var key in AllSourceKeys)
            {
                if (seen.Add(key))
                {
                    list.Add(new SourceEntry { Key = key, Enabled = key == "steam" || key == "gog" || key == "local" });
                }
            }

            Sources = list;
            if (RefreshDays < 1) RefreshDays = 1;
            if (EmptyRetryDays < 1) EmptyRetryDays = 1;
            if (MaxShots < 0) MaxShots = 0;
            if (MinShots < 0) MinShots = 0;
            if (MaxCacheMB < 0) MaxCacheMB = 0;
            if (ImageHeight < 0) ImageHeight = 0;
            if (ThumbHeight < 32) ThumbHeight = 32;
        }
    }

    /// <summary>
    /// What Playnite gets from GetSettings(). Also exposed to themes:
    /// {PluginSettings Plugin=ScreenshotGallery, Path=HasScreenshots}
    /// </summary>
    public class GallerySettingsViewModel : ObservableObject, ISettings
    {
        private readonly ScreenshotGalleryPlugin plugin;
        private GallerySettings settings;
        private GallerySettings editingBackup;
        private bool hasScreenshots;
        private int screenshotCount;
        private bool isLoading;
        private string cacheInfo = "Counting\u2026";

        public GallerySettingsViewModel(ScreenshotGalleryPlugin plugin)
        {
            this.plugin = plugin;
            var saved = plugin.LoadPluginSettings<GallerySettings>();
            settings = saved ?? new GallerySettings();
            settings.Normalize();
        }

        public GallerySettings Settings
        {
            get { return settings; }
            set { SetValue(ref settings, value); }
        }

        // ---- live state for themes (for the selected game)
        public bool HasScreenshots { get { return hasScreenshots; } set { SetValue(ref hasScreenshots, value); } }
        public int ScreenshotCount { get { return screenshotCount; } set { SetValue(ref screenshotCount, value); } }
        public bool IsLoading { get { return isLoading; } set { SetValue(ref isLoading, value); } }

        // ---- settings page
        [DontSerialize]
        public string CacheInfo { get { return cacheInfo; } set { SetValue(ref cacheInfo, value); } }

        public async void RefreshCacheInfo()
        {
            CacheInfo = "Counting\u2026";
            try
            {
                var stats = await System.Threading.Tasks.Task.Run(() => plugin.Service.GetCacheStats());
                CacheInfo = stats.Item1 + " games, " + FormatSize(stats.Item2) + " on disk";
            }
            catch (Exception)
            {
                CacheInfo = "Couldn't read the cache folder";
            }
        }

        public void ClearAllCache()
        {
            if (plugin.PlayniteApi.Dialogs.ShowMessage(
                    "Delete all cached screenshot lists and downloaded images?\n\nThey'll be looked up again as you browse. Your manual IDs and settings are kept.",
                    "Screenshot Gallery", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            plugin.Service.ClearAll();
            plugin.OnSettingsSaved();
            RefreshCacheInfo();
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024)
            {
                return (bytes / (1024.0 * 1024 * 1024)).ToString("0.0") + " GB";
            }

            if (bytes >= 1024L * 1024)
            {
                return (bytes / (1024.0 * 1024)).ToString("0") + " MB";
            }

            return (bytes / 1024.0).ToString("0") + " KB";
        }

        public void BeginEdit()
        {
            RefreshCacheInfo();
            editingBackup = Serialization.GetClone(Settings);
        }

        public void CancelEdit()
        {
            if (editingBackup != null)
            {
                editingBackup.Normalize();
                Settings = editingBackup;
            }
        }

        public void EndEdit()
        {
            Settings.Normalize();
            plugin.SavePluginSettings(Settings);
            plugin.OnSettingsSaved();
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            var s = Settings;
            var igdb = s.Sources.FirstOrDefault(x => x.Key == "igdb");
            if (igdb != null && igdb.Enabled &&
                (string.IsNullOrWhiteSpace(s.IgdbClientId) || string.IsNullOrWhiteSpace(s.IgdbClientSecret)))
            {
                errors.Add("IGDB is turned on but the Twitch client ID or secret is empty.");
            }

            var rawg = s.Sources.FirstOrDefault(x => x.Key == "rawg");
            if (rawg != null && rawg.Enabled && string.IsNullOrWhiteSpace(s.RawgApiKey))
            {
                errors.Add("RAWG is turned on but the API key is empty.");
            }

            return errors.Count == 0;
        }
    }

    /// <summary>Settings page, built in code so the add-on compiles without a XAML build step.</summary>
    public class GallerySettingsView : UserControl
    {
        private ListBox sourceList;

        public GallerySettingsView()
        {
            var root = new StackPanel { Margin = new Thickness(20) };

            root.Children.Add(Header("Where to look (tried top to bottom)"));
            root.Children.Add(Note("Tick the sources to use and put them in the order you want. Steam is tried first by default."));

            var sourcesRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var buttons = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            var up = new Button { Content = "Move up", Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(10, 3, 10, 3) };
            var down = new Button { Content = "Move down", Padding = new Thickness(10, 3, 10, 3) };
            up.Click += delegate { MoveSelected(-1); };
            down.Click += delegate { MoveSelected(1); };
            buttons.Children.Add(up);
            buttons.Children.Add(down);
            DockPanel.SetDock(buttons, Dock.Right);
            sourcesRow.Children.Add(buttons);

            sourceList = new ListBox { MinHeight = 130, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Width = 420 };
            sourceList.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Settings.Sources"));
            var template = new DataTemplate();
            // Checkbox and name are separate, so clicking the name selects the row without ticking it.
            var row = new FrameworkElementFactory(typeof(StackPanel));
            row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            var cb = new FrameworkElementFactory(typeof(CheckBox));
            cb.SetBinding(ToggleButton_IsChecked(), new Binding("Enabled") { Mode = BindingMode.TwoWay });
            cb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, new Binding("DisplayName"));
            label.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 2, 0, 2));
            label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            row.AppendChild(cb);
            row.AppendChild(label);
            template.VisualTree = row;
            sourceList.ItemTemplate = template;
            sourcesRow.Children.Add(sourceList);
            root.Children.Add(sourcesRow);

            root.Children.Add(Check("Combine all ticked sources (instead of stopping at the first one that has screenshots)", "Settings.CombineSources"));
            root.Children.Add(Field("If a source has fewer than this many, also use the next one (0 = off)", "Settings.MinShots", 60));
            root.Children.Add(Note("When screenshots from two sources are combined, copies of the same picture (common when the developer gave every store the same images) are removed."));
            root.Children.Add(Check("Steam: search the store by name when the game isn't a Steam game and has no Steam link", "Settings.SteamNameSearch"));
            root.Children.Add(Check("Look up screenshots automatically when a game is selected", "Settings.AutoFetch"));

            root.Children.Add(Header("Keys for optional sources"));
            root.Children.Add(Field("IGDB / Twitch client ID", "Settings.IgdbClientId", 360));
            root.Children.Add(Field("IGDB / Twitch client secret", "Settings.IgdbClientSecret", 360));
            root.Children.Add(Note("Free: create an application at dev.twitch.tv/console (category: Application Integration, OAuth redirect http://localhost)."));
            root.Children.Add(Field("RAWG API key", "Settings.RawgApiKey", 360));
            root.Children.Add(Note("Free: rawg.io/apidocs."));

            root.Children.Add(Header("Local folders"));
            root.Children.Add(Note("One folder per line. You can use {Name}, {InstallDir}, {SteamAppId}, {GameId} and %ENVIRONMENT% variables. Lines starting with # are ignored. Examples:\n" +
                                   "  D:\\Screenshots\\{Name}\n" +
                                   "  {InstallDir}\\screenshots\n" +
                                   "  C:\\Program Files (x86)\\Steam\\userdata\\YOUR_ID\\760\\remote\\{SteamAppId}\\screenshots"));
            var folders = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                MinHeight = 70,
                Width = 620,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 4, 0, 0)
            };
            folders.SetBinding(TextBox.TextProperty, new Binding("Settings.LocalFolders") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            root.Children.Add(folders);
            root.Children.Add(Check("Also look in subfolders of these folders", "Settings.LocalSubfolders"));

            root.Children.Add(Header("Caching"));
            root.Children.Add(Field("Re-check games that have screenshots every (days)", "Settings.RefreshDays", 60));
            root.Children.Add(Field("Re-check games with no screenshots every (days)", "Settings.EmptyRetryDays", 60));
            root.Children.Add(Field("Maximum screenshots per game (0 = all)", "Settings.MaxShots", 60));

            root.Children.Add(Field("Disk space for downloaded screenshots, in MB (0 = no limit)", "Settings.MaxCacheMB", 80));
            root.Children.Add(Note("Thumbnails and panel images are saved as smaller copies (they look the same at the size shown). Full-size originals are only downloaded for the full-size viewer. When the limit is reached, the screenshots you haven't looked at for the longest are deleted; they download again if needed."));

            var cacheRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            var cacheText = new TextBlock { Width = 380, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            cacheText.SetBinding(TextBlock.TextProperty, new Binding("CacheInfo") { StringFormat = "Cache: {0}" });
            var clear = new Button { Content = "Clear all cached screenshots", Padding = new Thickness(10, 3, 10, 3) };
            clear.Click += delegate
            {
                var vm = DataContext as GallerySettingsViewModel;
                if (vm != null)
                {
                    vm.ClearAllCache();
                }
            };
            cacheRow.Children.Add(cacheText);
            cacheRow.Children.Add(clear);
            root.Children.Add(cacheRow);
            root.Children.Add(Note("Screenshots of games you remove from Playnite are deleted automatically."));

            root.Children.Add(Header("Look"));
            root.Children.Add(Field("Main image height in pixels (0 = automatic)", "Settings.ImageHeight", 60));
            root.Children.Add(Field("Thumbnail height in pixels", "Settings.ThumbHeight", 60));
            root.Children.Add(Check("Show the thumbnail strip", "Settings.ShowThumbnails"));
            root.Children.Add(Check("Show where the screenshots came from (e.g. \"GOG · 3 / 12\")", "Settings.ShowSourceLabel"));
            root.Children.Add(Check("Show \"No screenshots found\" instead of hiding the viewer", "Settings.ShowEmptyMessage"));

            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private static DependencyProperty ToggleButton_IsChecked()
        {
            return System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty;
        }

        private void MoveSelected(int delta)
        {
            var vm = DataContext as GallerySettingsViewModel;
            if (vm == null || vm.Settings.Sources == null)
            {
                return;
            }

            var index = sourceList.SelectedIndex;
            var target = index + delta;
            if (index < 0 || target < 0 || target >= vm.Settings.Sources.Count)
            {
                return;
            }

            vm.Settings.Sources.Move(index, target);
            sourceList.SelectedIndex = target;
        }

        private static TextBlock Header(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.Bold,
                FontSize = 15,
                Margin = new Thickness(0, 18, 0, 4)
            };
        }

        private static TextBlock Note(string text)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 2, 0, 2), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
            return t;
        }

        private static CheckBox Check(string text, string path)
        {
            var c = new CheckBox { Content = text, Margin = new Thickness(0, 6, 0, 0) };
            c.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(path) { Mode = BindingMode.TwoWay });
            return c;
        }

        private static DockPanel Field(string label, string path, double width)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = false };
            var l = new TextBlock { Text = label, Width = 380, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var box = new TextBox { Width = width };
            box.SetBinding(TextBox.TextProperty, new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            row.Children.Add(l);
            row.Children.Add(box);
            return row;
        }
    }
}
