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
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            owned.SyncInBackground();
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            owned.SyncOnExit();
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            yield return new GameMenuItem
            {
                MenuSection = Title,
                Description = "Export for another Playnite...",
                Action = a => Run(() => games.Export(a.Games))
            };
            yield return new GameMenuItem
            {
                MenuSection = Title,
                Description = "Export for Claude...",
                Action = a => Run(() => claude.ExportSelected(a.Games))
            };
            if (args.Games.Count == 1)
            {
                yield return new GameMenuItem
                {
                    MenuSection = Title,
                    Description = "Set image...",
                    Action = a => Run(() => borders.SetImage(a.Games[0]))
                };
                yield return new GameMenuItem
                {
                    MenuSection = Title,
                    Description = "Copy images to other copies...",
                    Action = a => Run(() => borders.CopyImages(a.Games[0]))
                };
            }

            yield return new GameMenuItem
            {
                MenuSection = Title,
                Description = "Add or fix image borders...",
                Action = a => Run(() => borders.FixCurrent(a.Games))
            };
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            var section = "@" + Title; // a leading @ puts it under the Extensions menu
            yield return new MainMenuItem { MenuSection = section, Description = "Import game(s)...", Action = a => Run(games.Import) };
            yield return new MainMenuItem { MenuSection = section, Description = "Pack theme & settings...", Action = a => Run(pack.Pack) };
            yield return new MainMenuItem { MenuSection = section, Description = "Unpack theme & settings...", Action = a => Run(pack.Unpack) };
            yield return new MainMenuItem { MenuSection = section, Description = "Clean up leftover extension data...", Action = a => Run(pack.CleanUpExtensionData) };
            yield return new MainMenuItem { MenuSection = section, Description = "Restore extension data from a backup...", Action = a => Run(pack.RestoreExtensionData) };
            yield return new MainMenuItem { MenuSection = section, Description = "-" };
            yield return new MainMenuItem { MenuSection = section, Description = "Check release dates and series...", Action = a => Run(check.Show) };
            yield return new MainMenuItem { MenuSection = section, Description = "Export unfinished games for Claude...", Action = a => Run(claude.ExportUnfinished) };
            yield return new MainMenuItem { MenuSection = section, Description = "Apply edits from Claude...", Action = a => Run(claude.Apply) };
            yield return new MainMenuItem { MenuSection = section, Description = "Undo last Claude edits", Action = a => Run(claude.Undo) };
            yield return new MainMenuItem { MenuSection = section, Description = "Choose Claude exchange folder...", Action = a => Run(claude.ChooseFolder) };
            yield return new MainMenuItem { MenuSection = section, Description = "-" };
            yield return new MainMenuItem { MenuSection = section, Description = "Window icon & name...", Action = a => Run(identity.Choose) };
            yield return new MainMenuItem { MenuSection = section, Description = "Image sources setup...", Action = a => Run(sources.Setup) };
            yield return new MainMenuItem { MenuSection = section, Description = "Reset window icon & name", Action = a => Run(identity.Reset) };
            yield return new MainMenuItem { MenuSection = section, Description = "-" };
            yield return new MainMenuItem { MenuSection = section, Description = "Update owned games list now", Action = a => Run(owned.UpdateNow) };
            yield return new MainMenuItem { MenuSection = section, Description = "Owned games upload setup...", Action = a => Run(owned.Setup) };
            yield return new MainMenuItem { MenuSection = section, Description = "Games with no Steam match...", Action = a => Run(owned.ShowUnmatched) };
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
