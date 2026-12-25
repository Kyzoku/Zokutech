using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Export games to a .pnexport file and import them into another Playnite (same format as Playnite Transfer).</summary>
    internal class GameTransfer
    {
        private const string FormatName = "PlayniteGameTransfer";
        private const int FormatVersion = 1;
        private static readonly ILogger logger = LogManager.GetLogger();

        private readonly IPlayniteAPI api;

        public GameTransfer(IPlayniteAPI api)
        {
            this.api = api;
        }

        private string Title
        {
            get { return ToolkitPlugin.Title; }
        }

        private class ExportOptions
        {
            public bool Manual;
            public bool Activity;
            public bool Completion;
            public bool FavHidden;
            public bool UserScore;
            public bool Notes;
            public bool Categories;
        }

        private const string ExportXaml = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
            Margin=""18"" MinWidth=""500"">
    <TextBlock Foreground=""{DynamicResource TextBrush}"" x:Name=""txtHeader"" FontSize=""17"" FontWeight=""SemiBold""/>
    <TextBlock Foreground=""@MUTED@"" FontSize=""12"" Margin=""0,4,0,14"" Text=""Saves them to a file you can import in another Playnite.""/>

    <Border x:Name=""pnlLink"" Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" CornerRadius=""10"" Padding=""14,12"" Margin=""0,0,0,14"">
        <StackPanel>
            <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Store-Linked Games"" FontWeight=""SemiBold"" Margin=""0,0,0,8""/>
            <RadioButton x:Name=""rbStore"" GroupName=""link"" IsChecked=""True"" Margin=""0,3"" Content=""Keep Store Link""/>
            <TextBlock Foreground=""@MUTED@"" FontSize=""12"" Margin=""24,0,0,8"" Text=""Stays under that store's library on the other PC.""/>
            <RadioButton x:Name=""rbManual"" GroupName=""link"" Margin=""0,3"" Content=""Convert to Manual Game""/>
            <TextBlock Foreground=""@MUTED@"" FontSize=""12"" Margin=""24,0,0,0"" TextWrapping=""Wrap"" MaxWidth=""440""
                       Text=""Becomes a plain Playnite game. It needs its own Play action to launch.""/>
        </StackPanel>
    </Border>

    <Border Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" CornerRadius=""10"" Padding=""14,12"">
        <StackPanel>
            <DockPanel Margin=""0,0,0,8"" LastChildFill=""False"">
                <TextBlock Foreground=""{DynamicResource TextBrush}"" Text=""Your Personal Data"" FontWeight=""SemiBold"" VerticalAlignment=""Center""/>
                <Button x:Name=""btnNone"" DockPanel.Dock=""Right"" Content=""Deselect All"" Padding=""10,3"" FontSize=""12"" Margin=""6,0,0,0""/>
                <Button x:Name=""btnAll"" DockPanel.Dock=""Right"" Content=""Select All"" Padding=""10,3"" FontSize=""12""/>
            </DockPanel>
            <CheckBox x:Name=""chkActivity""   Margin=""0,4"" Content=""Playtime, play count and last played""/>
            <CheckBox x:Name=""chkCompletion"" Margin=""0,4"" Content=""Completion status""/>
            <CheckBox x:Name=""chkFavHidden""  Margin=""0,4"" Content=""Favorite and hidden flags""/>
            <CheckBox x:Name=""chkUserScore""  Margin=""0,4"" Content=""User score""/>
            <CheckBox x:Name=""chkNotes""      Margin=""0,4"" Content=""Notes""/>
            <CheckBox x:Name=""chkCategories"" Margin=""0,4"" Content=""Categories""/>
        </StackPanel>
    </Border>

    <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,18,0,0"">
        <Button Content=""Cancel"" IsCancel=""True"" Padding=""16,6"" Margin=""0,0,8,0""/>
        <Button x:Name=""btnOk"" Content=""Export..."" IsDefault=""True"" Padding=""16,6""/>
    </StackPanel>
</StackPanel>";

        // ------------------------------------------------------------ export

        public void Export(List<Game> games)
        {
            if (games == null || games.Count == 0)
            {
                return;
            }

            var anyStore = games.Any(g => g.PluginId != Guid.Empty);
            var content = Util.ShowXamlDialog(api, "Export for Another Playnite", ExportXaml, c =>
            {
                ((System.Windows.Controls.TextBlock)c.FindName("txtHeader")).Text = games.Count == 1 ? "Export 1 Game" : "Export " + games.Count + " Games";
                if (!anyStore)
                {
                    ((FrameworkElement)c.FindName("pnlLink")).Visibility = Visibility.Collapsed;
                }

                var boxes = new[] { "chkActivity", "chkCompletion", "chkFavHidden", "chkUserScore", "chkNotes", "chkCategories" }
                    .Select(n => (System.Windows.Controls.CheckBox)c.FindName(n)).ToList();
                ((System.Windows.Controls.Button)c.FindName("btnAll")).Click += delegate { boxes.ForEach(b => b.IsChecked = true); };
                ((System.Windows.Controls.Button)c.FindName("btnNone")).Click += delegate { boxes.ForEach(b => b.IsChecked = false); };
            }, true);
            if (content == null)
            {
                return;
            }

            var opt = new ExportOptions
            {
                Manual = Util.IsChecked(content, "rbManual"),
                Activity = Util.IsChecked(content, "chkActivity"),
                Completion = Util.IsChecked(content, "chkCompletion"),
                FavHidden = Util.IsChecked(content, "chkFavHidden"),
                UserScore = Util.IsChecked(content, "chkUserScore"),
                Notes = Util.IsChecked(content, "chkNotes"),
                Categories = Util.IsChecked(content, "chkCategories")
            };

            var folder = api.Dialogs.SelectFolder();
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            var baseName = games.Count == 1 ? Util.SafeFileName(games[0].Name) : games.Count + " games";
            var target = Util.FreePath(folder, baseName, ".pnexport");
            var temp = Util.NewTempDir();
            var noPlayAction = new List<string>();
            try
            {
                Exception error = null;
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    try
                    {
                        ExportCore(games, opt, temp, target, noPlayAction, progress);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                }, new GlobalProgressOptions("Exporting\u2026", false));
                if (error != null)
                {
                    throw error;
                }

                var msg = "Exported " + games.Count + " game(s) to:\n" + target;
                if (noPlayAction.Count > 0)
                {
                    msg += "\n\nThese were converted to manual but have no Play action of their own, so they won't launch until you add one on the other PC:\n - " +
                           string.Join("\n - ", noPlayAction);
                }

                if (noPlayAction.Count > 0)
                {
                    Dlg.Ask(api, "Export Finished", msg, "OK");
                }
                else
                {
                    Toast.Show(api, msg, Path.GetDirectoryName(target));
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Playnite Toolkit export failed");
                Dlg.Ask(api, "Export Failed", ex.Message, "OK");
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        private void ExportCore(List<Game> games, ExportOptions opt, string temp, string target, List<string> noPlayAction, GlobalProgressActionArgs progress)
        {
                progress.IsIndeterminate = false;
                progress.ProgressMaxValue = games.Count + 1;
                var gameIds = new JArray();
                foreach (var game in games)
                {
                    progress.Text = "Exporting " + game.Name;
                    progress.CurrentProgressValue++;
                    var gameDir = Path.Combine(temp, "games", game.Id.ToString());
                    Directory.CreateDirectory(gameDir);

                    // Work on a copy so nothing changes in your own library.
                    var copy = Serialization.FromJson<Game>(Serialization.ToJson(game, true));

                    if (!opt.Activity)
                    {
                        copy.Playtime = 0;
                        copy.PlayCount = 0;
                        copy.LastActivity = null;
                    }

                    if (!opt.Completion)
                    {
                        copy.CompletionStatusId = Guid.Empty;
                    }

                    if (!opt.FavHidden)
                    {
                        copy.Favorite = false;
                        copy.Hidden = false;
                    }

                    if (!opt.UserScore)
                    {
                        copy.UserScore = null;
                    }

                    if (!opt.Notes)
                    {
                        copy.Notes = null;
                    }

                    if (!opt.Categories)
                    {
                        copy.CategoryIds = null;
                    }

                    if (opt.Manual && game.PluginId != Guid.Empty)
                    {
                        copy.PluginId = Guid.Empty;
                        var hasPlay = game.GameActions != null && game.GameActions.Any(a => a != null && a.IsPlayAction);
                        if (!hasPlay)
                        {
                            noPlayAction.Add(game.Name);
                        }
                    }

                    var media = new JObject();
                    media["Icon"] = MediaOut(game.Icon, gameDir, "icon");
                    media["CoverImage"] = MediaOut(game.CoverImage, gameDir, "cover");
                    media["BackgroundImage"] = MediaOut(game.BackgroundImage, gameDir, "background");
                    copy.Icon = null;
                    copy.CoverImage = null;
                    copy.BackgroundImage = null;

                    var platforms = new JArray();
                    if (game.Platforms != null)
                    {
                        foreach (var p in game.Platforms)
                        {
                            var po = new JObject();
                            po["Name"] = p.Name;
                            po["SpecificationId"] = p.SpecificationId;
                            platforms.Add(po);
                        }
                    }

                    var refs = new JObject();
                    refs["Genres"] = NamesOf(game.Genres);
                    refs["Developers"] = NamesOf(game.Developers);
                    refs["Publishers"] = NamesOf(game.Publishers);
                    refs["Tags"] = NamesOf(game.Tags);
                    refs["Features"] = NamesOf(game.Features);
                    refs["Series"] = NamesOf(game.Series);
                    refs["AgeRatings"] = NamesOf(game.AgeRatings);
                    refs["Regions"] = NamesOf(game.Regions);
                    refs["Platforms"] = platforms;
                    refs["Source"] = game.Source != null ? game.Source.Name : null;
                    refs["Categories"] = opt.Categories ? NamesOf(game.Categories) : new JArray();
                    refs["CompletionStatus"] = opt.Completion && game.CompletionStatus != null ? game.CompletionStatus.Name : null;
                    refs["Media"] = media;

                    Util.WriteText(Path.Combine(gameDir, "game.json"), Serialization.ToJson(copy, true));
                    Util.WriteText(Path.Combine(gameDir, "refs.json"), refs.ToString(Formatting.Indented));
                    gameIds.Add(game.Id.ToString());
                }

                var included = new JObject();
                included["Activity"] = opt.Activity;
                included["Completion"] = opt.Completion;
                included["FavHidden"] = opt.FavHidden;
                included["UserScore"] = opt.UserScore;
                included["Notes"] = opt.Notes;
                included["Categories"] = opt.Categories;

                var manifest = new JObject();
                manifest["Format"] = FormatName;
                manifest["Version"] = FormatVersion;
                manifest["Exported"] = DateTime.Now.ToString("s");
                manifest["LinkMode"] = opt.Manual ? "Manual" : "Store";
                manifest["Included"] = included;
                manifest["Games"] = gameIds;
                Util.WriteText(Path.Combine(temp, "manifest.json"), manifest.ToString(Formatting.Indented));

                progress.Text = "Compressing\u2026";
                ZipFile.CreateFromDirectory(temp, target);
        }

        private static JArray NamesOf<T>(IEnumerable<T> items) where T : DatabaseObject
        {
            var arr = new JArray();
            if (items != null)
            {
                foreach (var i in items)
                {
                    if (i != null)
                    {
                        arr.Add(i.Name);
                    }
                }
            }

            return arr;
        }

        /// <summary>Copies a media file into the export folder. Returns the stored name, a URL, or null.</summary>
        private string MediaOut(string value, string destDir, string baseName)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            if (Util.IsUrl(value))
            {
                return value;
            }

            var full = Path.IsPathRooted(value) ? value : api.Database.GetFullFilePath(value);
            if (string.IsNullOrEmpty(full) || !File.Exists(full))
            {
                return null;
            }

            var name = baseName + Path.GetExtension(full);
            File.Copy(full, Path.Combine(destDir, name), true);
            return name;
        }

        // ------------------------------------------------------------ import

        public void Import()
        {
            var files = api.Dialogs.SelectFiles("Playnite game export|*.pnexport");
            if (files == null || files.Count == 0)
            {
                return;
            }

            int added = 0, updated = 0, skipped = 0;
            var problems = new List<string>();
            var lastId = Guid.Empty;
            var stop = false;

            foreach (var file in files)
            {
                if (stop)
                {
                    break;
                }

                var temp = Util.NewTempDir();
                try
                {
                    ZipFile.ExtractToDirectory(file, temp);
                    var manifestPath = Path.Combine(temp, "manifest.json");
                    if (!File.Exists(manifestPath))
                    {
                        throw new InvalidDataException("Not a Playnite Toolkit / Playnite Transfer game export (manifest.json missing).");
                    }

                    var manifest = JToken.Parse(Util.ReadText(manifestPath));
                    if (Util.Str(manifest, "Format") != FormatName)
                    {
                        throw new InvalidDataException("Not a Playnite Toolkit / Playnite Transfer game export.");
                    }

                    var inc = manifest["Included"];
                    foreach (var gid in Util.Names(manifest["Games"]))
                    {
                        var gameDir = Path.Combine(temp, "games", gid);
                        try
                        {
                            var result = ImportOne(gameDir, inc, ref stop);
                            if (stop)
                            {
                                break;
                            }

                            if (result == null)
                            {
                                skipped++;
                                continue;
                            }

                            if (result.Item2)
                            {
                                updated++;
                            }
                            else
                            {
                                added++;
                            }

                            lastId = result.Item1.Id;
                            if (result.Item1.PluginId != Guid.Empty &&
                                !api.Addons.Plugins.Any(p => p.Id == result.Item1.PluginId))
                            {
                                problems.Add(result.Item1.Name + ": its store library extension isn't installed here");
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.Error(ex, "Playnite Toolkit import failed for " + gid + " in " + file);
                            problems.Add(gid + " (" + Path.GetFileName(file) + "): " + ex.Message);
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit import failed for " + file);
                    problems.Add(Path.GetFileName(file) + ": " + ex.Message);
                }
                finally
                {
                    Util.DeleteDir(temp);
                }
            }

            if (lastId != Guid.Empty)
            {
                try
                {
                    api.MainView.SelectGame(lastId);
                }
                catch
                {
                }
            }

            var msg = "Added: " + added + "\nReplaced: " + updated + "\nSkipped: " + skipped;
            if (problems.Count > 0)
            {
                msg += "\n\nProblems:\n - " + string.Join("\n - ", problems);
            }

            if (problems.Count > 0)
            {
                Dlg.Ask(api, "Import Finished", msg, "OK");
            }
            else
            {
                Toast.Show(api, msg);
            }
        }

        /// <summary>Imports one game. Returns (game, wasReplaced), or null if skipped.</summary>
        private Tuple<Game, bool> ImportOne(string gameDir, JToken inc, ref bool stop)
        {
            var g = Serialization.FromJson<Game>(Util.ReadText(Path.Combine(gameDir, "game.json")));
            var refs = JToken.Parse(Util.ReadText(Path.Combine(gameDir, "refs.json")));
            var db = api.Database;

            var existing = db.Games.Get(g.Id);
            if (existing != null)
            {
                var answer = Dlg.Ask(api, "Replace This Game?",
                    "'" + existing.Name + "' is already in this library.\n\nReplace it with the imported version, skip it, or stop importing?",
                    "Stop Importing", "Skip", "Replace");
                if (answer == 0 || answer < 0)
                {
                    stop = true;
                    return null;
                }

                if (answer != 2)
                {
                    return null;
                }
            }

            // Re-link metadata by name to this library's own items.
            g.GenreIds = Resolve(db.Genres, Util.Names(refs["Genres"]));
            g.DeveloperIds = Resolve(db.Companies, Util.Names(refs["Developers"]));
            g.PublisherIds = Resolve(db.Companies, Util.Names(refs["Publishers"]));
            g.TagIds = Resolve(db.Tags, Util.Names(refs["Tags"]));
            g.FeatureIds = Resolve(db.Features, Util.Names(refs["Features"]));
            g.SeriesIds = Resolve(db.Series, Util.Names(refs["Series"]));
            g.AgeRatingIds = Resolve(db.AgeRatings, Util.Names(refs["AgeRatings"]));
            g.RegionIds = Resolve(db.Regions, Util.Names(refs["Regions"]));
            g.PlatformIds = ResolvePlatforms(Util.Items(refs["Platforms"]));
            g.SourceId = SingleId(db.Sources, Util.Str(refs, "Source"));
            g.CategoryIds = Resolve(db.Categories, Util.Names(refs["Categories"]));
            g.CompletionStatusId = SingleId(db.CompletionStatuses, Util.Str(refs, "CompletionStatus"));

            var media = refs["Media"];
            g.Icon = MediaIn(Util.Str(media, "Icon"), gameDir, g.Id);
            g.CoverImage = MediaIn(Util.Str(media, "CoverImage"), gameDir, g.Id);
            g.BackgroundImage = MediaIn(Util.Str(media, "BackgroundImage"), gameDir, g.Id);

            if (existing != null)
            {
                // Keep this PC's own personal data for anything the export didn't include.
                if (!Util.Bool(inc, "Activity"))
                {
                    g.Playtime = existing.Playtime;
                    g.PlayCount = existing.PlayCount;
                    g.LastActivity = existing.LastActivity;
                }

                if (!Util.Bool(inc, "Completion"))
                {
                    g.CompletionStatusId = existing.CompletionStatusId;
                }

                if (!Util.Bool(inc, "FavHidden"))
                {
                    g.Favorite = existing.Favorite;
                    g.Hidden = existing.Hidden;
                }

                if (!Util.Bool(inc, "UserScore"))
                {
                    g.UserScore = existing.UserScore;
                }

                if (!Util.Bool(inc, "Notes"))
                {
                    g.Notes = existing.Notes;
                }

                if (!Util.Bool(inc, "Categories"))
                {
                    g.CategoryIds = existing.CategoryIds;
                }

                g.Added = existing.Added;
                g.Modified = DateTime.Now;

                var oldMedia = new[] { existing.Icon, existing.CoverImage, existing.BackgroundImage };
                db.Games.Update(g);
                foreach (var m in oldMedia)
                {
                    if (!string.IsNullOrEmpty(m) && !Util.IsUrl(m) && !Path.IsPathRooted(m) &&
                        m != g.Icon && m != g.CoverImage && m != g.BackgroundImage)
                    {
                        try
                        {
                            db.RemoveFile(m);
                        }
                        catch
                        {
                        }
                    }
                }

                return Tuple.Create(g, true);
            }

            g.Added = DateTime.Now;
            g.Modified = DateTime.Now;
            db.Games.Add(g);
            return Tuple.Create(g, false);
        }

        /// <summary>Adds an exported media file to this Playnite's database. Returns the database file id, a URL, or null.</summary>
        private string MediaIn(string stored, string sourceDir, Guid gameId)
        {
            if (string.IsNullOrEmpty(stored))
            {
                return null;
            }

            if (Util.IsUrl(stored))
            {
                return stored;
            }

            var path = Path.Combine(sourceDir, stored);
            return File.Exists(path) ? api.Database.AddFile(path, gameId) : null;
        }

        /// <summary>Finds items by name (creating missing ones) and returns their ids, or null if there are none.</summary>
        private static List<Guid> Resolve<T>(IItemCollection<T> collection, List<string> names) where T : DatabaseObject, new()
        {
            var ids = new List<Guid>();
            foreach (var raw in names)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var name = raw.Trim();
                var item = collection.FirstOrDefault(x => x.Name != null && x.Name.Trim() == name);
                if (item == null)
                {
                    item = new T();
                    item.Name = name;
                    collection.Add(item);
                }

                if (!ids.Contains(item.Id))
                {
                    ids.Add(item.Id);
                }
            }

            return ids.Count == 0 ? null : ids;
        }

        private static Guid SingleId<T>(IItemCollection<T> collection, string name) where T : DatabaseObject, new()
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return Guid.Empty;
            }

            var ids = Resolve(collection, new List<string> { name });
            return ids == null ? Guid.Empty : ids[0];
        }

        private List<Guid> ResolvePlatforms(List<JToken> platforms)
        {
            var ids = new List<Guid>();
            var db = api.Database;
            foreach (var p in platforms)
            {
                var name = Util.Str(p, "Name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                name = name.Trim();
                var spec = Util.Str(p, "SpecificationId");
                Platform item = null;
                if (!string.IsNullOrEmpty(spec))
                {
                    item = db.Platforms.FirstOrDefault(x => x.SpecificationId == spec);
                }

                if (item == null)
                {
                    item = db.Platforms.FirstOrDefault(x => x.Name != null && x.Name.Trim() == name);
                }

                if (item == null)
                {
                    item = new Platform(name);
                    if (!string.IsNullOrEmpty(spec))
                    {
                        item.SpecificationId = spec;
                    }

                    db.Platforms.Add(item);
                }

                if (!ids.Contains(item.Id))
                {
                    ids.Add(item.Id);
                }
            }

            return ids.Count == 0 ? null : ids;
        }
    }
}
