using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Data;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    /// <summary>
    /// Playnite Toolkit by Kryzalin:
    ///  - move games, theme and settings to another Playnite (formerly Playnite Transfer)
    ///  - give this Playnite's window its own icon and name (formerly Window Identity)
    ///  - bulk metadata edits with Claude: export games, apply an edits file with preview + backup, undo
    ///  - black borders for icons, covers and backgrounds, from Steam, SteamGridDB, IGDB or a file, or on what a game already has
    ///  - mark Steam Guides links that lead to no guides, and recheck them each quarter
    ///  - keep the age region and platform status of software entries up to date from their release dates
    ///  - check Winget and GitHub for newer versions of software entries
    ///  - draw headers, covers and backgrounds for software entries
    ///  - search window: open web searches for a game on your own list of sites
    ///  - upload the owned games list to GitHub for the SteamGifts userscript
    ///  - link helpers for themes: {PluginConverter Plugin=PlayniteToolkit, Converter=LinkRowConverter|LinkKindConverter|LinkGlyphConverter}
    /// </summary>
    public class ToolkitPlugin : GenericPlugin
    {
        public const string Title = "Playnite Toolkit";
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Guid pluginId = Guid.Parse("d3b6f1a2-6c1e-4f0b-9a57-3e2c8b7d4f10");

        private readonly GameTransfer games;
        private readonly PackTransfer pack;
        private readonly WindowIdentity identity;
        private readonly ClaudeEdits claude;
        private readonly OwnedGamesSync owned;
        private readonly MediaBorders borders;
        private readonly ArtQueue artQueue;
        private readonly ImageSources sources;
        private readonly ConsistencyCheck check;
        private readonly SteamGuides guides;
        private readonly AppAges ages;
        private readonly AppUpdates updates;
        private readonly LaunchBoxUpdate launchBox;
        private readonly ToolkitCleanup cleanup;
        private readonly SearchWindow search;

        private void OpenLog()
        {
            var logPath = Util.LogFile;
            if (string.IsNullOrEmpty(logPath) || !System.IO.File.Exists(logPath))
            {
                PlayniteApi.Dialogs.ShowMessage("There's no log yet. It starts filling as you use Toolkit tools.", "Playnite Toolkit");
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(logPath);
            }
            catch (Exception)
            {
                // no program is set for .log files: Notepad always exists
                System.Diagnostics.Process.Start("notepad.exe", "\"" + logPath + "\"");
            }
        }

        public ToolkitPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            Util.LogFile = System.IO.Path.Combine(GetPluginUserDataPath(), "toolkit.log");
            cleanup = new ToolkitCleanup(api, GetPluginUserDataPath());
            games = new GameTransfer(api);
            pack = new PackTransfer(api);
            identity = new WindowIdentity(api, GetPluginUserDataPath());
            claude = new ClaudeEdits(api, GetPluginUserDataPath());
            owned = new OwnedGamesSync(api, GetPluginUserDataPath());
            sources = new ImageSources(api, GetPluginUserDataPath());
            launchBox = new LaunchBoxUpdate(api, GetPluginUserDataPath());
            borders = new MediaBorders(api, GetPluginUserDataPath(), sources);
            check = new ConsistencyCheck(api, claude);
            guides = new SteamGuides(api, GetPluginUserDataPath());
            ages = new AppAges(api, GetPluginUserDataPath());
            updates = new AppUpdates(api, GetPluginUserDataPath(), ages);
            ages.Changed = updates.SyncHeaders;
            updates.OpenApps = () => Run(() =>
            {
                ToolkitWindow.lastPage = "Apps";
                AppUpdates.StartFilter = 5;
                OpenToolkit();
            });
            artQueue = new ArtQueue(api, borders, updates);
            search = new SearchWindow(api, GetPluginUserDataPath());

            AddConvertersSupport(new AddConvertersSupportArgs
            {
                SourceName = "PlayniteToolkit",
                Converters = new List<IValueConverter> { new LinkRowConverter(), new LinkKindConverter(), new LinkGlyphConverter(), new HasPlayActionConverter() }
            });
        }

        public override Guid Id
        {
            get { return pluginId; }
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            Util.Log("Playnite started");
            System.Threading.Tasks.Task.Run(() => Util.SweepTemp());
            try
            {
                identity.MigrateOldData();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't copy the old window icon/name");
            }

            identity.Apply();
            owned.SyncInBackground();
            CheckGuidesIfDue();
            UpdateAppAges();
            CheckAppUpdatesIfDue();
            try
            {
                updates.WatchInstalled();
                updates.CheckInstalledInBackground();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't start the installed check");
            }

            try
            {
                launchBox.RunIfDue();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't start the LaunchBox database update");
            }
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            owned.SyncInBackground();
            try
            {
                updates.CheckInstalledInBackground();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't start the installed check");
            }

            CheckGuidesIfDue();
            UpdateAppAges();
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            Util.Log("Playnite closing");
            guides.Stop();
            owned.SyncOnExit();
        }

        private void CheckAppUpdatesIfDue()
        {
            try
            {
                updates.RunIfDue();
                updates.RemindIfDue();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't start the app update check");
            }
        }

        private void UpdateAppAges()
        {
            try
            {
                ages.RunIfOn();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't update the app ages");
            }
        }

        private void CheckGuidesIfDue()
        {
            try
            {
                guides.RunIfDue();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't start the Steam Guides check");
            }
        }

        /// <summary>The "Open Toolkit" button in Playnite's top bar.</summary>
        public override IEnumerable<TopPanelItem> GetTopPanelItems()
        {
            // a toolbox drawn here, so it needs no picture file or icon font
            var icon = new System.Windows.Shapes.Path
            {
                Data = System.Windows.Media.Geometry.Parse("F0 M6,2 H14 V6 H19 V10 H1 V6 H6 Z M8,4 V6 H12 V4 Z M1,11.5 H19 V18 H1 Z"),
                Stretch = System.Windows.Media.Stretch.Uniform,
                Width = 20,
                Height = 18,
                Opacity = 0.65
            };
            icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextBrush");
            yield return new TopPanelItem { Title = "Open Toolkit", Icon = icon, Activated = () => Run(OpenToolkit) };
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            var selected = args.Games;
            var anyApp = selected.Any(AppUpdates.IsApp);
            var anyGame = selected.Any(g => !AppUpdates.IsApp(g));
            var single = selected.Count == 1;
            var more = Title + "|Image Tools"; // "|" makes a submenu
            var steam = Title + "|Steam Guides";

            if (single)
            {
                yield return Item(Title, "Set Image...", () => borders.SetImage(selected[0]));
                yield return Item(Title, "Search Sites...", () =>
                {
                    search.Pending = selected[0];
                    ToolkitWindow.lastPage = "Search";
                    OpenToolkit();
                });
            }

            if (anyGame)
            {
                yield return Item(Title, "Get Images...", () => borders.GetImages(selected));
                if (single)
                {
                    yield return Item(more, "Copy Images to Other Copies...", () => borders.CopyImages(selected[0]));
                }

                yield return Item(more, "Add or Fix Image Borders...", () => borders.FixCurrent(selected));
                yield return Item(more, "-", null);
                yield return Item(more, "Art Queue...", () => artQueue.Show(selected[0]));
                yield return Item(more, "Mark Art Done", () => artQueue.MarkDone(selected));
                yield return Item(more, "Mark Art Not Done", () => artQueue.MarkNotDone(selected));
            }

            if (anyApp)
            {
                yield return Item(Title, "Create Artwork...", () => updates.CreateArt(selected));
                yield return Item(Title, "Restore Previous Artwork", () => updates.RestoreArt(selected));
                yield return Item(Title, "-", null);
                yield return Item(Title, "Check for Update", () => updates.CheckSelected(selected));
                yield return Item(Title, "Download Installer...", () => updates.DownloadFor(selected));
                if (!anyGame)
                {
                    yield return Item(more, "Get Images...", () => borders.GetImages(selected));
                    yield return Item(more, "Add or Fix Image Borders...", () => borders.FixCurrent(selected));
                }
            }

            yield return Item(Title, "Set Installed File...", () => updates.SetInstalledFiles(selected.ToList()));
            yield return Item(Title, "-", null);
            yield return Item(Title, "Export for Claude...", () => claude.ExportSelected(selected));
            yield return Item(Title, "Export for Another Playnite...", () => games.Export(selected));

            if (anyGame)
            {
                yield return Item(Title, "-", null);
                yield return Item(steam, "Check Steam Guides Links", () => guides.CheckSelected(selected));
                yield return Item(steam, "Add Missing Steam Guides Links...", () => guides.AddToSelected(selected));
            }
        }

        private GameMenuItem Item(string section, string text, Action action)
        {
            var item = new GameMenuItem { MenuSection = section, Description = text };
            if (action != null)
            {
                item.Action = a =>
                {
                    Util.Log("Menu: " + text + " (" + a.Games.Count + " selected" + (a.Games.Count == 1 ? ": " + a.Games[0].Name : string.Empty) + ")");
                    Run(action);
                };
            }

            return item;
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            var section = "@" + Title; // a leading @ puts it under the Extensions menu
            yield return new MainMenuItem { MenuSection = section, Description = "Open Toolkit...", Action = a => Run(OpenToolkit) };
        }

        private void OpenToolkit()
        {
            const string transfer = "Transfer and Backup";
            const string edits = "Claude Edits";
            const string list = "Owned Games";
            const string setup = "Settings";
            const string steam = "Steam Guides";
            const string apps = "Apps";
            const string art = "Art";
            const string searchPage = "Search";
            var tools = new[]
            {
                new ToolEntry(transfer, "Import Game(s)...", "Adds games exported from another Playnite.", games.Import),
                new ToolEntry(transfer, "Pack Theme & Settings...", "Saves your theme, layout and settings, plus any add-ons and add-on data you tick, to one file for another Playnite.", pack.Pack),
                new ToolEntry(transfer, "Unpack Theme & Settings...", "Installs a packed file here. Matching items are replaced; the current ones are backed up first.", pack.Unpack),
                new ToolEntry(transfer, "Clean Up Leftover Extension Data...", "Finds data folders that no installed add-on uses. The ones you tick go to the Recycle Bin.", pack.CleanUpExtensionData),
                new ToolEntry(transfer, "Clean Up Toolkit Backups...", "Removes old copies the Toolkit kept of replaced pictures, Claude edits and packs, plus leftover downloads. You see the sizes first.", cleanup.Run),
                new ToolEntry(transfer, "Restore Extension Data...", "Puts folders back from a backup made by the cleanup.", pack.RestoreExtensionData),
                new ToolEntry(art, "Art Queue...", "Games whose header, cover or background isn't marked done yet, with a report of how far along you are. Set, build or approve art in one window.", artQueue.Show),
                new ToolEntry(edits, "Export Unfinished Games...", "Saves the next games that aren't finished to a file for Claude to work on. Changes nothing.", claude.ExportUnfinished),
                new ToolEntry(edits, "Apply Edits from Claude...", "Shows old and new values from Claude's file, then changes only what you leave ticked.", claude.Apply),
                new ToolEntry(edits, "Undo Last Claude Edits", "Puts back the values from before the last Apply.", claude.Undo),
                new ToolEntry(list, "Update Owned Games List Now", "Uploads your owned games list to GitHub for the SteamGifts script.", owned.UpdateNow),
                new ToolEntry(list, "Games with No Steam Match...", "Lists owned games that couldn't be matched to a Steam entry.", owned.ShowUnmatched),
                new ToolEntry(edits, "Check Release Dates and Series...", "Reports copies that disagree, possible missing series and missing dates. Changes nothing.", check.Show),
                new ToolEntry(apps, "Check for App Updates", "Asks Winget and GitHub for newer versions, then you choose what to apply. Also runs by itself once a month.", updates.CheckNow),
                new ToolEntry(apps, "Review Found Updates...", "Opens the updates still waiting from the last check.", updates.ReviewPending),
                new ToolEntry(apps, "Download Installers...", "Downloads installers for applied or out-of-date Winget apps, keeping one old copy.", updates.DownloadQueued),
                new ToolEntry(apps, "Create App Artwork...", "Draws headers, covers and backgrounds from each app's logo. You preview them before anything changes.", updates.CreateArtForApps),
                new ToolEntry(apps, "Open Logos Folder", "Put a logo here, named after the app, to use it in the artwork.", updates.OpenLogos),
                new ToolEntry(apps, "Manual Checks Due...", "Lists the apps you check yourself that are due, with their pages and room to type a new version.", updates.ShowManual),
                new ToolEntry(apps, "App Update Sources...", "Tells the check where to look for each app.", updates.EditSources),
                new ToolEntry(apps, "Update App Ages...", "Sets each app's age region and platform status from its release date. After the first time it also does this by itself.", ages.UpdateNow),
                new ToolEntry(steam, "Recheck Missing Guides", "Looks again at links marked (None) or (No English). This also runs by itself once a quarter.", guides.Recheck),
                new ToolEntry(steam, "Check All Guide Links", "Names every Steam Guides link by what Steam has. Slow the first time; you can cancel and run it again to carry on.", guides.CheckAll),
                new ToolEntry(steam, "Add Missing Guide Links...", "Finds games with no Steam Guides link and shows what it would add. Nothing changes until you confirm.", guides.AddMissing),
                new ToolEntry(steam, "Turned-Down Matches...", "Steam titles you marked \"Not This Game\". Allow one again if it was a mistake.", guides.ShowRejected),
                new ToolEntry(steam, "Show Last Report", "What the last check changed and what it couldn't reach.", guides.ShowReport),
                new ToolEntry(setup, "Image Sources...", "Keys for SteamGridDB, IGDB and RAWG, used when getting images. Steam, GOG and LaunchBox need none.", sources.Setup),
                new ToolEntry(setup, "LaunchBox Database...", "Downloads LaunchBox's picture database for the Toolkit, now or once a month.", launchBox.Setup),
                new ToolEntry(setup, "Owned Games Upload...", "The GitHub token and which stores go on the owned games list.", owned.Setup),
                new ToolEntry(setup, "Change Export Folder for Claude...", "Where game exports for Claude are saved. Pick a folder your Playnite Edits project can reach, outside your GitHub folder.", claude.ChooseFolder),
                new ToolEntry(setup, "Window Icon & Name...", "Gives this Playnite's window its own icon and name, to tell it apart from another one.", identity.Choose),
                new ToolEntry(setup, "Reset Window Icon & Name", "Goes back to Playnite's own icon and name after a restart.", identity.Reset),
                new ToolEntry(setup, "Open Toolkit Log", "Opens toolkit.log, the Toolkit's recent actions and errors, in your default text program.", OpenLog)
            };

            // Unpack ends with "now exit Playnite", so the window mustn't come back over it
            tools.First(t => t.Name == "Unpack Theme & Settings...").StayClosed = true;

            var groups = new[] { ToolkitWindow.Home, "LIBRARY", art, searchPage, apps, steam, edits, list, "MAINTENANCE", transfer, setup };
            ToolkitWindow.SizeFile = System.IO.Path.Combine(GetPluginUserDataPath(), "window-size.txt");
            ToolkitWindow.Show(PlayniteApi, groups, tools, () => HomePage(tools), Run,
                new Dictionary<string, Func<Action<ToolEntry>, System.Windows.UIElement>>
                {
                    { apps, updates.AppsView },
                    { art, p => artQueue.ArtView(p, tools.First(t => t.Name == "Art Queue...")) },
                    { searchPage, p => search.Page() }
                });
        }

        private HomeData HomePage(ToolEntry[] tools)
        {
            Func<string, ToolEntry> tool = name => tools.First(t => t.Name == name);
            var home = new HomeData();
            int found = 0, manual = 0, installers = 0, unfinished = 0;
            DateTime? lastCheck = null;
            try
            {
                updates.Summary(out found, out manual, out installers, out lastCheck);
                unfinished = claude.UnfinishedCount();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't fill the Home page");
            }

            home.Cards.Add(new HomeCard
            {
                Count = found,
                Title = "App Updates Found",
                Help = "Waiting for you to apply them",
                Button = "Review",
                Color = System.Windows.Media.Color.FromRgb(0x5F, 0xC9, 0x7A),
                Tool = tool("Review Found Updates...")
            });
            home.Cards.Add(new HomeCard
            {
                Count = manual,
                Title = "Manual Checks Due",
                Help = "Apps you check yourself",
                Button = "Open List",
                Color = System.Windows.Media.Color.FromRgb(0xE3, 0xC0, 0x3A),
                Tool = tool("Manual Checks Due...")
            });
            home.Cards.Add(new HomeCard
            {
                Count = installers,
                Title = "Installers to Download",
                Help = "Updated apps, or a saved copy older than the release",
                Button = "Download",
                Color = System.Windows.Media.Color.FromRgb(0xF0, 0x7F, 0x6A),
                Tool = tool("Download Installers...")
            });

            home.Quick.Add(new QuickAction
            {
                Tool = tool("Check for App Updates"),
                Note = lastCheck.HasValue
                    ? "Last checked " + lastCheck.Value.ToString("MMM d, yyyy") + ". Also runs by itself each month."
                    : "Not checked yet."
            });
            try
            {
                var art = artQueue.Counts();
                home.Quick.Add(new QuickAction
                {
                    Tool = tool("Art Queue..."),
                    Note = string.Format("Not done yet: {0:N0} headers, {1:N0} covers, {2:N0} backgrounds.", art[3] - art[0], art[3] - art[1], art[3] - art[2])
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't count the art for the Home page");
            }

            home.Quick.Add(new QuickAction
            {
                Tool = tool("Export Unfinished Games..."),
                Note = unfinished + (unfinished == 1 ? " game" : " games") + " not finished yet."
            });
            home.Quick.Add(new QuickAction
            {
                Tool = tool("Apply Edits from Claude..."),
                Note = "Preview, then apply what you tick."
            });
            return home;
        }

        private void Run(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit failed");
                Util.Log("ERROR: " + ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? string.Empty).Split('\n').FirstOrDefault());
                PlayniteApi.Dialogs.ShowErrorMessage("Something went wrong:\n" + ex.Message, Title);
            }
        }
    }
}
