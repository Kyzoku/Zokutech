using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Games page: every game that is not an app, with install status, install size and the tools that keep it right
    /// (installed file, moved games, duplicate copies). It looks like the Dashboard: tiles, theme colors, one main button.
    /// </summary>
    internal partial class AppUpdates
    {
        /// <summary>The widths of the resizable Games columns (Game, Source, Installed, Size, Installed File), shared by the header and every row.</summary>
        public class ColWidths : INotifyPropertyChanged
        {
            private readonly double[] w = { 300, 84, 96, 84, 170 };

            public event PropertyChangedEventHandler PropertyChanged;

            public GridLength W0 { get { return new GridLength(w[0]); } }
            public GridLength W1 { get { return new GridLength(w[1]); } }
            public GridLength W2 { get { return new GridLength(w[2]); } }
            public GridLength W3 { get { return new GridLength(w[3]); } }
            public GridLength W4 { get { return new GridLength(w[4]); } }

            public double Get(int index)
            {
                return w[index];
            }

            public void Set(int index, double value)
            {
                w[index] = Math.Max(50, value);
                var handler = PropertyChanged;
                if (handler != null)
                {
                    handler(this, new PropertyChangedEventArgs("W" + index));
                }
            }

            public string Text()
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                return string.Join(",", w.Select(x => Math.Round(x).ToString(inv)).ToArray());
            }

            public void Load(string text)
            {
                var parts = (text ?? string.Empty).Split(',');
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var parsed = new double[w.Length];
                if (parts.Length != w.Length)
                {
                    return;
                }

                for (var i = 0; i < w.Length; i++)
                {
                    if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, inv, out parsed[i]) || parsed[i] < 50)
                    {
                        return;
                    }
                }

                for (var i = 0; i < w.Length; i++)
                {
                    w[i] = parsed[i];
                }
            }
        }

        /// <summary>One row of the Games page.</summary>
        public class GameLine : INotifyPropertyChanged
        {
            public Guid Id;
            public ColWidths Cols { get; set; }
            public string Name { get; set; }
            public string Source { get; set; }
            public string InstalledText { get; set; }
            public string SizeText { get; set; }
            public string FileText { get; set; }
            public string FileTip { get; set; }
            public string StatusText { get; set; }
            public string StatusTip { get; set; }
            public Brush StatusBrush { get; set; }
            public bool NotInstalled;
            public bool NoFile;
            public bool FolderMissing;
            public bool NotMarked;
            public bool Attention { get { return FolderMissing || NoFile || NotMarked; } }
            public long SizeBytes { get; set; }
            public bool NoArt;
            public bool Duplicate;
            public Action TickChanged;

            private bool ticked;

            public event PropertyChangedEventHandler PropertyChanged;

            public bool IsTicked
            {
                get { return ticked; }
                set
                {
                    if (ticked == value)
                    {
                        return;
                    }

                    ticked = value;
                    var handler = PropertyChanged;
                    if (handler != null)
                    {
                        handler(this, new PropertyChangedEventArgs("IsTicked"));
                    }

                    if (TickChanged != null)
                    {
                        TickChanged();
                    }
                }
            }
        }

        private class SizeEntry
        {
            public long Bytes;
            public DateTime When;
        }

        private const string InstalledCategory = "Installed Games";

        private static readonly string[] GameFilters = { "All", "Needs Attention", "Not Installed", "No Installed File", "Folder Missing", "Not Marked Installed", "Missing Images", "Duplicate Copies" };

        // what the page keeps when it is drawn again after a tool ran
        private static int gamesFilter;
        private static double gamesScroll;
        private static string gamesSearch = string.Empty;
        private static HashSet<Guid> gamesTicked = new HashSet<Guid>();
        private static int gamesSort = 1; // header column: 1 Game, 2 Source, 3 Installed, 4 Size, 5 Installed File, 6 Status
        private static bool gamesSortDown;
        private static readonly string[] SortProperties = { null, "Name", "Source", "InstalledText", "SizeBytes", "FileText", "StatusText" };

        /// <summary>The filter the Games page starts on once (then back to what it had); -1 for none.</summary>
        public static int GamesStartFilter = -1;

        /// <summary>Opens the Toolkit on the Games page; set by the plugin.</summary>
        public Action OpenGames;

        private const string RowXaml =
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<Grid Height='30'>" +
            "<Grid.ColumnDefinitions>" +
            "<ColumnDefinition Width='34'/><ColumnDefinition Width='{Binding Cols.W0}'/><ColumnDefinition Width='{Binding Cols.W1}'/>" +
            "<ColumnDefinition Width='{Binding Cols.W2}'/><ColumnDefinition Width='{Binding Cols.W3}'/><ColumnDefinition Width='{Binding Cols.W4}'/>" +
            "<ColumnDefinition Width='*' MinWidth='120'/>" +
            "</Grid.ColumnDefinitions>" +
            "<CheckBox Grid.Column='0' IsChecked='{Binding IsTicked, Mode=TwoWay}' VerticalAlignment='Center' Margin='10,0,0,0' Background='@CONTROL@' BorderBrush='@MUTED@'/>" +
            "<TextBlock Grid.Column='1' Text='{Binding Name}' ToolTip='{Binding Name}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='{DynamicResource TextBrush}'/>" +
            "<TextBlock Grid.Column='2' Text='{Binding Source}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='@MUTED@'/>" +
            "<TextBlock Grid.Column='3' Text='{Binding InstalledText}' VerticalAlignment='Center' Margin='8,0' Foreground='{DynamicResource TextBrush}'/>" +
            "<TextBlock Grid.Column='4' Text='{Binding SizeText}' VerticalAlignment='Center' Margin='8,0' Foreground='{DynamicResource TextBrush}'/>" +
            "<TextBlock Grid.Column='5' Text='{Binding FileText}' ToolTip='{Binding FileTip}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='@MUTED@'/>" +
            "<TextBlock Grid.Column='6' Text='{Binding StatusText}' ToolTip='{Binding StatusTip}' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='8,0' Foreground='{Binding StatusBrush}'/>" +
            "</Grid></DataTemplate>";

        private const string ItemStyleXaml =
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>" +
            "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>" +
            "<Border x:Name='bd' Background='Transparent'><ContentPresenter/></Border>" +
            "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Background' Value='@TILEHOVER@'/></Trigger></ControlTemplate.Triggers>" +
            "</ControlTemplate></Setter.Value></Setter></Style>";

        private static Border GameTile(UIElement child, Thickness padding)
        {
            return new Border
            {
                Background = Tk.TileBrush,
                BorderBrush = Tk.TileBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = padding,
                Child = child
            };
        }

        private static string SizeLabel(long bytes)
        {
            if (bytes <= 0)
            {
                return "\u2014";
            }

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var gb = bytes / 1073741824.0;
            return gb >= 1 ? gb.ToString("0.0", inv) + " GB" : (bytes / 1048576.0).ToString("0", inv) + " MB";
        }

        // ------------------------------------------------------------ sizes

        private string SizesPath
        {
            get { return Path.Combine(Path.GetDirectoryName(stateFile), "game-sizes.json"); }
        }

        private Dictionary<Guid, SizeEntry> LoadSizes()
        {
            try
            {
                if (Present(SizesPath))
                {
                    return JsonConvert.DeserializeObject<Dictionary<Guid, SizeEntry>>(Util.ReadText(SizesPath)) ?? new Dictionary<Guid, SizeEntry>();
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read game-sizes.json");
            }

            return new Dictionary<Guid, SizeEntry>();
        }

        private void SaveSizes(Dictionary<Guid, SizeEntry> sizes)
        {
            try
            {
                Util.WriteText(SizesPath, JsonConvert.SerializeObject(sizes, Formatting.Indented));
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't save game-sizes.json");
            }
        }

        /// <summary>The size Playnite's own add-on recorded, or 0.</summary>
        private static long PlayniteSize(Game game)
        {
            var value = game.InstallSize;
            return value.HasValue ? Convert.ToInt64(value.Value) : 0;
        }

        private static bool DriveThere(string path)
        {
            try
            {
                var root = Path.GetPathRoot(path);
                return !string.IsNullOrEmpty(root) && Directory.Exists(root);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>The game's install folder: Playnite's, else the folder the chosen installed file points at. Null when there is none.</summary>
        private string GameFolder(Game game, InstalledState state, bool allowFileFolder)
        {
            var folder = ExpandFor(game, game.InstallDirectory);
            if (!string.IsNullOrEmpty(folder) && Path.IsPathRooted(folder) && Directory.Exists(folder))
            {
                return folder;
            }

            string chosen;
            if (state.Files.TryGetValue(game.Id, out chosen) && !string.IsNullOrEmpty(chosen))
            {
                if (Directory.Exists(chosen))
                {
                    return chosen;
                }

                var parent = Path.GetDirectoryName(chosen);
                if (allowFileFolder && parent != null && Directory.Exists(parent))
                {
                    return parent;
                }
            }

            return null;
        }

        private static long FolderSize(string folder, System.Threading.CancellationToken cancel)
        {
            long total = 0;
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0 && !cancel.IsCancellationRequested)
            {
                var dir = new DirectoryInfo(stack.Pop());
                try
                {
                    foreach (var file in dir.GetFiles())
                    {
                        total += file.Length;
                    }

                    foreach (var sub in dir.GetDirectories())
                    {
                        if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            stack.Push(sub.FullName);
                        }
                    }
                }
                catch (Exception)
                {
                    // a folder that can't be read just isn't counted
                }
            }

            return total;
        }

        /// <summary>Sizes for the chosen installed games: Playnite's own number when its add-on recorded one, else the install folder is added up.</summary>
        public void CalculateSizes(List<Game> chosen)
        {
            var games = chosen.Where(g => g.IsInstalled && !IsApp(g)).ToList();
            if (games.Count == 0)
            {
                Toast.Show(api, "None of these games is installed, so there is nothing to measure.");
                return;
            }

            var state = LoadInstalled();
            var sizes = LoadSizes();
            var measured = 0;
            var noFolder = 0;
            var noFolderNames = new List<string>();
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = games.Count;
                foreach (var game in games)
                {
                    if (progress.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    progress.Text = "Measuring " + game.Name + "...";
                    var bytes = PlayniteSize(game);
                    if (bytes <= 0)
                    {
                        var folder = GameFolder(game, state, false);
                        var rom = RomFile(game);
                        if (folder == null && rom != null && File.Exists(rom))
                        {
                            bytes = new FileInfo(rom).Length; // an emulated game: the ROM file's own size
                        }
                        else if (folder == null)
                        {
                            noFolder++;
                            noFolderNames.Add(game.Name + "  (install folder: " + (string.IsNullOrEmpty(game.InstallDirectory) ? "none set" : game.InstallDirectory) + ")");
                        }
                        else
                        {
                            bytes = FolderSize(folder, progress.CancelToken);
                        }
                    }

                    if (bytes > 0)
                    {
                        sizes[game.Id] = new SizeEntry { Bytes = bytes, When = DateTime.Now };
                        measured++;
                    }

                    progress.CurrentProgressValue++;
                }
            }, new GlobalProgressOptions("Calculating install sizes...", true) { IsIndeterminate = false });

            SaveSizes(sizes);
            Util.Log("Games: measured " + measured + " of " + games.Count + " install sizes");
            foreach (var name in noFolderNames)
            {
                Util.Log("Games: no install folder to measure: " + name);
            }
            Toast.Show(api, "Measured " + measured + " of " + games.Count + (games.Count == 1 ? " game." : " games.")
                + (noFolder > 0 ? "\n" + noFolder + " had no install folder to measure:\n"
                + string.Join("\n", noFolderNames.Take(5).Select(n => n.Split(new[] { "  (" }, StringSplitOptions.None)[0]).ToArray())
                + (noFolder > 5 ? "\nand " + (noFolder - 5) + " more (see toolkit.log)." : string.Empty) : string.Empty));
        }

        /// <summary>How many games need a look: installed with a missing folder or nothing to check, or marked not installed while their files are there. Same rule as the Needs Attention filter.</summary>
        public int AttentionCount()
        {
            var state = LoadInstalled();
            var count = 0;
            foreach (var game in api.Database.Games.ToList())
            {
                if (IsApp(game))
                {
                    continue;
                }

                string chosen;
                var hasChosen = state.Files.TryGetValue(game.Id, out chosen);
                var store = game.PluginId != Guid.Empty;
                var path = hasChosen ? chosen : DerivedFile(game);
                if (game.IsInstalled)
                {
                    var missing = !string.IsNullOrEmpty(path) && DriveThere(path) && !PathExists(path);
                    var noFile = !store && !hasChosen && string.IsNullOrEmpty(path);
                    if (missing || noFile)
                    {
                        count++;
                    }
                }
                else if (!string.IsNullOrEmpty(path) && PathExists(path))
                {
                    count++;
                }
            }

            return count;
        }

        public void CalculateAllSizes()
        {
            CalculateSizes(api.Database.Games.Where(g => g.IsInstalled && !IsApp(g)).ToList());
        }

        // ------------------------------------------------------------ moved games

        /// <summary>Looks for installed games whose folder or file is gone and checks whether it moved; the ones found go to the review window.</summary>
        public void FindMovedGames()
        {
            var state = LoadInstalled();
            var entries = InstallEntries();
            var moved = new List<MovedApp>();
            var looked = 0;
            var games = api.Database.Games.Where(g => !IsApp(g) && (g.IsInstalled || state.Gone.Contains(g.Id))).ToList();
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = games.Count;
                foreach (var game in games)
                {
                    if (progress.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    progress.CurrentProgressValue++;
                    string path;
                    if (!state.Files.TryGetValue(game.Id, out path))
                    {
                        path = DerivedFile(game);
                    }

                    if (string.IsNullOrEmpty(path) || !DriveThere(path) || PathExists(path))
                    {
                        continue;
                    }

                    looked++;
                    progress.Text = "Looking for " + game.Name + "...";
                    var found = FindMoved(game, path, entries);
                    if (found != null)
                    {
                        moved.Add(new MovedApp { Id = game.Id, Name = game.Name, OldFile = path, NewFile = found });
                    }
                }
            }, new GlobalProgressOptions("Looking for moved games...", true) { IsIndeterminate = false });

            Util.Log("Games: " + looked + " with a missing folder or file, " + moved.Count + " seem to have moved");
            if (moved.Count == 0)
            {
                Toast.Show(api, looked == 0 ? "Every installed game's folder is where it should be."
                    : looked + (looked == 1 ? " game has" : " games have") + " a missing folder or file, but none could be found anywhere else.");
                return;
            }

            ReviewMoved(moved);
        }

        // ------------------------------------------------------------ install folders of store games

        /// <summary>
        /// Store add-ons (Steam, GOG, Epic...) only correct a game's installed status during a library update, so the Toolkit checks it too.
        /// Steam games follow Steam's own records, the same ones its add-on reads. Other games are installed when their install folder holds a program,
        /// and not installed when it is gone. Games with Playnite's "Override installation state" ticked are left alone.
        /// </summary>
        private void CheckStoreFolder(Game game, InstalledState state, InstalledResult result, Dictionary<Guid, bool> setInstalled)
        {
            if (game.OverrideInstallState)
            {
                return;
            }

            var folder = ExpandFor(game, game.InstallDirectory);
            if (string.IsNullOrEmpty(folder) || !Path.IsPathRooted(folder))
            {
                folder = null;
            }

            bool there;
            var why = folder;
            uint steamId;
            if (game.PluginId == steamPlugin && uint.TryParse(game.GameId, out steamId)
                && (folder == null || folder.IndexOf("\\steamapps\\", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (result.Steam == null)
                {
                    result.Steam = SteamRecords.Read(SteamFolder());
                }

                string steamFolder;
                there = result.Steam.Installed.TryGetValue(game.GameId, out steamFolder);
                if (!there && (!result.Steam.Complete || result.Steam.Unclear.Contains(game.GameId)))
                {
                    return; // a Steam library isn't there now, or the game is still downloading
                }

                if (!there && folder == null && PathExists(DerivedFile(game)))
                {
                    return; // it runs from a file of its own, outside Steam
                }

                if (there && folder == null)
                {
                    result.Folders[game.Id] = steamFolder;
                }

                why = "Steam doesn't list it as installed";
            }
            else if (folder == null)
            {
                return;
            }
            else
            {
                there = PathExists(folder);
                if (there && !game.IsInstalled && !GameFiles.HasProgram(folder))
                {
                    return; // only leftovers, such as saves
                }

                if (!there && !DriveThere(folder))
                {
                    return; // an unplugged drive
                }
            }

            if (there)
            {
                result.Checked++;
                state.Gone.Remove(game.Id);
                if (!game.IsInstalled)
                {
                    setInstalled[game.Id] = true;
                    result.NewlyInstalled.Add(game.Name);
                    result.NewlyInstalledIds.Add(game.Id);
                }

                return;
            }

            if (!game.IsInstalled)
            {
                return;
            }

            result.Checked++;
            result.Missing++;
            setInstalled[game.Id] = false;
            result.NewlyGoneGames.Add(game.Name);
            result.GoneGameIds.Add(game.Id);
            result.GoneGameFiles.Add(game.Name + ":  " + why);
            if (!state.Gone.Contains(game.Id))
            {
                state.Gone.Add(game.Id);
            }
        }

        private static readonly Guid steamPlugin = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab");

        private static string SteamFolder()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    return key == null ? null : key.GetValue("SteamPath") as string;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ------------------------------------------------------------ the "Installed Games" category

        /// <summary>The "Installed Games" category, with or without an icon in its name; the most used one if there are two. Null when there is none.</summary>
        private Category FindInstalledCategory()
        {
            var found = api.Database.Categories.Where(c => GameFiles.SameName(c.Name, InstalledCategory)).ToList();
            return found.Count < 2 ? found.FirstOrDefault()
                : found.OrderByDescending(c => api.Database.Games.Count(g => g.CategoryIds != null && g.CategoryIds.Contains(c.Id))).First();
        }

        /// <summary>Adds the "Installed Games" category to installed games and takes it off the others (apps are left alone). Needs Playnite's own thread.</summary>
        public int SyncInstalledCategory(ICollection<Guid> only)
        {
            var category = FindInstalledCategory();
            if (category == null)
            {
                return 0;
            }

            IEnumerable<Game> games = only == null
                ? api.Database.Games.ToList()
                : only.Select(id => api.Database.Games.Get(id)).Where(g => g != null).ToList();
            var changed = new List<Game>();
            foreach (var game in games)
            {
                if (IsApp(game))
                {
                    continue;
                }

                var has = game.CategoryIds != null && game.CategoryIds.Contains(category.Id);
                if (game.IsInstalled && !has)
                {
                    // a new list, so Playnite notices the change
                    game.CategoryIds = new List<Guid>(game.CategoryIds ?? new List<Guid>()) { category.Id };
                    changed.Add(game);
                }
                else if (!game.IsInstalled && has)
                {
                    game.CategoryIds = game.CategoryIds.Where(id => id != category.Id).ToList();
                    changed.Add(game);
                }
            }

            if (changed.Count > 0)
            {
                api.Database.Games.Update(changed);
                using (ActivityLog.Auto())
                {
                    // games the installed check just marked are listed already
                    foreach (var game in changed.Where(g => !ActivityLog.Just(g.Id, "installed", 10)))
                    {
                        ActivityLog.Add(ActivityLog.Games, "category", game.Id, game.Name, (game.IsInstalled ? "Added to " : "Removed from ") + InstalledCategory);
                    }
                }

                Util.Log("Installed Games category: updated " + changed.Count + " game(s): "
                    + string.Join(", ", changed.Take(30).Select(g => (g.IsInstalled ? "+" : "-") + g.Name).ToArray()) + (changed.Count > 30 ? " and more" : string.Empty));
            }

            return changed.Count;
        }

        /// <summary>When a game gets installed or uninstalled, its "Installed Games" category follows.</summary>
        public void WatchInstalledCategory()
        {
            api.Database.Games.ItemUpdated += (s, e) =>
            {
                try
                {
                    if (!AutoTasks.IsOn(AutoTasks.Installed))
                    {
                        return;
                    }

                    var ids = new List<Guid>();
                    foreach (var update in e.UpdatedItems)
                    {
                        if (update.OldData != null && update.NewData != null && update.OldData.IsInstalled != update.NewData.IsInstalled)
                        {
                            ids.Add(update.NewData.Id);
                        }
                    }

                    if (ids.Count > 0 && Application.Current != null)
                    {
                        Application.Current.Dispatcher.BeginInvoke(new Action(() => SyncInstalledCategory(ids)));
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: installed category watch failed");
                }
            };
        }

        // ------------------------------------------------------------ the page

        /// <summary>For ticked games whose folder or file is really there: marks them installed. Games whose files aren't found are left alone.</summary>
        public void MarkInstalled(List<Game> chosen)
        {
            var state = LoadInstalled();
            var fixedGames = new List<Game>();
            var left = new List<string>();
            foreach (var game in chosen.Where(g => !g.IsInstalled))
            {
                string path;
                if (!state.Files.TryGetValue(game.Id, out path))
                {
                    path = DerivedFile(game);
                }

                if (!string.IsNullOrEmpty(path) && PathExists(path))
                {
                    game.IsInstalled = true;
                    state.Gone.Remove(game.Id);
                    fixedGames.Add(game);
                }
                else
                {
                    left.Add(game.Name);
                }
            }

            if (fixedGames.Count > 0)
            {
                api.Database.Games.Update(fixedGames);
                SaveInstalled(state);
                Util.Log("Games: marked " + fixedGames.Count + " game(s) installed by hand");
            }

            Toast.Show(api, fixedGames.Count == 0 ? "None of the ticked games has its folder or file on disk, so none was changed."
                : "Marked " + fixedGames.Count + (fixedGames.Count == 1 ? " game" : " games") + " installed."
                + (left.Count > 0 ? "\n" + left.Count + " had no folder or file there and were left alone." : string.Empty));
        }

        private void OpenInstallFolder(Game game)
        {
            var folder = GameFolder(game, LoadInstalled(), true);
            if (folder == null)
            {
                Toast.Show(api, game.Name + " has no install folder that exists right now.");
                return;
            }

            Process.Start("explorer.exe", "\"" + folder + "\"");
        }

        public UIElement GamesView(Action<ToolEntry> pick)
        {
            var state = LoadInstalled();
            var sizes = LoadSizes();
            var all = api.Database.Games.Where(g => !IsApp(g)).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();

            // duplicate copies: the same name on several stores; Steam counts as the original, then GOG, then Epic
            Func<Game, int> rank = g =>
            {
                var name = g.Source == null ? string.Empty : (g.Source.Name ?? string.Empty);
                return name.IndexOf("Steam", StringComparison.OrdinalIgnoreCase) >= 0 ? 0
                    : name.IndexOf("GOG", StringComparison.OrdinalIgnoreCase) >= 0 ? 1
                    : name.IndexOf("Epic", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 3;
            };
            var duplicateOf = new Dictionary<Guid, string>();
            foreach (var group in all.Where(g => Plain(g.Name).Length > 0).GroupBy(g => Plain(g.Name)).Where(g => g.Count() > 1))
            {
                var original = group.OrderBy(rank).ThenBy(g => g.IsInstalled ? 0 : 1).First();
                var originalName = original.Source == null ? "another copy" : (original.Source.Name ?? "another copy");
                foreach (var copy in group.Where(g => g.Id != original.Id))
                {
                    duplicateOf[copy.Id] = originalName;
                }
            }

            // column widths: dragging a header edge changes them, and they are kept between sessions
            var cols = new ColWidths();
            var colFile = ToolkitWindow.SizeFile == null ? null
                : Path.Combine(Path.GetDirectoryName(ToolkitWindow.SizeFile), "games-columns.txt");
            try
            {
                if (colFile != null && File.Exists(colFile))
                {
                    cols.Load(File.ReadAllText(colFile));
                }
            }
            catch (Exception)
            {
            }

            var warn = new SolidColorBrush(Ui.Warn);
            var bad = new SolidColorBrush(Ui.Bad);
            var good = new SolidColorBrush(Ui.Good);
            var lines = new List<GameLine>();
            foreach (var game in all)
            {
                string chosen;
                var hasChosen = state.Files.TryGetValue(game.Id, out chosen);
                var store = game.PluginId != Guid.Empty;
                var path = hasChosen ? chosen : DerivedFile(game); // without a chosen file, the play action's file is used
                var line = new GameLine
                {
                    Id = game.Id,
                    Cols = cols,
                    Name = game.Name,
                    Source = game.Source == null ? "\u2014" : (game.Source.Name ?? "\u2014"),
                    InstalledText = game.IsInstalled ? "Installed" : "Not Installed",
                    NotInstalled = !game.IsInstalled,
                    NoFile = game.IsInstalled && !store && !hasChosen && string.IsNullOrEmpty(path),
                    NoArt = string.IsNullOrEmpty(game.CoverImage) || string.IsNullOrEmpty(game.BackgroundImage) || string.IsNullOrEmpty(game.Icon),
                    Duplicate = duplicateOf.ContainsKey(game.Id)
                };

                SizeEntry entry;
                var bytes = !game.IsInstalled ? 0 : (sizes.TryGetValue(game.Id, out entry) && entry.Bytes > 0 ? entry.Bytes : PlayniteSize(game));
                line.SizeBytes = bytes;
                line.SizeText = SizeLabel(bytes);
                var storeName = game.Source == null ? "its store" : game.Source.Name;
                if (hasChosen)
                {
                    line.FileText = "Manual";
                    line.FileTip = "You chose this with Set Installed File:\n" + chosen;
                }
                else if (store)
                {
                    line.FileText = "Automatic";
                    line.FileTip = (game.OverrideInstallState ? "\"Override installation state\" is ticked in Playnite, so this game's status is left alone."
                            : game.PluginId == steamPlugin ? "The status follows Steam's own records."
                            : "The status follows the " + storeName + " add-on and the install folder.")
                        + (string.IsNullOrEmpty(path) ? string.Empty : "\nInstall folder: " + path);
                }
                else if (!string.IsNullOrEmpty(path))
                {
                    line.FileText = "Automatic";
                    line.FileTip = "Taken from the game's play action, ROM or install folder:\n" + path;
                }
                else
                {
                    line.FileText = "None";
                    line.FileTip = "There is no play action file, ROM or install folder to check.";
                }

                if (game.IsInstalled)
                {
                    line.FolderMissing = !string.IsNullOrEmpty(path) && DriveThere(path) && !PathExists(path);
                }
                else
                {
                    // its folder or file is there, yet Playnite says not installed: something failed
                    line.NotMarked = !string.IsNullOrEmpty(path) && PathExists(path) && (hasChosen || !game.OverrideInstallState);
                }

                if (line.FolderMissing)
                {
                    line.StatusText = "Folder Missing";
                    line.StatusBrush = bad;
                }
                else if (line.NotMarked)
                {
                    line.StatusText = "Found on Disk, Marked Not Installed";
                    line.StatusBrush = bad;
                }
                else if (line.NoFile)
                {
                    line.StatusText = "No Installed File";
                    line.StatusBrush = warn;
                }
                else if (line.Duplicate)
                {
                    line.StatusText = "Duplicate Copy";
                    line.StatusTip = "The same game is also on " + duplicateOf[game.Id] + ", which counts as the original (Steam first, then GOG, then Epic).";
                    line.StatusBrush = Tk.MutedBrush;
                }
                else if (line.NoArt)
                {
                    line.StatusText = "Missing Images";
                    line.StatusBrush = Tk.MutedBrush;
                }
                else
                {
                    line.StatusText = game.IsInstalled ? "OK" : string.Empty;
                    line.StatusBrush = game.IsInstalled ? (Brush)good : Tk.MutedBrush;
                }

                if (string.IsNullOrEmpty(line.StatusTip))
                {
                    line.StatusTip = string.IsNullOrEmpty(line.StatusText) ? null : line.StatusText; // no status, no tooltip
                }

                line.IsTicked = gamesTicked.Contains(game.Id);
                lines.Add(line);
            }

            var filter = GamesStartFilter >= 0 ? GamesStartFilter : gamesFilter;
            gamesScroll = GamesStartFilter >= 0 ? 0 : gamesScroll;
            GamesStartFilter = -1;
            var counts = new[]
            {
                lines.Count, lines.Count(l => l.Attention), lines.Count(l => l.NotInstalled), lines.Count(l => l.NoFile), lines.Count(l => l.FolderMissing),
                lines.Count(l => l.NotMarked), lines.Count(l => l.NoArt), lines.Count(l => l.Duplicate)
            };

            Func<GameLine, bool> matches = l => filter == 0 || (filter == 1 && l.Attention) || (filter == 2 && l.NotInstalled) || (filter == 3 && l.NoFile)
                || (filter == 4 && l.FolderMissing) || (filter == 5 && l.NotMarked) || (filter == 6 && l.NoArt) || (filter == 7 && l.Duplicate);

            // ---- the list
            var template = (DataTemplate)XamlReader.Parse(Tk.Fill(RowXaml));
            var itemStyle = (Style)XamlReader.Parse(Tk.Fill(ItemStyleXaml));
            var view = CollectionViewSource.GetDefaultView(lines);
            var list = new ListBox
            {
                ItemsSource = view,
                ItemTemplate = template,
                ItemContainerStyle = itemStyle,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                SelectionMode = SelectionMode.Single
            };
            var panelFactory = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
            list.ItemsPanel = new ItemsPanelTemplate(panelFactory);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Visible);
            KeepScroll(list, () => gamesScroll, at => gamesScroll = at);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(list, true);
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);

            // ---- the top tile: search, filters, main tools
            var search = new TextBox { Width = 210, Padding = new Thickness(8, 5, 8, 5), FontSize = 12, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Text = gamesSearch ?? string.Empty };
            var hint = Ui.Text("Search Games...");
            hint.FontSize = 12;
            hint.Foreground = Tk.MutedBrush;
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(12, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.HorizontalAlignment = HorizontalAlignment.Left;
            var searchGrid = new Grid();
            searchGrid.Children.Add(search);
            searchGrid.Children.Add(hint);
            var searchFrame = GameTile(searchGrid, new Thickness(0));
            searchFrame.Margin = new Thickness(12, 0, 0, 8);
            searchFrame.VerticalAlignment = VerticalAlignment.Top;

            var chips = new List<Button>();
            var chipRow = new WrapPanel();
            var count = Ui.Muted(string.Empty);
            var tickText = Ui.Text(string.Empty);
            tickText.VerticalAlignment = VerticalAlignment.Center;
            tickText.Margin = new Thickness(0, 0, 14, 0);
            var bottom = (Border)null;
            var bulk = false;

            var titles = new[] { null, "Game", "Source", "Installed", "Size", "Tracked By", "Status" };
            var sortTitles = new List<TextBlock>();
            for (var k = 0; k < titles.Length; k++)
            {
                sortTitles.Add(null);
            }

            Action apply = () =>
            {
                gamesFilter = filter;
                gamesSearch = search.Text;
                var text = search.Text.Trim();
                view.Filter = o =>
                {
                    var l = (GameLine)o;
                    return matches(l) && (text.Length == 0 || l.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
                };
                view.SortDescriptions.Clear();
                var direction = gamesSortDown ? ListSortDirection.Descending : ListSortDirection.Ascending;
                view.SortDescriptions.Add(new SortDescription(SortProperties[gamesSort], direction));
                if (gamesSort != 1)
                {
                    view.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
                }

                for (var k = 1; k < sortTitles.Count; k++)
                {
                    sortTitles[k].Text = titles[k] + (k == gamesSort ? (gamesSortDown ? "  \u25BC" : "  \u25B2") : string.Empty);
                }

                view.Refresh();
                count.Text = "Showing " + view.Cast<object>().Count().ToString("N0") + " of " + lines.Count.ToString("N0") + " Games";
                for (var i = 0; i < chips.Count; i++)
                {
                    chips[i].Tag = i == filter ? Look.Selected : null;
                }

                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            };

            Action ticksChanged = () =>
            {
                var ticked = lines.Where(l => l.IsTicked).Select(l => l.Id).ToList();
                gamesTicked = new HashSet<Guid>(ticked);
                tickText.Text = ticked.Count + " Ticked";
                if (bottom != null)
                {
                    bottom.Visibility = ticked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                }
            };
            foreach (var line in lines)
            {
                line.TickChanged = () =>
                {
                    if (!bulk)
                    {
                        ticksChanged();
                    }
                };
            }

            for (var i = 0; i < GameFilters.Length; i++)
            {
                var index = i;
                var chip = new Button { Content = GameFilters[i] + "  " + counts[i].ToString("N0"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 8) };
                chip.Click += delegate
                {
                    filter = index;
                    apply();
                };
                chips.Add(chip);
                chipRow.Children.Add(chip);
            }

            search.TextChanged += delegate { apply(); };

            var chipLine = new DockPanel();
            DockPanel.SetDock(searchFrame, Dock.Right);
            chipLine.Children.Add(searchFrame);
            chipLine.Children.Add(chipRow);

            Action<string, Action> run = (text, action) => pick(new ToolEntry("Games", text, string.Empty, action));

            var moreMenu = new ContextMenu();
            var sizeAll = new MenuItem { Header = "Calculate Sizes for All Installed Games..." };
            sizeAll.Click += delegate { run("Calculate Sizes for All Installed Games", CalculateAllSizes); };
            moreMenu.Items.Add(sizeAll);
            Look.Dress(moreMenu);
            var more = new Button { Content = "More", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 0, 0) };
            more.Click += delegate
            {
                moreMenu.PlacementTarget = more;
                moreMenu.Placement = PlacementMode.Bottom;
                moreMenu.IsOpen = true;
            };
            var findMoved = new Button { Content = "Find Moved Games", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            findMoved.Click += delegate { run("Find Moved Games", FindMovedGames); };
            var check = new Button { Content = "Check Installed", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), Tag = Look.Primary };
            check.Click += delegate { run("Check Installed Games", CheckInstalledNow); };
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            tools.Children.Add(findMoved);
            tools.Children.Add(check);
            tools.Children.Add(more);

            var help = Ui.Muted("Check Installed only ever marks store games Not Installed. Their add-on does the rest.");
            count.Margin = new Thickness(0, 4, 0, 0);
            var helpBox = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            helpBox.Children.Add(help);
            helpBox.Children.Add(count);
            var toolLine = new DockPanel();
            DockPanel.SetDock(tools, Dock.Right);
            toolLine.Children.Add(tools);
            toolLine.Children.Add(helpBox);

            var topStack = new StackPanel();
            topStack.Children.Add(chipLine);
            topStack.Children.Add(toolLine);
            var top = GameTile(topStack, new Thickness(14, 12, 14, 12));
            top.Margin = new Thickness(0, 0, 0, 14);

            // ---- the table tile
            var head = new Grid { Height = 34, Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0) };
            // tick, then five columns whose widths can be dragged, then Status takes what is left
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            for (var k = 0; k < 5; k++)
            {
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cols.Get(k)) });
            }

            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });

            var tickAll = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), ToolTip = "Tick or untick every game shown", Background = Tk.ControlBrush, BorderBrush = Tk.MutedBrush };
            tickAll.Click += delegate
            {
                bulk = true;
                foreach (var l in view.Cast<GameLine>().ToList())
                {
                    l.IsTicked = tickAll.IsChecked == true;
                }

                bulk = false;
                ticksChanged();
            };
            Grid.SetColumn(tickAll, 0);
            head.Children.Add(tickAll);
            for (var c = 1; c < titles.Length; c++)
            {
                var title = Ui.Text(titles[c]);
                title.FontWeight = FontWeights.SemiBold;
                title.FontSize = 12;
                title.Foreground = Tk.MutedBrush;
                title.VerticalAlignment = VerticalAlignment.Center;
                title.Margin = new Thickness(8, 0, 8, 0);
                title.Background = Brushes.Transparent; // the whole cell can be clicked to sort
                title.Cursor = System.Windows.Input.Cursors.Hand;
                title.ToolTip = "Click to sort. Click again to reverse.";
                var sortColumn = c;
                title.MouseLeftButtonUp += delegate
                {
                    if (gamesSort == sortColumn)
                    {
                        gamesSortDown = !gamesSortDown;
                    }
                    else
                    {
                        gamesSort = sortColumn;
                        gamesSortDown = false;
                    }

                    apply();
                };
                sortTitles[c] = title;
                Grid.SetColumn(title, c);
                head.Children.Add(title);
                if (c <= 5)
                {
                    // a thin marker at the column's right edge, with a wider invisible handle to grab
                    var marker = new Border { Width = 1, Margin = new Thickness(0, 7, 3, 7), HorizontalAlignment = HorizontalAlignment.Right, Background = Tk.TileBorderBrush };
                    Grid.SetColumn(marker, c);
                    head.Children.Add(marker);
                    var handle = new Thumb { Width = 8, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, Cursor = System.Windows.Input.Cursors.SizeWE, Opacity = 0 };
                    var which = c - 1;
                    handle.DragDelta += (s, e) =>
                    {
                        cols.Set(which, cols.Get(which) + e.HorizontalChange);
                        head.ColumnDefinitions[which + 1].Width = new GridLength(cols.Get(which));
                    };
                    handle.DragCompleted += delegate
                    {
                        try
                        {
                            if (colFile != null)
                            {
                                File.WriteAllText(colFile, cols.Text());
                            }
                        }
                        catch (Exception)
                        {
                        }
                    };
                    Grid.SetColumn(handle, c);
                    head.Children.Add(handle);
                }
            }

            var table = new DockPanel();
            var headLine = new Border { BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = head };
            DockPanel.SetDock(headLine, Dock.Top);
            table.Children.Add(headLine);
            table.Children.Add(list);
            var tableTile = GameTile(table, new Thickness(0, 0, 0, 4));

            // ---- the bar for ticked games
            Func<string, Func<List<Game>, Action>, Button> act = null;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(tickText);
            act = (text, make) =>
            {
                var button = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
                button.Click += delegate
                {
                    var games = lines.Where(l => l.IsTicked).Select(l => api.Database.Games.Get(l.Id)).Where(g => g != null).ToList();
                    if (games.Count > 0)
                    {
                        run(text, make(games));
                    }
                };
                buttons.Children.Add(button);
                return button;
            };
            act("Set Installed File...", games => () => SetInstalledFiles(games));
            act("Mark Installed", games => () => MarkInstalled(games));
            act("Calculate Size", games => () => CalculateSizes(games));
            act("Open Install Folder", games => () =>
            {
                if (games.Count > 1)
                {
                    Toast.Show(api, "Tick just one game for this.");
                    return;
                }

                OpenInstallFolder(games[0]);
            });
            bottom = GameTile(buttons, new Thickness(14, 10, 14, 10));
            bottom.Margin = new Thickness(0, 14, 0, 0);

            var page = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            page.Children.Add(top);
            page.Children.Add(bottom);
            page.Children.Add(tableTile);
            apply();
            ticksChanged();
            return page;
        }
    }
}
