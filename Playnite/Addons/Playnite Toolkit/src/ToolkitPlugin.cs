using System;
using System.Collections.Generic;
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
            var images = Title + "|Images"; // "|" makes a submenu
            if (args.Games.Count == 1)
            {
                yield return new GameMenuItem
                {
                    MenuSection = images,
                    Description = "Set image...",
                    Action = a => Run(() => borders.SetImage(a.Games[0]))
                };
                yield return new GameMenuItem
                {
                    MenuSection = images,
                    Description = "Copy images to other copies...",
                    Action = a => Run(() => borders.CopyImages(a.Games[0]))
                };
            }

            yield return new GameMenuItem
            {
                MenuSection = images,
                Description = "Get images for selected games...",
                Action = a => Run(() => borders.GetImages(a.Games))
            };
            yield return new GameMenuItem
            {
                MenuSection = images,
                Description = "Add or fix image borders...",
                Action = a => Run(() => borders.FixCurrent(a.Games))
            };
            var export = Title + "|Export";
            var links = Title + "|Check Links";
            yield return new GameMenuItem
            {
                MenuSection = Title + "|Apps",
                Description = "Download installer...",
                Action = a => Run(() => updates.DownloadFor(a.Games))
            };
            yield return new GameMenuItem
            {
                MenuSection = Title + "|Apps",
                Description = "Create artwork...",
                Action = a => Run(() => updates.CreateArt(a.Games))
            };
            yield return new GameMenuItem
            {
                MenuSection = Title + "|Apps",
                Description = "Restore previous artwork",
                Action = a => Run(() => updates.RestoreArt(a.Games))
            };
            yield return new GameMenuItem
            {
                MenuSection = export,
                Description = "Export for Claude...",
                Action = a => Run(() => claude.ExportSelected(a.Games))
            };

            yield return new GameMenuItem
            {
                MenuSection = export,
                Description = "Export for another Playnite...",
                Action = a => Run(() => games.Export(a.Games))
            };

            yield return new GameMenuItem
            {
                MenuSection = links,
                Description = "Check Steam Guides links",
                Action = a => Run(() => guides.CheckSelected(a.Games))
            };

            yield return new GameMenuItem
            {
                MenuSection = links,
                Description = "Add missing Steam Guides links...",
                Action = a => Run(() => guides.AddToSelected(a.Games))
            };
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            var section = "@" + Title; // a leading @ puts it under the Extensions menu
            yield return new MainMenuItem { MenuSection = section, Description = "Open Toolkit...", Action = a => Run(OpenToolkit) };
        }

        private void OpenToolkit()
        {
            const string transfer = "Transfer & cleanup";
            const string edits = "Claude edits";
            const string list = "Owned games";
            const string library = "Library check";
            const string setup = "Setup";
            const string steam = "Steam Guides";
            const string apps = "Apps";
            ToolkitWindow.Show(PlayniteApi, new[]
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
            });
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
