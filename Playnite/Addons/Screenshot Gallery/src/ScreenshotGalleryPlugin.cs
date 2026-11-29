using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace ScreenshotGallery
{
    public class ScreenshotGalleryPlugin : GenericPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Guid pluginId = Guid.Parse("ca730337-b1a3-497a-b836-49d27b2c880e");
        private const string MenuName = "Screenshot Gallery";

        private readonly List<WeakReference> viewers = new List<WeakReference>();

        public ScreenshotGalleryPlugin(IPlayniteAPI api) : base(api)
        {
            SettingsVm = new GallerySettingsViewModel(this);
            Service = new ScreenshotService(this);
            Properties = new GenericPluginProperties { HasSettings = true };

            // Theme element: <ContentControl x:Name="ScreenshotGallery_Viewer" />
            AddCustomElementSupport(new AddCustomElementSupportArgs
            {
                SourceName = "ScreenshotGallery",
                ElementList = new List<string> { "Viewer" }
            });

            // Theme bindings: {PluginSettings Plugin=ScreenshotGallery, Path=HasScreenshots}
            AddSettingsSupport(new AddSettingsSupportArgs
            {
                SourceName = "ScreenshotGallery",
                SettingsRoot = "SettingsVm"
            });

            // Forget screenshots of games removed from the library.
            PlayniteApi.Database.Games.ItemCollectionChanged += OnGamesChanged;
        }

        private void OnGamesChanged(object sender, ItemCollectionChangedEventArgs<Game> e)
        {
            if (e.RemovedItems == null || e.RemovedItems.Count == 0)
            {
                return;
            }

            var ids = e.RemovedItems.Select(g => g.Id).ToList();
            Task.Run(() =>
            {
                foreach (var id in ids)
                {
                    Service.ForgetGame(id);
                }
            });
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            // Catch up on games removed while this add-on wasn't running.
            HashSet<Guid> ids;
            try
            {
                ids = new HashSet<Guid>(PlayniteApi.Database.Games.Select(g => g.Id));
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: could not read the library for cleanup");
                return;
            }

            if (ids.Count == 0)
            {
                return; // never wipe everything because the library looked empty
            }

            Task.Run(() =>
            {
                Service.RemoveOldFormatImages();
                Service.CountCacheSize();
                var n = Service.RemoveOrphans(ids);
                if (n > 0)
                {
                    logger.Info("ScreenshotGallery: removed cached screenshots for " + n + " games no longer in the library");
                }
            });
        }

        public override Guid Id
        {
            get { return pluginId; }
        }

        public GallerySettingsViewModel SettingsVm { get; private set; }

        public ScreenshotService Service { get; private set; }

        // ------------------------------------------------------------ Playnite hooks

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return SettingsVm;
        }

        public override UserControl GetSettingsView(bool firstRunView)
        {
            return new GallerySettingsView();
        }

        public override Control GetGameViewControl(GetGameViewControlArgs args)
        {
            if (args.Name != "Viewer")
            {
                return null;
            }

            var viewer = new ViewerControl(this);
            lock (viewers)
            {
                viewers.RemoveAll(w => !w.IsAlive);
                viewers.Add(new WeakReference(viewer));
            }

            return viewer;
        }

        public override void OnGameSelected(OnGameSelectedEventArgs args)
        {
            // Give themes a good guess right away (from the cache) so panels don't flicker.
            var game = args.NewValue != null && args.NewValue.Count == 1 ? args.NewValue[0] : null;
            if (game == null)
            {
                SettingsVm.HasScreenshots = false;
                SettingsVm.ScreenshotCount = 0;
                return;
            }

            try
            {
                var cached = Service.GetCached(game);
                var count = cached == null ? 0 : cached.Shots.Count;
                SettingsVm.ScreenshotCount = count;
                SettingsVm.HasScreenshots = count > 0;
            }
            catch
            {
            }
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            var games = args.Games;
            if (games == null || games.Count == 0)
            {
                yield break;
            }

            yield return new GameMenuItem
            {
                MenuSection = MenuName,
                Description = games.Count == 1 ? "Look up screenshots again" : "Look up screenshots again (" + games.Count + " games)",
                Action = a => RefetchGames(a.Games)
            };

            if (games.Count == 1)
            {
                var game = games[0];
                var ov = Service.GetOverride(game.Id);

                yield return new GameMenuItem { MenuSection = MenuName, Description = "-" };

                yield return new GameMenuItem
                {
                    MenuSection = MenuName,
                    Description = "Set Steam App ID…",
                    Action = a => AskForId(game, "Steam App ID",
                        "Enter the Steam App ID (the number in store.steampowered.com/app/NUMBER).\nLeave empty to go back to automatic.",
                        ov != null && ov.SteamAppId != null ? ov.SteamAppId : KnownIds.SteamAppIdOffline(game, null),
                        (o, v) => o.SteamAppId = v)
                };

                yield return new GameMenuItem
                {
                    MenuSection = MenuName,
                    Description = "Set GOG product ID…",
                    Action = a => AskForId(game, "GOG product ID",
                        "Enter the GOG product ID (a number; gogdb.org shows it).\nLeave empty to go back to automatic.",
                        ov != null && ov.GogId != null ? ov.GogId : KnownIds.GogIdOffline(game, null),
                        (o, v) => o.GogId = v)
                };

                yield return new GameMenuItem
                {
                    MenuSection = MenuName,
                    Description = "Search using a different name…",
                    Action = a => AskForName(game)
                };

                // Wrong game? Block the source(s) the current screenshots came from, for this game only.
                var cached = Service.GetCached(game);
                if (cached != null)
                {
                    foreach (var srcName in cached.Shots.Select(x => x.Source).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList())
                    {
                        var key = ScreenshotService.KeyForSourceName(srcName);
                        if (key == null)
                        {
                            continue;
                        }

                        yield return new GameMenuItem
                        {
                            MenuSection = MenuName,
                            Description = "Wrong game? Stop using " + srcName + " for this game",
                            Action = a =>
                            {
                                Service.UpdateOverride(game.Id, o =>
                                {
                                    if (o.BlockedSources == null)
                                    {
                                        o.BlockedSources = new List<string>();
                                    }

                                    if (!o.BlockedSources.Contains(key))
                                    {
                                        o.BlockedSources.Add(key);
                                    }
                                });
                                Service.ClearGame(game.Id);
                                RefreshViewers(game.Id, true);
                            }
                        };
                    }
                }

                var ignoringYear = ov != null && ov.IgnoreYear;
                yield return new GameMenuItem
                {
                    MenuSection = MenuName,
                    Description = ignoringYear ? "Check the release year again when matching this game" : "Ignore the release year when matching this game",
                    Action = a =>
                    {
                        Service.UpdateOverride(game.Id, o => o.IgnoreYear = !ignoringYear);
                        Service.ClearGame(game.Id);
                        RefreshViewers(game.Id, true);
                    }
                };

                if (ov != null && ov.BlockedSources != null && ov.BlockedSources.Count > 0)
                {
                    yield return new GameMenuItem
                    {
                        MenuSection = MenuName,
                        Description = "Use " + string.Join(", ", ov.BlockedSources.Select(k => ScreenshotService.NameForKey(k))) + " again for this game",
                        Action = a =>
                        {
                            Service.UpdateOverride(game.Id, o => o.BlockedSources = null);
                            Service.ClearGame(game.Id);
                            RefreshViewers(game.Id, true);
                        }
                    };
                }

                if (ov != null && (!string.IsNullOrEmpty(ov.SteamAppId) || !string.IsNullOrEmpty(ov.GogId) || !string.IsNullOrEmpty(ov.SearchName)))
                {
                    yield return new GameMenuItem
                    {
                        MenuSection = MenuName,
                        Description = "Clear manual IDs and name",
                        Action = a =>
                        {
                            Service.UpdateOverride(game.Id, o =>
                            {
                                o.SteamAppId = null;
                                o.GogId = null;
                                o.SearchName = null;
                            });
                            RefreshViewers(game.Id, true);
                        }
                    };
                }

                yield return new GameMenuItem { MenuSection = MenuName, Description = "-" };

                yield return new GameMenuItem
                {
                    MenuSection = MenuName,
                    Description = "Lookup details (why these screenshots?)\u2026",
                    Action = a => ShowLookupDetails(game)
                };

                yield return new GameMenuItem
                {
                    MenuSection = MenuName,
                    Description = "Open downloaded images folder",
                    Action = a => OpenFolder(Path.Combine(Service.ImageDirectory, game.Id.ToString()))
                };
            }

            var anyExcluded = games.Any(g =>
            {
                var o = Service.GetOverride(g.Id);
                return o != null && o.Excluded;
            });

            yield return new GameMenuItem
            {
                MenuSection = MenuName,
                Description = anyExcluded ? "Turn screenshots back on" : "Turn off screenshots for " + (games.Count == 1 ? "this game" : "these games"),
                Action = a =>
                {
                    foreach (var g in a.Games)
                    {
                        Service.UpdateOverride(g.Id, o => o.Excluded = !anyExcluded);
                        if (!anyExcluded)
                        {
                            Service.ClearGame(g.Id);
                        }

                        RefreshViewers(g.Id, false);
                    }
                }
            };

            yield return new GameMenuItem
            {
                MenuSection = MenuName,
                Description = "Delete cached screenshots",
                Action = a =>
                {
                    foreach (var g in a.Games)
                    {
                        Service.ClearGame(g.Id);
                        RefreshViewers(g.Id, false);
                    }
                }
            };
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem
            {
                MenuSection = "@" + MenuName,
                Description = "Look up screenshots for games that don't have any yet",
                Action = a => FetchMissing()
            };

            yield return new MainMenuItem
            {
                MenuSection = "@" + MenuName,
                Description = "Settings…",
                Action = a => OpenSettingsView()
            };
        }

        // ------------------------------------------------------------ used by the viewer

        internal void ReportState(Game game, int count, bool loading)
        {
            Game selected = null;
            try
            {
                var sel = PlayniteApi.MainView.SelectedGames;
                selected = sel == null ? null : sel.FirstOrDefault();
            }
            catch
            {
            }

            if (selected == null || game == null || selected.Id != game.Id)
            {
                return;
            }

            SettingsVm.IsLoading = loading;
            if (!loading)
            {
                SettingsVm.ScreenshotCount = count;
                SettingsVm.HasScreenshots = count > 0;
            }
        }

        internal void OnSettingsSaved()
        {
            Service.ForgetMemory();
            Task.Run(() => Service.CountCacheSize()); // applies a changed disk space limit
            foreach (var v in LiveViewers())
            {
                v.Load(false);
            }
        }

        private void RefreshViewers(Guid gameId, bool force)
        {
            foreach (var v in LiveViewers())
            {
                if (v.CurrentGame != null && v.CurrentGame.Id == gameId)
                {
                    v.Load(force);
                }
            }
        }

        private List<ViewerControl> LiveViewers()
        {
            lock (viewers)
            {
                viewers.RemoveAll(w => !w.IsAlive);
                return viewers.Select(w => w.Target as ViewerControl).Where(v => v != null).ToList();
            }
        }

        // ------------------------------------------------------------ menu actions

        private void RefetchGames(List<Game> games)
        {
            if (games.Count == 1)
            {
                var game = games[0];
                var shown = false;
                foreach (var v in LiveViewers())
                {
                    if (v.CurrentGame != null && v.CurrentGame.Id == game.Id)
                    {
                        v.Load(true);
                        shown = true;
                    }
                }

                if (shown)
                {
                    return;
                }
            }

            RunBatch(games, "Looking up screenshots…");
        }

        private void FetchMissing()
        {
            var games = PlayniteApi.Database.Games
                .Where(g => !g.Hidden)
                .Where(g =>
                {
                    var o = Service.GetOverride(g.Id);
                    if (o != null && o.Excluded)
                    {
                        return false;
                    }

                    var c = Service.GetCached(g);
                    return c == null || (c.Shots.Count == 0 && Service.IsStale(c));
                })
                .OrderBy(g => g.Name)
                .ToList();

            if (games.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("Every game already has screenshots (or was checked recently).", MenuName);
                return;
            }

            if (PlayniteApi.Dialogs.ShowMessage(
                    games.Count + " games have no screenshots yet. Look them up now?\n\nThis can take a while for a big library; you can cancel at any time.",
                    MenuName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            RunBatch(games, "Looking up screenshots…");
        }

        private void RunBatch(List<Game> games, string title)
        {
            var found = 0;
            var options = new GlobalProgressOptions(title, true) { IsIndeterminate = false };
            PlayniteApi.Dialogs.ActivateGlobalProgress(async progress =>
            {
                progress.ProgressMaxValue = games.Count;
                for (var i = 0; i < games.Count; i++)
                {
                    if (progress.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    var g = games[i];
                    progress.Text = title + "\n" + g.Name + "  (" + (i + 1) + " / " + games.Count + ")";
                    try
                    {
                        var entry = await Service.FetchAsync(g, progress.CancelToken);
                        if (entry != null && entry.Shots.Count > 0)
                        {
                            found++;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "ScreenshotGallery: batch lookup failed for " + g.Name);
                    }

                    progress.CurrentProgressValue = i + 1;

                    // Be gentle with the store APIs (Steam rate-limits).
                    if (games.Count > 1)
                    {
                        try
                        {
                            await Task.Delay(350, progress.CancelToken);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                }
            }, options);

            foreach (var g in games)
            {
                RefreshViewers(g.Id, false);
            }

            if (games.Count > 1)
            {
                PlayniteApi.Dialogs.ShowMessage("Found screenshots for " + found + " of " + games.Count + " games.", MenuName);
            }
        }

        private void AskForId(Game game, string what, string prompt, string current, Action<GameOverride, string> apply)
        {
            var res = PlayniteApi.Dialogs.SelectString(prompt, MenuName + " - " + game.Name, current ?? string.Empty);
            if (res == null || !res.Result)
            {
                return;
            }

            var value = (res.SelectedString ?? string.Empty).Trim();
            if (value.Length > 0)
            {
                // Accept a pasted store URL too.
                var fromUrl = Net.FirstMatch(value, @"/app/(\d+)") ?? Net.FirstMatch(value, @"/product/(\d+)");
                if (fromUrl != null)
                {
                    value = fromUrl;
                }

                if (!Net.IsAllDigits(value))
                {
                    PlayniteApi.Dialogs.ShowErrorMessage(what + " should be a number.", MenuName);
                    return;
                }
            }

            Service.UpdateOverride(game.Id, o => apply(o, value.Length == 0 ? null : value));
            Service.ClearGame(game.Id);
            RefreshViewers(game.Id, true);
        }

        private void AskForName(Game game)
        {
            var ov = Service.GetOverride(game.Id);
            var res = PlayniteApi.Dialogs.SelectString(
                "Name to search for on GOG, IGDB, RAWG and the Steam store (and used for {Name} in local folders).\nLeave empty to use the game's own name.",
                MenuName + " - " + game.Name,
                ov != null && !string.IsNullOrEmpty(ov.SearchName) ? ov.SearchName : game.Name);
            if (res == null || !res.Result)
            {
                return;
            }

            var value = (res.SelectedString ?? string.Empty).Trim();
            if (value == game.Name)
            {
                value = string.Empty;
            }

            Service.UpdateOverride(game.Id, o => o.SearchName = value.Length == 0 ? null : value);
            Service.ClearGame(game.Id);
            RefreshViewers(game.Id, true);
        }

        /// <summary>Looks the game up again and shows what every source did.</summary>
        private void ShowLookupDetails(Game game)
        {
            CacheEntry entry = null;
            PlayniteApi.Dialogs.ActivateGlobalProgress(async progress =>
            {
                try
                {
                    entry = await Service.FetchAsync(game, progress.CancelToken);
                }
                catch (OperationCanceledException)
                {
                }
            }, new GlobalProgressOptions("Looking up screenshots for " + game.Name + "\u2026", true));

            var log = Service.GetLastLog(game.Id) ?? new List<string> { "No details (the lookup was cancelled)." };
            var lines = new List<string>();
            lines.Add("Game: " + game.Name);
            var ov = Service.GetOverride(game.Id);
            if (ov != null && !string.IsNullOrEmpty(ov.SearchName))
            {
                lines.Add("Searching as: " + ov.SearchName);
            }

            lines.Add(string.Empty);
            lines.AddRange(log.Select(l => "\u2022 " + l));
            lines.Add(string.Empty);
            if (entry != null && entry.Shots.Count > 0)
            {
                lines.Add("Result: " + entry.Shots.Count + " screenshots from " + entry.Source + ".");
            }
            else if (entry != null && entry.Failed)
            {
                lines.Add("Result: nothing yet - a site couldn't be reached, so it will try again next time.");
            }
            else
            {
                lines.Add("Result: no screenshots. Tips: \"Search using a different name\u2026\" or \"Set Steam App ID\u2026\" in this menu.");
            }

            RefreshViewers(game.Id, false);
            PlayniteApi.Dialogs.ShowMessage(string.Join("\n", lines), MenuName + " - lookup details");
        }

        private void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "ScreenshotGallery: could not open folder");
            }
        }
    }
}
