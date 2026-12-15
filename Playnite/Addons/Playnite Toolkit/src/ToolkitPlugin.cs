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
        private readonly ImageSources sources;
        private readonly ConsistencyCheck check;
        private readonly SteamGuides guides;
        private readonly AppAges ages;
        private readonly AppUpdates updates;

        public ToolkitPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            games = new GameTransfer(api);
            pack = new PackTransfer(api);
            identity = new WindowIdentity(api, GetPluginUserDataPath());
            claude = new ClaudeEdits(api, GetPluginUserDataPath());
            owned = new OwnedGamesSync(api, GetPluginUserDataPath());
            sources = new ImageSources(api, GetPluginUserDataPath());
            borders = new MediaBorders(api, GetPluginUserDataPath(), sources);
            check = new ConsistencyCheck(api, claude);
            guides = new SteamGuides(api, GetPluginUserDataPath());
            ages = new AppAges(api, GetPluginUserDataPath());
            updates = new AppUpdates(api, GetPluginUserDataPath(), ages);
            ages.Changed = updates.SyncHeaders;

            AddConvertersSupport(new AddConvertersSupportArgs
            {
                SourceName = "PlayniteToolkit",
                Converters = new List<IValueConverter> { new LinkRowConverter(), new LinkKindConverter(), new LinkGlyphConverter() }
            });
        }

        public override Guid Id
        {
            get { return pluginId; }
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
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
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            owned.SyncInBackground();
            CheckGuidesIfDue();
            UpdateAppAges();
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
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
            var more = Title + "|More images"; // "|" makes a submenu
            var steam = Title + "|Steam Guides";

            if (single)
            {
                yield return Item(Title, "Set image...", () => borders.SetImage(selected[0]));
            }

            if (anyGame)
            {
                yield return Item(Title, "Get images...", () => borders.GetImages(selected));
                if (single)
                {
                    yield return Item(more, "Copy images to other copies...", () => borders.CopyImages(selected[0]));
                }

                yield return Item(more, "Add or fix image borders...", () => borders.FixCurrent(selected));
            }

            if (anyApp)
            {
                yield return Item(Title, "Create artwork...", () => updates.CreateArt(selected));
                yield return Item(Title, "Restore previous artwork", () => updates.RestoreArt(selected));
                yield return Item(Title, "-", null);
                yield return Item(Title, "Check for update", () => updates.CheckSelected(selected));
                yield return Item(Title, "Download installer...", () => updates.DownloadFor(selected));
                if (!anyGame)
                {
                    yield return Item(more, "Get images...", () => borders.GetImages(selected));
                    yield return Item(more, "Add or fix image borders...", () => borders.FixCurrent(selected));
                }
            }

            yield return Item(Title, "-", null);
            yield return Item(Title, "Export for Claude...", () => claude.ExportSelected(selected));
            yield return Item(Title, "Export for another Playnite...", () => games.Export(selected));

            if (anyGame)
            {
                yield return Item(Title, "-", null);
                yield return Item(steam, "Check Steam Guides links", () => guides.CheckSelected(selected));
                yield return Item(steam, "Add missing Steam Guides links...", () => guides.AddToSelected(selected));
            }
        }

        private GameMenuItem Item(string section, string text, Action action)
        {
            var item = new GameMenuItem { MenuSection = section, Description = text };
            if (action != null)
            {
                item.Action = a => Run(action);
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
            const string transfer = "Transfer and backup";
            const string edits = "Claude edits";
            const string list = "Owned games";
            const string library = "Release check";
            const string setup = "Settings";
            const string steam = "Steam Guides";
            const string apps = "Apps";
            var tools = new[]
            {
                new ToolEntry(transfer, "Import game(s)...", "Adds games exported from another Playnite.", games.Import),
                new ToolEntry(transfer, "Pack theme & settings...", "Saves your theme, layout and settings, plus any add-ons and add-on data you tick, to one file for another Playnite.", pack.Pack),
                new ToolEntry(transfer, "Unpack theme & settings...", "Installs a packed file here. Matching items are replaced; the current ones are backed up first.", pack.Unpack),
                new ToolEntry(transfer, "Clean up leftover extension data...", "Finds data folders that no installed add-on uses. The ones you tick go to the Recycle Bin.", pack.CleanUpExtensionData),
                new ToolEntry(transfer, "Restore extension data...", "Puts folders back from a backup made by the cleanup.", pack.RestoreExtensionData),
                new ToolEntry(edits, "Export unfinished games...", "Saves the next games that aren't finished to a file for Claude to work on. Changes nothing.", claude.ExportUnfinished),
                new ToolEntry(edits, "Apply edits from Claude...", "Shows old and new values from Claude's file, then changes only what you leave ticked.", claude.Apply),
                new ToolEntry(edits, "Undo last Claude edits", "Puts back the values from before the last Apply.", claude.Undo),
                new ToolEntry(list, "Update owned games list now", "Uploads your owned games list to GitHub for the SteamGifts script.", owned.UpdateNow),
                new ToolEntry(list, "Games with no Steam match...", "Lists owned games that couldn't be matched to a Steam entry.", owned.ShowUnmatched),
                new ToolEntry(library, "Check release dates and series...", "Reports copies that disagree, possible missing series and missing dates. Changes nothing.", check.Show),
                new ToolEntry(apps, "Check for app updates", "Asks Winget and GitHub for newer versions, then you choose what to apply. Also runs by itself once a month.", updates.CheckNow),
                new ToolEntry(apps, "Review found updates...", "Opens the updates still waiting from the last check.", updates.ReviewPending),
                new ToolEntry(apps, "Download installers...", "Downloads installers for applied or out-of-date Winget apps, keeping one old copy.", updates.DownloadQueued),
                new ToolEntry(apps, "Create app artwork...", "Draws headers, covers and backgrounds from each app's logo. You preview them before anything changes.", updates.CreateArtForApps),
                new ToolEntry(apps, "Open logos folder", "Put a logo here, named after the app, to use it in the artwork.", updates.OpenLogos),
                new ToolEntry(apps, "Manual checks due...", "Lists the apps you check yourself that are due, with their pages and room to type a new version.", updates.ShowManual),
                new ToolEntry(apps, "App update sources...", "Tells the check where to look for each app.", updates.EditSources),
                new ToolEntry(apps, "Update app ages...", "Sets each app's age region and platform status from its release date. After the first time it also does this by itself.", ages.UpdateNow),
                new ToolEntry(steam, "Recheck missing guides", "Looks again at links marked (None) or (No English). This also runs by itself once a quarter.", guides.Recheck),
                new ToolEntry(steam, "Check all guide links", "Names every Steam Guides link by what Steam has. Slow the first time; you can cancel and run it again to carry on.", guides.CheckAll),
                new ToolEntry(steam, "Add missing guide links...", "Finds games with no Steam Guides link and shows what it would add. Nothing changes until you confirm.", guides.AddMissing),
                new ToolEntry(steam, "Turned-down matches...", "Steam titles you marked \"Not this game\". Allow one again if it was a mistake.", guides.ShowRejected),
                new ToolEntry(steam, "Show last report", "What the last check changed and what it couldn't reach.", guides.ShowReport),
                new ToolEntry(setup, "Image sources...", "Keys for SteamGridDB and IGDB, used when getting images. Steam needs none.", sources.Setup),
                new ToolEntry(setup, "Owned games upload...", "The GitHub token and which stores go on the owned games list.", owned.Setup),
                new ToolEntry(setup, "Change export folder for Claude...", "Where game exports for Claude are saved. Pick a folder your Playnite Edits project can reach, outside your GitHub folder.", claude.ChooseFolder),
                new ToolEntry(setup, "Window icon & name...", "Gives this Playnite's window its own icon and name, to tell it apart from another one.", identity.Choose),
                new ToolEntry(setup, "Reset window icon & name", "Goes back to Playnite's own icon and name after a restart.", identity.Reset)
            };

            // Unpack ends with "now exit Playnite", so the window mustn't come back over it
            tools.First(t => t.Name == "Unpack theme & settings...").StayClosed = true;

            var groups = new[] { ToolkitWindow.Home, "LIBRARY", apps, steam, edits, library, list, "MAINTENANCE", transfer, setup };
            ToolkitWindow.Show(PlayniteApi, groups, tools, () => HomePage(tools), Run);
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
                Title = "App updates found",
                Help = "Waiting for you to apply them",
                Button = "Review",
                Color = System.Windows.Media.Color.FromRgb(0x5F, 0xC9, 0x7A),
                Tool = tool("Review found updates...")
            });
            home.Cards.Add(new HomeCard
            {
                Count = manual,
                Title = "Manual checks due",
                Help = "Apps you check yourself",
                Button = "Open list",
                Color = System.Windows.Media.Color.FromRgb(0xE3, 0xC0, 0x3A),
                Tool = tool("Manual checks due...")
            });
            home.Cards.Add(new HomeCard
            {
                Count = installers,
                Title = "Installers to download",
                Help = "Updated apps, or a saved copy older than the release",
                Button = "Download",
                Color = System.Windows.Media.Color.FromRgb(0xF0, 0x7F, 0x6A),
                Tool = tool("Download installers...")
            });

            home.Quick.Add(new QuickAction
            {
                Tool = tool("Check for app updates"),
                Note = lastCheck.HasValue
                    ? "Last checked " + lastCheck.Value.ToString("MMM d, yyyy") + ". Also runs by itself each month."
                    : "Not checked yet."
            });
            home.Quick.Add(new QuickAction
            {
                Tool = tool("Export unfinished games..."),
                Note = unfinished + (unfinished == 1 ? " game" : " games") + " not finished yet."
            });
            home.Quick.Add(new QuickAction
            {
                Tool = tool("Apply edits from Claude..."),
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
                PlayniteApi.Dialogs.ShowErrorMessage("Something went wrong:\n" + ex.Message, Title);
            }
        }
    }
}
