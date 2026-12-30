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
    ///  - mark Steam Guides links that lead to no guides, and recheck them each month
    ///  - keep the age region and platform status of software entries up to date from their release dates
    ///  - check Winget and GitHub for newer versions of software entries
    ///  - draw headers, covers and backgrounds for software entries
    ///  - search window: open web searches for a game on your own list of sites
    ///  - install: ROMs from the NAS, and installers of games no store add-on manages (Playnite's Install button)
    ///  - upload the owned games list to GitHub for the SteamGifts userscript
    ///  - link helpers for themes: {PluginConverter Plugin=PlayniteToolkit, Converter=LinkRowConverter|LinkKindConverter|LinkGlyphConverter|HasPlayActionConverter|IsAppConverter}
    /// </summary>
    public partial class ToolkitPlugin : GenericPlugin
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
        private readonly ToolkitData ownData;
        private readonly string restored; // what came of a restore asked for before this start
        private readonly SearchWindow search;
        private System.Threading.Timer dailyTimer; // looks again for app updates when a new day starts while Playnite stays open

        private void OpenLog()
        {
            var logPath = Util.LogFile;
            if (string.IsNullOrEmpty(logPath) || !System.IO.File.Exists(logPath))
            {
                Dlg.Say(PlayniteApi, "No Log Yet", "It starts filling as you use Toolkit tools.");
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(logPath);
            }
            catch (Exception)
            {
                // no program is set for .log files: Notepad always exists
                System.Diagnostics.Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + logPath + "\"");
            }
        }

        public ToolkitPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            Util.LogFile = System.IO.Path.Combine(GetPluginUserDataPath(), "toolkit.log");
            restored = ToolkitData.FinishRestore(GetPluginUserDataPath(), ToolkitData.Folder(api)); // before anything reads its files
            Util.OnDamaged = name => api.Notifications.Add(new NotificationMessage("toolkit-damaged-" + name,
                "Playnite Toolkit: " + name + " couldn't be read, so it starts empty. Click to restore a backup of it.", NotificationType.Error,
                () => Run(() => ShowPage(PageCleanup))));
            AutoTasks.Init(GetPluginUserDataPath());
            ActivityLog.Init(GetPluginUserDataPath());
            cleanup = new ToolkitCleanup(api, GetPluginUserDataPath());
            ownData = new ToolkitData(api, GetPluginUserDataPath());
            games = new GameTransfer(api);
            pack = new PackTransfer(api);
            identity = new WindowIdentity(api, GetPluginUserDataPath());
            claude = new ClaudeEdits(api, GetPluginUserDataPath());
            owned = new OwnedGamesSync(api, GetPluginUserDataPath());
            owned.Enabled = () => AutoTasks.IsOn(AutoTasks.Owned);
            sources = new ImageSources(api, GetPluginUserDataPath());
            launchBox = new LaunchBoxUpdate(api, GetPluginUserDataPath());
            borders = new MediaBorders(api, GetPluginUserDataPath(), sources);
            check = new ConsistencyCheck(api, claude, GetPluginUserDataPath());
            guides = new SteamGuides(api, GetPluginUserDataPath());
            claude.KeepsGuides = guides.IsKept;
            ages = new AppAges(api, GetPluginUserDataPath());
            updates = new AppUpdates(api, GetPluginUserDataPath(), ages);
            ages.Changed = updates.SyncHeaders;
            borders.HeadersMoved = updates.HeadersMoved;
            updates.OpenGames = () => Run(() =>
            {
                ToolkitWindow.lastPage = PageGames;
                OpenToolkit();
            });
            updates.OpenApps = () => Run(() =>
            {
                ToolkitWindow.lastPage = PageApps;
                AppUpdates.StartFilter = 5;
                OpenToolkit();
            });
            updates.OpenAppsPage = () => Run(() =>
            {
                ToolkitWindow.lastPage = PageApps;
                OpenToolkit();
            });
            artQueue = new ArtQueue(api, borders, updates);
            search = new SearchWindow(api, GetPluginUserDataPath());

            AddConvertersSupport(new AddConvertersSupportArgs
            {
                SourceName = "PlayniteToolkit",
                Converters = new List<IValueConverter> { new LinkRowConverter(), new LinkKindConverter(), new LinkGlyphConverter(), new HasPlayActionConverter(), new IsAppConverter() }
            });

            // buttons a theme can place on the game details page (ContentControl named PlayniteToolkit_SearchButton, ...)
            AddCustomElementSupport(new AddCustomElementSupportArgs
            {
                SourceName = "PlayniteToolkit",
                ElementList = new List<string> { "SearchButton", "SetImageButton", "AppWindowButton" }
            });
        }

        public override Guid Id
        {
            get { return pluginId; }
        }

        public override System.Windows.Controls.Control GetGameViewControl(GetGameViewControlArgs args)
        {
            if (args.Name == "SearchButton")
            {
                return new GameButtonControl("Search", "Search sites for this game", "DetailsViewToolkitSearchButton", game => Run(() =>
                {
                    search.Pending = game;
                    ToolkitWindow.lastPage = PageSearch;
                    OpenToolkit();
                }));
            }

            if (args.Name == "SetImageButton")
            {
                return new GameButtonControl("Set Image", "Set Image", "DetailsViewToolkitImageButton", game => Run(() => borders.SetImage(game)));
            }

            if (args.Name == "AppWindowButton")
            {
                return new GameButtonControl("App Window", "App Window", "DetailsViewEditButton", game => Run(() => updates.OpenApp(game)), AppUpdates.IsApp);
            }

            return null;
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            Util.Log("Playnite started");
            if (restored != null)
            {
                PlayniteApi.Notifications.Add(new NotificationMessage("toolkit-restored", "Playnite Toolkit: " + restored, NotificationType.Info));
            }

            System.Threading.Tasks.Task.Run(() => updates.TrimBackups(null));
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
            try
            {
                guides.MoveDualLanguage();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't move the Dual Language links");
            }

            CheckGuidesIfDue();
            UpdateAppAges();
            CheckAppUpdatesIfDue();
            CheckExpiry();
            dailyTimer = new System.Threading.Timer(state => { CheckAppUpdatesIfDue(); CheckExpiry(); }, null, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(30));
            try
            {
                updates.WatchInstalled();
                updates.WatchInstalledCategory();
                updates.TidyRomActions();
                CheckInstalledIfOn();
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
            CheckInstalledIfOn();
            CheckGuidesIfDue();
            UpdateAppAges();
        }

        private void CheckInstalledIfOn()
        {
            if (!AutoTasks.IsOn(AutoTasks.Installed))
            {
                return;
            }

            try
            {
                updates.CheckInstalledInBackground();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't start the installed check");
            }
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            Util.Log("Playnite closing");
            if (dailyTimer != null)
            {
                dailyTimer.Dispose();
                dailyTimer = null;
            }

            guides.Stop();
            owned.SyncOnExit();
        }

        private void CheckAppUpdatesIfDue()
        {
            if (!AutoTasks.IsOn(AutoTasks.AppUpdates))
            {
                return;
            }

            try
            {
                updates.RunIfDue();
                updates.UpdateIdleApps();
                updates.RemindIfDue();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't start the app update check");
            }
        }

        private void CheckExpiry()
        {
            try
            {
                ownData.RunIfDue();
                cleanup.RunIfDue();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit: couldn't start the backup expiry");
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
            if (!AutoTasks.IsOn(AutoTasks.Guides))
            {
                return;
            }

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

        /// <summary>Playnite's Install button, for entries no store add-on manages.</summary>
        public override IEnumerable<InstallController> GetInstallActions(GetInstallActionsArgs args)
        {
            if (args.Game.PluginId == Guid.Empty)
            {
                yield return new ToolkitInstall(args.Game, updates);
            }
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            // Same order every time. Items that don't apply to the selection are left out, not moved.
            var selected = args.Games;
            var anyApp = selected.Any(AppUpdates.IsApp);
            var anyGame = selected.Any(g => !AppUpdates.IsApp(g));
            var single = selected.Count == 1;
            var images = Title + "|Images"; // "|" makes a submenu
            var install = Title + "|Install";
            var appTools = Title + "|App Tools";
            var steam = Title + "|Steam Guides";
            var transfer = Title + "|Transfer";

            // straight in the right-click menu, as Playnite itself shows them for store games
            if (selected.Any(updates.CanInstallRom))
            {
                yield return Item(null, "Install", () => updates.InstallRoms(selected.Where(updates.CanInstallRom).ToList()));
            }

            if (selected.Any(updates.CanUninstallRom))
            {
                yield return Item(null, "Uninstall...", () => updates.UninstallRoms(selected.Where(updates.CanUninstallRom).ToList()));
            }

            if (single)
            {
                yield return Item(Title, "Set Image...", () => borders.SetImage(selected[0]));
            }

            if (anyGame)
            {
                yield return Item(Title, "Get Images...", () => borders.GetImages(selected));
                yield return Item(Title, "Image Queue...", () => artQueue.Show(selected[0]));
            }

            if (single)
            {
                yield return Item(Title, "Search...", () =>
                {
                    search.Pending = selected[0];
                    ToolkitWindow.lastPage = PageSearch;
                    OpenToolkit();
                });
                yield return Item(Title, "Add Play Time...", () => PlayTime.Show(PlayniteApi, selected[0]));
            }

            yield return Item(Title, "Export for Claude...", () => claude.ExportSelected(selected));
            yield return Item(Title, "-", null);

            if (anyGame)
            {
                yield return Item(images, "Mark Images Done", () => artQueue.MarkDone(selected));
                yield return Item(images, "Mark Images Not Done", () => artQueue.MarkNotDone(selected));
                if (single)
                {
                    yield return Item(images, "Copy Images to Other Copies...", () => borders.CopyImages(selected[0]));
                }
            }

            yield return Item(images, "Add or Fix Image Borders...", () => borders.FixCurrent(selected));

            yield return Item(install, "Set Installed File...", () => updates.SetInstalledFiles(selected.ToList()));
            yield return Item(install, "Check Installed Apps and Games", () => updates.CheckInstalledNow());

            if (anyApp)
            {
                // the everyday ones; the rest is in the app's window and behind More on the Apps page
                if (single)
                {
                    yield return Item(appTools, "Open App Window...", () => updates.OpenApp(selected[0]));
                    yield return Item(appTools, "-", null);
                }

                if (selected.Any(AppUpdates.IsPortable))
                {
                    yield return Item(appTools, "Update", () => updates.UpdateApps(selected));
                }

                yield return Item(appTools, "Check for Updates", () => updates.CheckSelected(selected));
                yield return Item(appTools, "Create App Images...", () => updates.CreateArt(selected));
                yield return Item(appTools, updates.IgnoreLabel(selected.Where(AppUpdates.IsApp).ToList()), () => updates.ToggleIgnored(selected.ToList()));
            }

            if (anyGame)
            {
                yield return Item(steam, "Check Steam Guides Links", () => guides.CheckSelected(selected));
                yield return Item(steam, "Add Missing Steam Guides Links...", () => guides.AddToSelected(selected));
                if (selected.Any(SteamGuides.CanKeep))
                {
                    var keptAlready = guides.AllKept(selected);
                    yield return Item(steam, keptAlready ? "Stop Keeping as Steam Guides" : "Keep as Steam Guides",
                        () => guides.SetKept(selected, !keptAlready));
                }
            }

            yield return Item(transfer, "Export for Another Playnite...", () => games.Export(selected));

            yield return Item(Title, "-", null);
            yield return Item(Title, "Open Toolkit...", () => OpenToolkit());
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

        private const string PageImages = "Images";
        private const string PageSearch = "Search";
        private const string PageGames = "Games";
        private const string PageApps = "Apps";
        private const string PageMetadata = "Metadata";
        private const string PageTransfer = "Transfer";
        private const string PageOwned = "Owned Games";
        private const string PageCleanup = "Cleanup";
        private const string PageSettings = "Settings";

        private void OpenToolkit()
        {
            const string edits = "Claude Edits";
            const string steam = "Steam Guides";
            const string dates = "Release Dates and Series";
            var tools = new[]
            {
                new ToolEntry(PageTransfer, "Import Game(s)...", "Adds games exported from another Playnite.", games.Import),
                new ToolEntry(PageTransfer, "Pack Theme & Settings...", "Saves your theme, layout and settings, plus any add-ons and add-on data you tick, to one file for another Playnite.", pack.Pack),
                new ToolEntry(PageTransfer, "Unpack Theme & Settings...", "Installs a packed file here. Matching items are replaced; the current ones are backed up first.", pack.Unpack),
                new ToolEntry(PageCleanup, "Clean Up Leftover Extension Data...", "Finds data folders that no installed add-on uses. The ones you tick go to the Recycle Bin.", pack.CleanUpExtensionData),
                new ToolEntry(PageCleanup, "Clean Up Toolkit Backups...", "Removes backups older than you keep them. You see the sizes first, and they go to the Recycle Bin.", cleanup.CleanNow),
                new ToolEntry(PageCleanup, "Open Cleanup Page", "Every backup the Toolkit keeps, with its size and how long it is kept.", () => ShowPage(PageCleanup)),
                new ToolEntry(PageOwned, "Open Owned Games Page", "Upload status, the last change and games with no Steam match.", () => ShowPage(PageOwned)),
                new ToolEntry(PageCleanup, "Restore Extension Data...", "Puts folders back from a backup made by the cleanup.", pack.RestoreExtensionData),
                new ToolEntry(PageCleanup, "Restore Toolkit Data...", "Puts the Toolkit's own settings, lists and marks back from a daily backup.", ownData.Restore),
                new ToolEntry(PageImages, "Image Queue...", "Games whose header, cover or background isn't marked done yet, with a report of how far along you are. Set, build or approve images in one window.", artQueue.Show),
                new ToolEntry(PageMetadata, "Export Unfinished Games...", "Saves the next games that aren't finished to a file for Claude to work on. Changes nothing.", claude.ExportUnfinished).In(edits),
                new ToolEntry(PageMetadata, "Apply Edits from Claude...", "Shows old and new values from Claude's file, then changes only what you leave ticked.", claude.Apply).In(edits),
                new ToolEntry(PageMetadata, "Edit Dropped Links", "The auto-generated links left out of exports.", claude.EditDroppedLinks).In(edits),
                new ToolEntry(PageMetadata, "Undo Last Claude Edits", "Puts back the values from before the last Apply.", claude.Undo).In(edits),
                new ToolEntry(PageMetadata, "Recheck Missing Guides", "Looks again at links marked (None) or (No English). This also runs by itself once a month.", guides.Recheck).In(steam),
                new ToolEntry(PageMetadata, "Check All Guide Links", "Names every Steam Guides link by what Steam has. Slow the first time; you can cancel and run it again to carry on.", guides.CheckAll).In(steam),
                new ToolEntry(PageMetadata, "Add Missing Guide Links...", "Finds games with no Steam Guides link and shows what it would add. Nothing changes until you confirm.", guides.AddMissing).In(steam),
                new ToolEntry(PageMetadata, "Turned-Down Matches...", "Steam titles you marked \"Not This Game\". Allow one again if it was a mistake.", guides.ShowRejected).In(steam),
                new ToolEntry(PageMetadata, "Kept Games...", "Games whose Steam Guides link checks leave as it is.", guides.ShowKept).In(steam),
                new ToolEntry(PageMetadata, "Show Last Report", "What the last check changed and what it couldn't reach.", guides.ShowReport).In(steam),
                new ToolEntry(PageMetadata, "Check Release Dates and Series...", "Reports copies that disagree, possible missing series and missing dates. Changes nothing.", check.Show).In(dates),
                new ToolEntry(PageOwned, "Update Owned Games List Now", "Uploads your owned games list to GitHub for the SteamGifts script.", owned.UpdateNow),
                new ToolEntry(PageOwned, "Games with No Steam Match...", "Lists owned games that couldn't be matched to a Steam entry.", owned.ShowUnmatched),
                new ToolEntry(PageOwned, "Owned Games Upload...", "The GitHub token and which stores go on the owned games list.", owned.Setup),
                new ToolEntry(PageGames, "Check Installed Games", "Marks games installed or not installed by Steam's records, their installed file or their install folder.", updates.CheckInstalledNow),
                new ToolEntry(PageGames, "Games Needing Attention...", "Opens the Games page on the games with a missing folder, nothing to check, or a wrong installed mark.", () =>
                {
                    AppUpdates.GamesStartFilter = 1;
                    updates.OpenGames();
                }),
                new ToolEntry(PageGames, "Find Moved Games...", "Looks for games whose folder is gone and finds where they went. You choose which to fix.", updates.FindMovedGames),
                new ToolEntry(PageGames, "Calculate Install Sizes...", "Fills the Size column for installed games, from Playnite's own number or by adding up the install folder.", updates.CalculateAllSizes),
                new ToolEntry(PageApps, "Check for App Updates", "Looks for newer versions of every app, then you choose what to install. Also runs once a day by itself.", updates.CheckNow),
                new ToolEntry(PageApps, "Show Updates...", "The updates waiting from the last check, on the Apps page.", updates.ReviewPending),
                new ToolEntry(PageApps, "Download Installers...", "Downloads installers for applied or out-of-date Winget apps, keeping one old copy.", updates.DownloadQueued),
                new ToolEntry(PageApps, "Create App Images...", "Draws headers, covers and backgrounds from each app's logo. You preview them before anything changes.", updates.CreateArtForApps),
                new ToolEntry(PageApps, "Open Logos Folder", "Put a logo here, named after the app, to use it in the images.", updates.OpenLogos),
                new ToolEntry(PageApps, "Manual Checks...", "Apps you check yourself that are due, with their pages and room to type a new version.", updates.ShowManual),
                new ToolEntry(PageApps, "Sources...", "Where every app is checked, in one list. Also finds missing ones.", updates.EditSources),
                new ToolEntry(PageApps, "Update App Ages...", "Sets each app's age region and platform status from its release date. After the first time it also does this by itself.", ages.UpdateNow),
                new ToolEntry(ActivityPage.Name, "Open Recent Activity", "What the Toolkit changed and when, with Undo where there is a backup.", () => ShowPage(ActivityPage.Name)),
                new ToolEntry(PageSettings, "Image Sources...", "Keys for SteamGridDB, IGDB and RAWG, used when getting images. Steam, GOG and LaunchBox need none.", sources.Setup),
                new ToolEntry(PageSettings, "LaunchBox Database...", "Downloads LaunchBox's picture database for the Toolkit, now or once a month.", launchBox.Setup),
                new ToolEntry(PageSettings, "Change Export Folder for Claude...", "Where game exports for Claude are saved. Pick a folder your Playnite Edits project can reach, outside your GitHub folder.", claude.ChooseFolder),
                new ToolEntry(PageSettings, "Window Icon & Name...", "Gives this Playnite's window its own icon and name, to tell it apart from another one.", identity.Choose),
                new ToolEntry(PageSettings, "Reset Window Icon & Name", "Goes back to Playnite's own icon and name after a restart.", identity.Reset),
                new ToolEntry(PageAbout, "Open About", "Versions and authors of the theme, the Toolkit and Playnite, help when something goes wrong, and credits.", () => ShowPage(PageAbout)),
                new ToolEntry(PageAbout, "Open Toolkit Log", "Opens toolkit.log, the Toolkit's recent actions and errors, in your default text program.", OpenLog)
            };

            // Unpack ends with "now exit Playnite", so the window mustn't come back over it
            var unpackTool = tools.First(t => t.Name == "Unpack Theme & Settings...");
            unpackTool.StayClosed = true;
            unpackTool.StayClosedIf = () => pack.UnpackStarted; // a cancelled Unpack leaves the window open

            var pages = new[]
            {
                PageDef.Page(ToolkitWindow.Home, "\uE8A9"),
                PageDef.Head("LIBRARY"),
                PageDef.Page(PageImages, "\uE91B"),
                PageDef.Page(PageSearch, "\uE721"),
                PageDef.Head("ENTRIES"),
                PageDef.Page(PageGames, "\uE7FC"),
                PageDef.Page(PageApps, "\uE71D"),
                PageDef.Head("METADATA"),
                PageDef.Page(PageMetadata, "\uE70F"),
                PageDef.Head("SYNC AND BACKUP"),
                PageDef.Page(PageTransfer, "\uE8AB"),
                PageDef.Page(PageOwned, "\uE898"),
                PageDef.Page(PageCleanup, "\uE74D"),
                PageDef.Head("TOOLKIT"),
                PageDef.Page(ActivityPage.Name, "\uE81C"),
                PageDef.Page(PageSettings, "\uE713"),
                PageDef.Page(PageAbout, "\uE946")
            };
            ToolkitWindow.SizeFile = System.IO.Path.Combine(GetPluginUserDataPath(), "window-size.txt");
            ToolkitWindow.Show(PlayniteApi, pages, tools, () => HomePage(tools), Run,
                new Dictionary<string, Func<Action<ToolEntry>, System.Windows.UIElement>>
                {
                    { PageGames, updates.GamesView },
                    { PageMetadata, p => MetadataPage.View(p, tools, claude, guides) },
                    { PageTransfer, p => TransferPage.View(p, tools.First(t => t.Name == "Import Game(s)..."), tools.First(t => t.Name == "Pack Theme & Settings..."), tools.First(t => t.Name == "Unpack Theme & Settings...")) },
                    { PageApps, updates.AppsView },
                    { PageCleanup, p => cleanup.View(p, tools.First(t => t.Name == "Clean Up Toolkit Backups..."), tools.First(t => t.Name == "Clean Up Leftover Extension Data..."), tools.First(t => t.Name == "Restore Extension Data..."), tools.First(t => t.Name == "Restore Toolkit Data..."), borders) },
                    { PageOwned, p => owned.View(p, tools.First(t => t.Name == "Update Owned Games List Now"), tools.First(t => t.Name == "Owned Games Upload...")) },
                    { PageImages, p => artQueue.ArtView(p, tools.First(t => t.Name == "Image Queue..."),
                        new[] { tools.First(t => t.Name == "Image Sources..."), tools.First(t => t.Name == "LaunchBox Database...") }) },
                    { PageSearch, p => search.Page() },
                    { ActivityPage.Name, new ActivityPage(PlayniteApi, updates, claude, () => ShowPage(PageOwned), guides.ShowReport).View },
                    { PageSettings, p => SettingsView(p, tools) },
                    { PageAbout, p => AboutView(p, tools) }
                });
        }

        private void ShowPage(string page)
        {
            ToolkitWindow.lastPage = page;
            OpenToolkit(); // while the window is open this only switches the page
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
                Dlg.Say(PlayniteApi, "Something Went Wrong", ex.Message);
            }
        }
    }
}
