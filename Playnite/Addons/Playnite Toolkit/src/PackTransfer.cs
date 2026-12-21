using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    /// <summary>Pack / unpack theme, settings, extensions and extension data (same .pnpack format as Playnite Transfer).</summary>
    internal class PackTransfer
    {
        private const string PackFormat = "PlayniteTransferPack";
        private static readonly ILogger logger = LogManager.GetLogger();

        /// <summary>Extension data folders that hold keys/secrets but aren't store libraries. Shown in orange, never pre-ticked.</summary>
        private static readonly Dictionary<string, string> SensitiveData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ca730337-b1a3-497a-b836-49d27b2c880e", "contains your IGDB/RAWG API keys" } // Screenshot Gallery
        };

        private readonly IPlayniteAPI api;

        public PackTransfer(IPlayniteAPI api)
        {
            this.api = api;
        }

        private string Title
        {
            get { return ToolkitPlugin.Title; }
        }

        private class Item
        {
            public string Kind;      // Theme / Extension / Data
            public string Mode;      // Desktop / Fullscreen (themes)
            public string Id;
            public string Folder;
            public string Path;
            public string Name;
            public string Label;
            public bool IsLibrary;
            public bool IsSensitive;
            public string Reason;
            public bool IsUnknown;
            public long Size;
            public bool TracksGames;   // its data refers to specific games in this library
        }

        /// <summary>Add-ons known to keep per-game data (lists, notes, achievements...), even when it isn't readable text.</summary>
        private static readonly Dictionary<string, string> GameDataAddons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "f353f85c-2d42-4cd2-8ed6-0583c221d16c", "Listicles" },
            { "4208657d-4f78-42d2-968f-39f24de275e1", "Play Notes" }
        };

        /// <summary>
        /// True if the folder's data mentions games from this library: a known per-game add-on, or a game Id
        /// found in its text files (json/xml/yaml/txt/ini/csv/log, up to 20 MB in total).
        /// </summary>
        private static bool FolderTracksGames(string folder, string path, HashSet<string> gameIds)
        {
            if (GameDataAddons.ContainsKey(folder))
            {
                return true;
            }

            // Per-game data that's harmless when the game is missing (caches the add-on cleans up itself).
            if (folder.Equals("ca730337-b1a3-497a-b836-49d27b2c880e", StringComparison.OrdinalIgnoreCase) ||   // Screenshot Gallery
                folder.Equals("d3b6f1a2-6c1e-4f0b-9a57-3e2c8b7d4f10", StringComparison.OrdinalIgnoreCase))     // Playnite Toolkit
            {
                return false;
            }

            if (gameIds.Count == 0)
            {
                return false;
            }

            long budget = 20L * 1024 * 1024;
            var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".json", ".xml", ".yaml", ".yml", ".txt", ".ini", ".csv", ".log" };
            var guid = new System.Text.RegularExpressions.Regex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            try
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    if (!exts.Contains(System.IO.Path.GetExtension(f)))
                    {
                        continue;
                    }

                    var len = new FileInfo(f).Length;
                    if (len > budget)
                    {
                        continue;
                    }

                    budget -= len;
                    string text;
                    try
                    {
                        text = File.ReadAllText(f);
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (System.Text.RegularExpressions.Match m in guid.Matches(text))
                    {
                        if (gameIds.Contains(m.Value))
                        {
                            return true;
                        }
                    }

                    // C# add-ons often keep one file per game, named after the game's Id.
                    if (gameIds.Contains(System.IO.Path.GetFileNameWithoutExtension(f)))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private const string PackXaml = @"<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
            Margin=""18"" Width=""600"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Pack Theme &amp; Settings"" FontSize=""17"" FontWeight=""SemiBold""/>
    <TextBlock Foreground=""@MUTED@"" FontSize=""12"" Margin=""0,4,0,14"" Text=""Saves what you tick to one file for another Playnite.""/>

    <Border Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" CornerRadius=""10"" Padding=""14,12"" Margin=""0,0,0,14"">
        <StackPanel>
            <Grid Margin=""0,0,0,8"">
                <Grid.ColumnDefinitions><ColumnDefinition Width=""190""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
                <CheckBox x:Name=""chkDesktopTheme"" Content=""Desktop Theme"" IsChecked=""True"" VerticalAlignment=""Center""/>
                <ComboBox x:Name=""cmbDesktopTheme"" Grid.Column=""1"" Width=""320"" HorizontalAlignment=""Right"" IsEnabled=""{Binding IsChecked, ElementName=chkDesktopTheme}""/>
            </Grid>
            <Grid Margin=""0,0,0,8"">
                <Grid.ColumnDefinitions><ColumnDefinition Width=""190""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
                <CheckBox x:Name=""chkFullscreenTheme"" Content=""Fullscreen Theme"" VerticalAlignment=""Center""/>
                <ComboBox x:Name=""cmbFullscreenTheme"" Grid.Column=""1"" Width=""320"" HorizontalAlignment=""Right"" IsEnabled=""{Binding IsChecked, ElementName=chkFullscreenTheme}""/>
            </Grid>
            <CheckBox x:Name=""chkSettings"" IsChecked=""True"" Content=""Settings (Desktop + Fullscreen)""/>
            <TextBlock Foreground=""@MUTED@"" FontSize=""12"" Margin=""24,3,0,0"" TextWrapping=""Wrap""
                       Text=""Layout, views, columns, filters and the selected theme. Not your games.""/>
        </StackPanel>
    </Border>

    <Border Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" CornerRadius=""10"" Padding=""14,12"" Margin=""0,0,0,14"">
        <StackPanel>
            <DockPanel Margin=""0,0,0,8"" LastChildFill=""False"">
                <CheckBox x:Name=""chkExtensions"" Content=""Add-Ons"" VerticalAlignment=""Center""/>
                <TextBlock x:Name=""txtExtCount"" Foreground=""@MUTED@"" FontSize=""12"" VerticalAlignment=""Center"" Margin=""12,0,0,0""/>
                <Button x:Name=""btnExtNone"" DockPanel.Dock=""Right"" MinWidth=""90"" Content=""Deselect All"" Padding=""10,3"" FontSize=""12"" Margin=""6,0,0,0""
                        IsEnabled=""{Binding IsChecked, ElementName=chkExtensions}""/>
                <Button x:Name=""btnExtAll"" DockPanel.Dock=""Right"" MinWidth=""90"" Content=""Select All"" Padding=""10,3"" FontSize=""12""
                        IsEnabled=""{Binding IsChecked, ElementName=chkExtensions}""/>
            </DockPanel>
            <Border Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" CornerRadius=""8"" Padding=""10,6""
                    IsEnabled=""{Binding IsChecked, ElementName=chkExtensions}"">
                <ScrollViewer MaxHeight=""150"" VerticalScrollBarVisibility=""Auto"">
                    <StackPanel x:Name=""pnlExtensions""/>
                </ScrollViewer>
            </Border>
        </StackPanel>
    </Border>

    <Border Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" CornerRadius=""10"" Padding=""14,12"">
        <StackPanel>
            <DockPanel Margin=""0,0,0,8"" LastChildFill=""False"">
                <CheckBox x:Name=""chkData"" Content=""Add-On Data (Saved Settings)"" VerticalAlignment=""Center""/>
                <TextBlock x:Name=""txtDataCount"" Foreground=""@MUTED@"" FontSize=""12"" VerticalAlignment=""Center"" Margin=""12,0,0,0""/>
                <Button x:Name=""btnDataNone"" DockPanel.Dock=""Right"" MinWidth=""90"" Content=""Deselect All"" Padding=""10,3"" FontSize=""12"" Margin=""6,0,0,0""
                        IsEnabled=""{Binding IsChecked, ElementName=chkData}""/>
                <Button x:Name=""btnDataAll"" DockPanel.Dock=""Right"" MinWidth=""90"" Content=""Select All"" Padding=""10,3"" FontSize=""12""
                        ToolTip=""Selects everything except the orange items (sign-ins and keys)""
                        IsEnabled=""{Binding IsChecked, ElementName=chkData}""/>
            </DockPanel>
            <Border Background=""#1FFFB74D"" BorderBrush=""#8CFFB74D"" BorderThickness=""1"" CornerRadius=""10"" Padding=""12,8"" Margin=""0,0,0,8"">
                <TextBlock TextWrapping=""Wrap"" Foreground=""#FFCF8A"" FontSize=""12""
                           Text=""Add-on data can hold sign-ins and API keys. Orange items hold yours. Leave them unticked unless the pack stays in the family.""/>
            </Border>
            <Border Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" CornerRadius=""8"" Padding=""10,6""
                    IsEnabled=""{Binding IsChecked, ElementName=chkData}"">
                <ScrollViewer MaxHeight=""150"" VerticalScrollBarVisibility=""Auto"">
                    <StackPanel x:Name=""pnlData""/>
                </ScrollViewer>
            </Border>
        </StackPanel>
    </Border>

    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,18,0,0"">
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""16,6"" Margin=""0,0,8,0""/>
        <Button x:Name=""btnOk"" Content=""Pack..."" IsDefault=""True"" Padding=""16,6""/>
    </StackPanel>
</StackPanel>";

        // Runs in a separate PowerShell after Playnite has fully exited, then restarts Playnite.
        private const string ApplyHelper = @"param([string]$Staging, [int]$WaitPid, [string]$Restart)
$log = Join-Path $Staging 'apply.log'
function Log($m) { Add-Content -LiteralPath $log -Value (""{0}  {1}"" -f (Get-Date -Format s), $m) }
Log ""Waiting for Playnite (pid $WaitPid) to close...""
try { Wait-Process -Id $WaitPid -ErrorAction Stop } catch { }
while (Get-Process -Name 'Playnite.DesktopApp', 'Playnite.FullscreenApp' -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 1 }
Start-Sleep -Seconds 2
$ops = Get-Content -LiteralPath (Join-Path $Staging 'ops.json') -Raw | ConvertFrom-Json
$failed = @()
foreach ($op in @($ops)) {
    try {
        if (Test-Path -LiteralPath $op.Dst) {
            New-Item -ItemType Directory -Path (Split-Path -Parent $op.Backup) -Force | Out-Null
            Move-Item -LiteralPath $op.Dst -Destination $op.Backup -Force -ErrorAction Stop
        }
        New-Item -ItemType Directory -Path (Split-Path -Parent $op.Dst) -Force | Out-Null
        Copy-Item -LiteralPath $op.Src -Destination $op.Dst -Recurse -Force -ErrorAction Stop
        Log ""OK    $($op.Dst)""
    }
    catch { $failed += $op.Dst; Log ""FAIL  $($op.Dst): $_"" }
}
Log ""Finished. Failed: $($failed.Count)""
if ($failed.Count -gt 0) {
    Add-Type -AssemblyName PresentationFramework
    [System.Windows.MessageBox]::Show(""Some items couldn't be applied:`n`n"" + ($failed -join ""`n"") + ""`n`nLog: $log"", 'Playnite Toolkit') | Out-Null
}
if ($Restart -and (Test-Path -LiteralPath $Restart)) { Start-Process -FilePath $Restart }";

        // ------------------------------------------------------------ lists

        private List<Item> UserThemes(string mode)
        {
            var list = new List<Item>();
            var root = System.IO.Path.Combine(api.Paths.ConfigurationPath, "Themes", mode);
            if (!Directory.Exists(root))
            {
                return list;
            }

            foreach (var dir in Directory.GetDirectories(root))
            {
                var yaml = System.IO.Path.Combine(dir, "theme.yaml");
                if (!File.Exists(yaml))
                {
                    continue;
                }

                var text = Util.ReadText(yaml);
                var id = Util.YamlValue(text, "Id");
                if (id != null && id.IndexOf("builtin", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                var name = Util.YamlValue(text, "Name") ?? System.IO.Path.GetFileName(dir);
                var ver = Util.YamlValue(text, "Version");
                list.Add(new Item
                {
                    Kind = "Theme",
                    Mode = mode,
                    Id = id,
                    Folder = System.IO.Path.GetFileName(dir),
                    Path = dir,
                    Label = string.IsNullOrEmpty(ver) ? name : name + " (" + ver + ")"
                });
            }

            return list;
        }

        /// <summary>Installed add-ons: folder name, manifest Id and display name.</summary>
        private List<Item> UserExtensions()
        {
            var list = new List<Item>();
            var root = System.IO.Path.Combine(api.Paths.ConfigurationPath, "Extensions");
            if (!Directory.Exists(root))
            {
                return list;
            }

            foreach (var dir in Directory.GetDirectories(root))
            {
                var yaml = System.IO.Path.Combine(dir, "extension.yaml");
                if (!File.Exists(yaml))
                {
                    continue;
                }

                var text = Util.ReadText(yaml);
                var id = Util.YamlValue(text, "Id");
                if (id != null && id.EndsWith("_Builtin", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = Util.YamlValue(text, "Name") ?? System.IO.Path.GetFileName(dir);
                var ver = Util.YamlValue(text, "Version");
                list.Add(new Item
                {
                    Kind = "Extension",
                    Id = id,
                    Folder = System.IO.Path.GetFileName(dir),
                    Path = dir,
                    Name = name,
                    Label = string.IsNullOrEmpty(ver) ? name : name + " (" + ver + ")"
                });
            }

            return list.OrderBy(x => x.Name).ToList();
        }

        /// <summary>
        /// Which ExtensionsData folder belongs to which add-on. C# add-ons use a folder named after their GUID;
        /// PowerShell add-ons use one named after their manifest Id. Covers loaded, disabled and built-in add-ons.
        /// </summary>
        private Dictionary<string, string> ExtensionDataNames(List<Plugin> plugins)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var roots = new List<string>();
            foreach (var r in new[] { api.Paths.ApplicationPath, api.Paths.ConfigurationPath })
            {
                if (!string.IsNullOrEmpty(r))
                {
                    var ext = System.IO.Path.Combine(r, "Extensions");
                    if (Directory.Exists(ext) && !roots.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    {
                        roots.Add(ext);
                    }
                }
            }

            foreach (var root in roots)
            {
                foreach (var dir in Directory.GetDirectories(root))
                {
                    var yaml = System.IO.Path.Combine(dir, "extension.yaml");
                    if (!File.Exists(yaml))
                    {
                        continue;
                    }

                    var text = Util.ReadText(yaml);
                    var id = Util.YamlValue(text, "Id");
                    var name = Util.YamlValue(text, "Name") ?? System.IO.Path.GetFileName(dir);
                    var type = Util.YamlValue(text, "Type") ?? string.Empty;
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    if (type.Equals("Script", StringComparison.OrdinalIgnoreCase))
                    {
                        map[Util.SafePathName(id)] = name;
                    }
                    else
                    {
                        var guid = System.Text.RegularExpressions.Regex.Match(id, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                        if (guid.Success)
                        {
                            map[guid.Value] = name;
                        }
                    }
                }
            }

            // Loaded add-ons are certain (their GUID isn't always in the manifest Id).
            foreach (var p in plugins)
            {
                map[p.Id.ToString()] = PluginName(p);
            }

            return map;
        }

        private List<Item> ExtensionDataFolders()
        {
            var list = new List<Item>();
            var root = api.Paths.ExtensionsDataPath;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return list;
            }

            List<Plugin> plugins;
            try
            {
                plugins = api.Addons.Plugins.ToList();
            }
            catch
            {
                plugins = new List<Plugin>();
            }

            var names = ExtensionDataNames(plugins);
            HashSet<string> gameIds;
            try
            {
                gameIds = new HashSet<string>(api.Database.Games.Select(g => g.Id.ToString()), StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                gameIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            foreach (var dir in Directory.GetDirectories(root))
            {
                var folder = System.IO.Path.GetFileName(dir);
                var plugin = plugins.FirstOrDefault(p => p.Id.ToString().Equals(folder, StringComparison.OrdinalIgnoreCase));
                var isLibrary = plugin is LibraryPlugin;
                var known = names.ContainsKey(folder);
                var name = known ? names[folder] : "Unknown or uninstalled (" + folder + ")";

                string reason = null;
                if (isLibrary)
                {
                    reason = "store library: contains your account sign-in";
                }
                else if (SensitiveData.ContainsKey(folder))
                {
                    reason = SensitiveData[folder];
                }

                var size = Util.FolderSize(dir);
                var label = name + " - " + Util.FormatSize(size);
                if (reason != null)
                {
                    label += "  (" + reason + ")";
                }

                var tracksGames = known && FolderTracksGames(folder, dir, gameIds);
                if (tracksGames)
                {
                    label += "  [tracks specific games]";
                }

                list.Add(new Item
                {
                    Kind = "Data",
                    Folder = folder,
                    Path = dir,
                    Name = name,
                    Label = label,
                    IsLibrary = isLibrary,
                    IsSensitive = reason != null,
                    Reason = reason,
                    IsUnknown = !known,
                    Size = size,
                    TracksGames = tracksGames
                });
            }

            return list.OrderBy(x => x.IsSensitive).ThenBy(x => x.Name).ToList();
        }

        // ------------------------------------------------------------ cleanup

        /// <summary>Lists ExtensionsData folders that no installed add-on uses and moves the chosen ones to the Recycle Bin.</summary>
        public void CleanUpExtensionData()
        {
            List<Item> leftovers = null;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                leftovers = ExtensionDataFolders().Where(d => d.IsUnknown).OrderByDescending(d => d.Size).ToList();
            }, new GlobalProgressOptions("Looking for leftover extension data…", false));

            if (leftovers.Count == 0)
            {
                Toast.Show(api, "No leftover extension data found: every folder in ExtensionsData belongs to an installed add-on.");
                return;
            }

            var xaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
            Margin=""20"" Width=""560"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Clean Up Leftover Extension Data"" FontSize=""16"" FontWeight=""Bold"" Margin=""0,0,0,10""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" TextWrapping=""Wrap"" Opacity=""0.8"" Margin=""0,0,0,10""
               Text=""These folders in ExtensionsData don't belong to any installed add-on (enabled, disabled or built-in). They're usually left behind when an add-on is uninstalled. Ticked folders go to the Recycle Bin, so you can restore them if needed.""/>
    <DockPanel Margin=""0,0,0,4"" LastChildFill=""False"">
        <TextBlock x:Name=""txtTotal"" Foreground=""{DynamicResource TextBrush}"" VerticalAlignment=""Center""/>
        <TextBlock x:Name=""txtCount"" Foreground=""{DynamicResource TextBrush}"" Opacity=""0.8"" VerticalAlignment=""Center"" Margin=""12,0,0,0""/>
        <Button x:Name=""btnNone"" DockPanel.Dock=""Right"" Content=""Deselect All"" Padding=""8,2"" Margin=""6,0,0,0""/>
        <Button x:Name=""btnAll"" DockPanel.Dock=""Right"" Content=""Select All"" Padding=""8,2""/>
    </DockPanel>
    <Border BorderThickness=""1"" BorderBrush=""{DynamicResource NormalBorderBrush}"" Padding=""6"">
        <ScrollViewer MaxHeight=""320"" VerticalScrollBarVisibility=""Auto"">
            <StackPanel x:Name=""pnlItems""/>
        </ScrollViewer>
    </Border>
    <CheckBox x:Name=""chkBackup"" IsChecked=""True"" Margin=""0,12,0,0""
              Content=""Save a Zip Backup First (Recommended)""/>
    <TextBlock x:Name=""txtBackup"" Foreground=""{DynamicResource TextBrush}"" Opacity=""0.7"" Margin=""22,2,0,0"" TextWrapping=""Wrap""/>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,20,0,0"">
        <Button x:Name=""btnOk"" Content=""Move to Recycle Bin"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
</StackPanel>";

            var content = Util.ShowXamlDialog(api, Title, xaml, c =>
            {
                var panel = (Panel)c.FindName("pnlItems");
                AddCheckItems(panel, leftovers, true);
                ((TextBlock)c.FindName("txtTotal")).Text = leftovers.Count + " folders, " + Util.FormatSize(leftovers.Sum(x => x.Size));
                ListTools.Track(panel.Children.OfType<CheckBox>().ToList(), (TextBlock)c.FindName("txtCount"), (Button)c.FindName("btnOk"), "Move to Recycle Bin");
                ((Button)c.FindName("btnAll")).Click += delegate { SetAll(panel, true, false); };
                ((Button)c.FindName("btnNone")).Click += delegate { SetAll(panel, false, false); };
                ((TextBlock)c.FindName("txtBackup")).Text = "Saved in " + BackupDir +
                    ". Restore with Extensions > Playnite Toolkit > Restore extension data from a backup.";
            });
            if (content == null)
            {
                return;
            }

            var chosen = CheckedItems((Panel)content.FindName("pnlItems"));
            if (chosen.Count == 0)
            {
                return;
            }

            string backupFile = null;
            if (Util.IsChecked(content, "chkBackup"))
            {
                Exception backupError = null;
                var skipped = 0;
                backupFile = Util.FreePath(BackupDir, "Extension data cleanup " + DateTime.Now.ToString("yyyy-MM-dd HHmmss"), ".zip");
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    try
                    {
                        skipped = ZipFolders(chosen, backupFile, progress);
                    }
                    catch (Exception ex)
                    {
                        backupError = ex;
                    }
                }, new GlobalProgressOptions("Backing up\u2026", false));

                if (backupError != null || skipped > 0)
                {
                    var why = backupError != null ? backupError.Message : skipped + " file(s) were in use and couldn't be backed up";
                    if (api.Dialogs.ShowMessage("The backup isn't complete: " + why + ".\n\nRemove the folders anyway?",
                            Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    {
                        return;
                    }
                }
            }

            var failed = new List<string>();
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                foreach (var d in chosen)
                {
                    progress.Text = "Moving to the Recycle Bin: " + d.Folder;
                    try
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(d.Path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    }
                    catch (Exception ex)
                    {
                        failed.Add(d.Folder + ": " + ex.Message);
                        logger.Warn(ex, "Playnite Toolkit: couldn't remove " + d.Path);
                    }
                }
            }, new GlobalProgressOptions("Cleaning up…", false));

            var msg = "Moved " + (chosen.Count - failed.Count) + " folder(s), " + Util.FormatSize(chosen.Sum(x => x.Size)) + ", to the Recycle Bin.";
            if (backupFile != null && File.Exists(backupFile))
            {
                msg += "\n\nBackup: " + backupFile;
            }
            if (failed.Count > 0)
            {
                msg += "\n\nCouldn't move:\n - " + string.Join("\n - ", failed);
            }

            if (failed.Count > 0)
            {
                api.Dialogs.ShowMessage(msg, Title);
            }
            else
            {
                Toast.Show(api, msg, backupFile != null && File.Exists(backupFile) ? Path.GetDirectoryName(backupFile) : null);
            }
        }

        private string BackupDir
        {
            get
            {
                var dir = System.IO.Path.Combine(api.Paths.ConfigurationPath, "ToolkitBackups");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>Zips the folders as "&lt;folder&gt;/&lt;files&gt;". Returns how many files were skipped (in use).</summary>
        private static int ZipFolders(List<Item> folders, string zipPath, GlobalProgressActionArgs progress)
        {
            var skipped = 0;
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var d in folders)
                {
                    progress.Text = "Backing up: " + d.Name;
                    var root = d.Path.TrimEnd('\\');
                    var files = Directory.GetFiles(d.Path, "*", SearchOption.AllDirectories);
                    if (files.Length == 0)
                    {
                        zip.CreateEntry(d.Folder + "/"); // keep empty folders too
                    }

                    foreach (var f in files)
                    {
                        var entry = d.Folder + "/" + f.Substring(root.Length).TrimStart('\\').Replace('\\', '/');
                        try
                        {
                            zip.CreateEntryFromFile(f, entry, CompressionLevel.Optimal);
                        }
                        catch (Exception ex)
                        {
                            skipped++;
                            logger.Warn(ex, "Playnite Toolkit: couldn't back up " + f);
                        }
                    }
                }
            }

            return skipped;
        }

        /// <summary>Puts folders from a cleanup backup zip back into ExtensionsData.</summary>
        public void RestoreExtensionData()
        {
            var file = api.Dialogs.SelectFile("Extension data backup|*.zip", BackupDir);
            if (string.IsNullOrEmpty(file))
            {
                return;
            }

            List<string> folders;
            try
            {
                using (var zip = ZipFile.OpenRead(file))
                {
                    folders = zip.Entries
                        .Select(e => e.FullName.Replace('\\', '/'))
                        .Where(n => n.Contains("/"))
                        .Select(n => n.Substring(0, n.IndexOf('/')))
                        .Where(n => n.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(n => n)
                        .ToList();
                }
            }
            catch (Exception ex)
            {
                api.Dialogs.ShowErrorMessage("That zip couldn't be read:\n" + ex.Message, Title);
                return;
            }

            if (folders.Count == 0)
            {
                api.Dialogs.ShowMessage("That zip doesn't contain any extension data folders.", Title);
                return;
            }

            var dataRoot = api.Paths.ExtensionsDataPath;
            var items = folders.Select(f => new Item
            {
                Folder = f,
                Name = f,
                Label = f + (Directory.Exists(System.IO.Path.Combine(dataRoot, f)) ? "  (exists - will be replaced)" : string.Empty)
            }).ToList();

            var xaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
            Margin=""20"" Width=""560"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Restore Extension Data"" FontSize=""16"" FontWeight=""Bold"" Margin=""0,0,0,10""/>
    <TextBlock Foreground=""{DynamicResource TextBrush}"" TextWrapping=""Wrap"" Opacity=""0.8"" Margin=""0,0,0,10""
               Text=""Tick the folders to put back into ExtensionsData. Restart Playnite afterwards so add-ons pick them up.""/>
    <DockPanel Margin=""0,0,0,4"" LastChildFill=""False"">
        <TextBlock x:Name=""txtCount"" Foreground=""{DynamicResource TextBrush}"" Opacity=""0.8"" VerticalAlignment=""Center""/>
        <Button x:Name=""btnNone"" DockPanel.Dock=""Right"" Content=""Deselect All"" Padding=""8,2"" Margin=""6,0,0,0""/>
        <Button x:Name=""btnAll"" DockPanel.Dock=""Right"" Content=""Select All"" Padding=""8,2""/>
    </DockPanel>
    <Border BorderThickness=""1"" BorderBrush=""{DynamicResource NormalBorderBrush}"" Padding=""6"">
        <ScrollViewer MaxHeight=""320"" VerticalScrollBarVisibility=""Auto"">
            <StackPanel x:Name=""pnlItems""/>
        </ScrollViewer>
    </Border>
    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,20,0,0"">
        <Button x:Name=""btnOk"" Content=""Restore"" IsDefault=""True"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
</StackPanel>";

            var content = Util.ShowXamlDialog(api, Title, xaml, c =>
            {
                var panel = (Panel)c.FindName("pnlItems");
                AddCheckItems(panel, items, false);
                ListTools.Track(panel.Children.OfType<CheckBox>().ToList(), (TextBlock)c.FindName("txtCount"), (Button)c.FindName("btnOk"), "Restore");
                ((Button)c.FindName("btnAll")).Click += delegate { SetAll(panel, true, false); };
                ((Button)c.FindName("btnNone")).Click += delegate { SetAll(panel, false, false); };
            });
            if (content == null)
            {
                return;
            }

            var chosen = CheckedItems((Panel)content.FindName("pnlItems"));
            if (chosen.Count == 0)
            {
                return;
            }

            var wanted = new HashSet<string>(chosen.Select(x => x.Folder), StringComparer.OrdinalIgnoreCase);
            Exception error = null;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                try
                {
                    using (var zip = ZipFile.OpenRead(file))
                    {
                        // Replace whole folders: anything already there goes to the Recycle Bin first.
                        foreach (var f in wanted)
                        {
                            var target = System.IO.Path.Combine(dataRoot, f);
                            if (Directory.Exists(target))
                            {
                                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(target,
                                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                            }

                            Directory.CreateDirectory(target);
                        }

                        var fullRoot = System.IO.Path.GetFullPath(dataRoot).TrimEnd('\\') + "\\";
                        foreach (var entry in zip.Entries)
                        {
                            var name = entry.FullName.Replace('\\', '/');
                            var slash = name.IndexOf('/');
                            if (slash <= 0 || !wanted.Contains(name.Substring(0, slash)))
                            {
                                continue;
                            }

                            var dest = System.IO.Path.GetFullPath(System.IO.Path.Combine(dataRoot, name.Replace('/', '\\')));
                            if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                            {
                                continue; // never write outside ExtensionsData
                            }

                            if (name.EndsWith("/"))
                            {
                                Directory.CreateDirectory(dest);
                                continue;
                            }

                            progress.Text = "Restoring " + name;
                            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                            entry.ExtractToFile(dest, true);
                        }
                    }
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            }, new GlobalProgressOptions("Restoring extension data…", false));

            if (error != null)
            {
                logger.Error(error, "Playnite Toolkit restore failed");
                api.Dialogs.ShowErrorMessage("Restore failed:\n" + error.Message, Title);
                return;
            }

            api.Dialogs.ShowMessage("Restored " + chosen.Count + " folder(s). Restart Playnite so the add-ons pick them up.", Title);
        }

        private string PluginName(Plugin plugin)
        {
            // The display name is in the add-on's extension.yaml; fall back to the class name.
            try
            {
                var dir = System.IO.Path.GetDirectoryName(plugin.GetType().Assembly.Location);
                var yaml = System.IO.Path.Combine(dir, "extension.yaml");
                if (File.Exists(yaml))
                {
                    var n = Util.YamlValue(Util.ReadText(yaml), "Name");
                    if (!string.IsNullOrEmpty(n))
                    {
                        return n;
                    }
                }
            }
            catch
            {
            }

            return plugin.GetType().Name;
        }

        private static void AddCheckItems(Panel panel, IEnumerable<Item> items, bool isChecked)
        {
            foreach (var it in items)
            {
                var cb = new CheckBox { Margin = new Thickness(0, 2, 0, 2), Tag = it, IsChecked = isChecked };
                if (it.IsSensitive)
                {
                    cb.Content = new TextBlock { Text = it.Label, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB7, 0x4D)) };
                }
                else
                {
                    cb.Content = it.Label;
                }

                panel.Children.Add(cb);
            }
        }

        private static void SetAll(Panel panel, bool value, bool skipSensitive)
        {
            foreach (var cb in panel.Children.OfType<CheckBox>())
            {
                var it = cb.Tag as Item;
                cb.IsChecked = value && !(skipSensitive && it != null && it.IsSensitive);
            }
        }

        private static List<Item> CheckedItems(Panel panel)
        {
            return panel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (Item)c.Tag).ToList();
        }

        private static void FillCombo(ComboBox combo, List<Item> items, string selectedId)
        {
            var sel = 0;
            for (var i = 0; i < items.Count; i++)
            {
                combo.Items.Add(new ComboBoxItem { Content = items[i].Label, Tag = items[i] });
                if (!string.IsNullOrEmpty(selectedId) && items[i].Id == selectedId)
                {
                    sel = i;
                }
            }

            if (combo.Items.Count > 0)
            {
                combo.SelectedIndex = sel;
            }
        }

        // ------------------------------------------------------------ pack

        public void Pack()
        {
            var cfg = api.Paths.ConfigurationPath;
            List<Item> desktopThemes = null, fullscreenThemes = null, userExtensions = null, dataFolders = null;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                desktopThemes = UserThemes("Desktop");
                fullscreenThemes = UserThemes("Fullscreen");
                userExtensions = UserExtensions();
                dataFolders = ExtensionDataFolders(); // measuring folder sizes can take a moment
            }, new GlobalProgressOptions("Reading themes and add-ons\u2026", false));

            var content = Util.ShowXamlDialog(api, Title, PackXaml, c =>
            {
                FillCombo((ComboBox)c.FindName("cmbDesktopTheme"), desktopThemes, Util.JsonStringValue(System.IO.Path.Combine(cfg, "config.json"), "Theme"));
                FillCombo((ComboBox)c.FindName("cmbFullscreenTheme"), fullscreenThemes, Util.JsonStringValue(System.IO.Path.Combine(cfg, "fullscreenConfig.json"), "Theme"));
                if (desktopThemes.Count == 0)
                {
                    var chk = (CheckBox)c.FindName("chkDesktopTheme");
                    chk.IsChecked = false;
                    chk.IsEnabled = false;
                    chk.Content = "Desktop Theme (None)";
                }

                if (fullscreenThemes.Count == 0)
                {
                    var chk = (CheckBox)c.FindName("chkFullscreenTheme");
                    chk.IsChecked = false;
                    chk.IsEnabled = false;
                    chk.Content = "Fullscreen Theme (None)";
                }

                var pnlExt = (Panel)c.FindName("pnlExtensions");
                var pnlData = (Panel)c.FindName("pnlData");
                AddCheckItems(pnlExt, userExtensions, true);
                AddCheckItems(pnlData, dataFolders.Where(d => !d.IsUnknown), false);
                ListTools.Track(pnlExt.Children.OfType<CheckBox>().ToList(), (TextBlock)c.FindName("txtExtCount"), null, null);
                ListTools.Track(pnlData.Children.OfType<CheckBox>().ToList(), (TextBlock)c.FindName("txtDataCount"), null, null);
                ((Button)c.FindName("btnExtAll")).Click += delegate { SetAll(pnlExt, true, false); };
                ((Button)c.FindName("btnExtNone")).Click += delegate { SetAll(pnlExt, false, false); };
                ((Button)c.FindName("btnDataAll")).Click += delegate
                {
                    // sign-ins and keys are only ticked after the warning has been read
                    var risky = pnlData.Children.OfType<CheckBox>().Select(b => b.Tag as Item).Where(i => i != null && i.IsSensitive).ToList();
                    if (risky.Count == 0)
                    {
                        SetAll(pnlData, true, false);
                        return;
                    }

                    var pick = Dlg.Ask(api, "Tick Sign-Ins and Keys Too?",
                        "These hold your sign-ins or keys:\n\n - " + string.Join("\n - ", risky.Select(i => i.Name + " (" + i.Reason + ")")) +
                        "\n\nAnyone with the pack file could use them.",
                        "Cancel", "Leave Them Unticked", "Tick Them");
                    if (pick == 1)
                    {
                        SetAll(pnlData, true, true);
                    }
                    else if (pick == 2)
                    {
                        SetAll(pnlData, true, false);
                    }
                };
                ((Button)c.FindName("btnDataNone")).Click += delegate { SetAll(pnlData, false, false); };
            }, true);
            if (content == null)
            {
                return;
            }

            var themes = new List<Item>();
            foreach (var pair in new[] { new[] { "chkDesktopTheme", "cmbDesktopTheme" }, new[] { "chkFullscreenTheme", "cmbFullscreenTheme" } })
            {
                var cmb = (ComboBox)content.FindName(pair[1]);
                if (Util.IsChecked(content, pair[0]) && cmb.SelectedItem != null)
                {
                    themes.Add((Item)((ComboBoxItem)cmb.SelectedItem).Tag);
                }
            }

            var settings = Util.IsChecked(content, "chkSettings");
            var extensions = Util.IsChecked(content, "chkExtensions") ? CheckedItems((Panel)content.FindName("pnlExtensions")) : new List<Item>();
            var data = Util.IsChecked(content, "chkData") ? CheckedItems((Panel)content.FindName("pnlData")) : new List<Item>();

            if (themes.Count == 0 && !settings && extensions.Count == 0 && data.Count == 0)
            {
                Toast.Show(api, "Nothing was selected to pack.");
                return;
            }

            var perGame = data.Where(d => d.TracksGames).ToList();
            if (perGame.Count > 0)
            {
                var answer = Dlg.Ask(api, "Include Add-On Data About Games?",
                    "These add-ons keep data about specific games in this library:\n\n - " +
                    string.Join("\n - ", perGame.Select(d => d.Name)) +
                    "\n\nIf the other Playnite doesn't have all the same games, it may show \"Game not found\" messages at startup, " +
                    "or lists and notes for games it doesn't have.",
                    "Cancel", "Leave These Out", "Include Them");
                if (answer <= 0)
                {
                    return;
                }

                if (answer == 1)
                {
                    data = data.Where(d => !d.TracksGames).ToList();
                }
            }

            var secrets = data.Where(d => d.IsSensitive).ToList();
            if (secrets.Count > 0)
            {
                var answer = Dlg.Ask(api, "Include Sign-Ins and Keys?",
                    "You're including add-on data that holds your sign-ins or keys:\n\n - " +
                    string.Join("\n - ", secrets.Select(d => d.Name + " (" + d.Reason + ")")) +
                    "\n\nAnyone with this pack file could use them.",
                    "Cancel", "Leave These Out", "Include Them");
                if (answer <= 0)
                {
                    return;
                }

                if (answer == 1)
                {
                    data = data.Where(d => !d.IsSensitive).ToList();
                    if (themes.Count == 0 && !settings && extensions.Count == 0 && data.Count == 0)
                    {
                        Toast.Show(api, "Nothing was left to pack.");
                        return;
                    }
                }
            }

            var folder = api.Dialogs.SelectFolder();
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            var target = Util.FreePath(folder, "Playnite theme & settings " + DateTime.Now.ToString("yyyy-MM-dd"), ".pnpack");
            var temp = Util.NewTempDir();
            var skippedFiles = 0;
            var items = new JArray();
            Exception error = null;
            try
            {
                // Copying and zipping can take a while: do it in the background so Playnite stays responsive.
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    try
                    {
                        progress.ProgressMaxValue = themes.Count + (settings ? 1 : 0) + extensions.Count + data.Count + 1;
                        progress.IsIndeterminate = false;
                        foreach (var t in themes)
                        {
                            progress.Text = "Packing theme: " + t.Label;
                            skippedFiles += CopyFolderTolerant(t.Path, System.IO.Path.Combine(temp, "themes", t.Mode, t.Folder));
                            items.Add(JObject.FromObject(new { Kind = "Theme", Mode = t.Mode, Folder = t.Folder, Name = t.Label }));
                            progress.CurrentProgressValue++;
                        }

                        if (settings)
                        {
                            progress.Text = "Packing settings";
                            Directory.CreateDirectory(System.IO.Path.Combine(temp, "config"));
                            foreach (var file in new[] { "config.json", "fullscreenConfig.json" })
                            {
                                var src = System.IO.Path.Combine(cfg, file);
                                if (File.Exists(src))
                                {
                                    File.Copy(src, System.IO.Path.Combine(temp, "config", file), true);
                                    items.Add(JObject.FromObject(new { Kind = "Config", Folder = file, Name = file }));
                                }
                            }

                            progress.CurrentProgressValue++;
                        }

                        foreach (var e in extensions)
                        {
                            progress.Text = "Packing extension: " + e.Name;
                            skippedFiles += CopyFolderTolerant(e.Path, System.IO.Path.Combine(temp, "extensions", e.Folder));
                            items.Add(JObject.FromObject(new { Kind = "Extension", Folder = e.Folder, Name = e.Label }));
                            progress.CurrentProgressValue++;
                        }

                        foreach (var d in data)
                        {
                            progress.Text = "Packing extension data: " + d.Name;
                            skippedFiles += CopyFolderTolerant(d.Path, System.IO.Path.Combine(temp, "extensionsdata", d.Folder));
                            items.Add(JObject.FromObject(new { Kind = "ExtensionData", Folder = d.Folder, Name = d.Name, IsLibrary = d.IsLibrary, IsSensitive = d.IsSensitive, Reason = d.Reason }));
                            progress.CurrentProgressValue++;
                        }

                        progress.Text = "Compressing…";
                        var manifest = new JObject();
                        manifest["Format"] = PackFormat;
                        manifest["Version"] = 1;
                        manifest["Created"] = DateTime.Now.ToString("s");
                        manifest["Items"] = items;
                        Util.WriteText(System.IO.Path.Combine(temp, "manifest.json"), manifest.ToString(Formatting.Indented));
                        ZipFile.CreateFromDirectory(temp, target);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                }, new GlobalProgressOptions("Packing theme & settings…", false));

                if (error != null)
                {
                    throw error;
                }

                var msg = "Packed " + items.Count + " item(s) to:\n" + target +
                          "\n\nOn the other PC: Extensions > Playnite Toolkit > Unpack theme & settings...";
                if (skippedFiles > 0)
                {
                    msg += "\n\n" + skippedFiles + " file(s) were in use and skipped (see Playnite's log). Usually these are caches and don't matter.";
                }

                if (skippedFiles > 0)
                {
                    Dlg.Ask(api, "Pack Finished", msg, "OK");
                }
                else
                {
                    Toast.Show(api, msg, Path.GetDirectoryName(target));
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit pack failed");
                Dlg.Ask(api, "Pack Failed", ex.Message, "OK");
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        /// <summary>Copies a folder, skipping locked files. Returns how many files couldn't be copied.</summary>
        private static int CopyFolderTolerant(string source, string dest)
        {
            var failed = 0;
            Directory.CreateDirectory(dest);
            var root = source.TrimEnd('\\');
            foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(System.IO.Path.Combine(dest, dir.Substring(root.Length).TrimStart('\\')));
            }

            foreach (var f in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = System.IO.Path.Combine(dest, f.Substring(root.Length).TrimStart('\\'));
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
                    File.Copy(f, target, true);
                }
                catch (Exception ex)
                {
                    failed++;
                    logger.Warn(ex, "Playnite Toolkit: couldn't copy " + f);
                }
            }

            return failed;
        }

        // ------------------------------------------------------------ unpack

        /// <summary>True once the last Unpack went through and Playnite is waiting to be closed.</summary>
        public bool UnpackStarted;

        public void Unpack()
        {
            UnpackStarted = false;
            var file = api.Dialogs.SelectFile("Playnite theme & settings pack|*.pnpack");
            if (string.IsNullOrEmpty(file))
            {
                return;
            }

            var staging = Util.NewTempDir();
            var keep = false;
            try
            {
                var payload = System.IO.Path.Combine(staging, "payload");
                Exception extractError = null;
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    try
                    {
                        ZipFile.ExtractToDirectory(file, payload);
                    }
                    catch (Exception ex)
                    {
                        extractError = ex;
                    }
                }, new GlobalProgressOptions("Opening the pack\u2026", false));
                if (extractError != null)
                {
                    throw extractError;
                }

                var manifestPath = System.IO.Path.Combine(payload, "manifest.json");
                if (!File.Exists(manifestPath))
                {
                    throw new InvalidDataException("Not a Playnite Toolkit / Playnite Transfer pack (manifest.json missing).");
                }

                var manifest = JToken.Parse(Util.ReadText(manifestPath));
                if (Util.Str(manifest, "Format") != PackFormat)
                {
                    throw new InvalidDataException("Not a Playnite Toolkit / Playnite Transfer pack.");
                }

                var cfg = api.Paths.ConfigurationPath;
                var dataDir = api.Paths.ExtensionsDataPath;
                var backup = System.IO.Path.Combine(cfg, "TransferBackup", DateTime.Now.ToString("yyyy-MM-dd_HHmmss"));

                var ops = new JArray();
                var lines = new List<string>();
                foreach (var it in Util.Items(manifest["Items"]))
                {
                    var kind = Util.Str(it, "Kind");
                    var folder = Util.Str(it, "Folder");
                    var name = Util.Str(it, "Name");
                    switch (kind)
                    {
                        case "Theme":
                            var mode = Util.Str(it, "Mode");
                            var rel = System.IO.Path.Combine("Themes", mode, folder);
                            ops.Add(Op(System.IO.Path.Combine(payload, "themes", mode, folder), System.IO.Path.Combine(cfg, rel), System.IO.Path.Combine(backup, rel)));
                            lines.Add(mode + " theme: " + name);
                            break;
                        case "Config":
                            ops.Add(Op(System.IO.Path.Combine(payload, "config", folder), System.IO.Path.Combine(cfg, folder), System.IO.Path.Combine(backup, folder)));
                            lines.Add("Settings: " + folder);
                            break;
                        case "Extension":
                            var erel = System.IO.Path.Combine("Extensions", folder);
                            ops.Add(Op(System.IO.Path.Combine(payload, "extensions", folder), System.IO.Path.Combine(cfg, erel), System.IO.Path.Combine(backup, erel)));
                            lines.Add("Extension: " + name);
                            break;
                        case "ExtensionData":
                            ops.Add(Op(System.IO.Path.Combine(payload, "extensionsdata", folder), System.IO.Path.Combine(dataDir, folder), System.IO.Path.Combine(backup, "ExtensionsData", folder)));
                            var reason = Util.Str(it, "Reason");
                            lines.Add("Extension data: " + name +
                                      (!string.IsNullOrEmpty(reason) ? "  (" + reason + ")" : Util.Bool(it, "IsLibrary") ? "  (includes a store sign-in)" : string.Empty));
                            break;
                    }
                }

                if (ops.Count == 0)
                {
                    throw new InvalidDataException("The pack is empty.");
                }

                var answer = Dlg.Ask(api, "Unpack This Pack?",
                    "This pack contains:\n\n - " + string.Join("\n - ", lines) +
                    "\n\nMatching items on this PC will be replaced. The current ones are backed up to:\n" + backup +
                    "\n\nThe changes are applied after Playnite closes, then Playnite reopens on its own.",
                    "Cancel", "Unpack");
                if (answer != 1)
                {
                    return;
                }

                Util.WriteText(System.IO.Path.Combine(staging, "ops.json"), ops.ToString(Formatting.Indented));
                var helper = System.IO.Path.Combine(staging, "apply.ps1");
                Util.WriteText(helper, ApplyHelper);

                var proc = Process.GetCurrentProcess();
                var exe = proc.MainModule.FileName;
                var args = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + helper + "\" -Staging \"" + staging +
                           "\" -WaitPid " + proc.Id + " -Restart \"" + exe + "\"";
                Process.Start(new ProcessStartInfo("powershell.exe", args) { WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = true });
                keep = true;
                UnpackStarted = true;

                Dlg.Ask(api, "Ready to Apply",
                    "Now fully exit Playnite (main menu > Exit, or right-click the tray icon > Exit).\n\nThe theme and settings are applied as soon as it closes, and Playnite starts again by itself.",
                    "OK");
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit unpack failed");
                Dlg.Ask(api, "Unpack Failed", ex.Message, "OK");
            }
            finally
            {
                if (!keep)
                {
                    Util.DeleteDir(staging);
                }
            }
        }

        private static JObject Op(string src, string dst, string backup)
        {
            var o = new JObject();
            o["Src"] = src;
            o["Dst"] = dst;
            o["Backup"] = backup;
            return o;
        }
    }
}
