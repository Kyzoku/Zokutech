using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>"Get images for selected games": picks pictures for many games, then one review before saving.</summary>
    internal partial class MediaBorders
    {
        private const int PerRun = 100; // games shown in one review

        private class Proposal
        {
            public Game Game;
            public ImageKind Kind;
            public BitmapSource Before;
            public BitmapSource After;
            public string File;   // the finished picture, null if nothing was found
            public string Origin; // "Steam", "border added", ...
            public CheckBox Box;
            public bool Built; // a header put together from a background and a logo
            public string Back; // the pictures it was built from
            public string Logo;
            public int Spot;
        }

        private static string KindName(ImageKind kind)
        {
            return kind == ImageKind.Icon ? "Header" : kind.ToString();
        }

        private static TextBlock Line(string text)
        {
            var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return label;
        }

        public void GetImages(List<Game> games)
        {
            var kinds = new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
            var kindBoxes = kinds.Select(k => new CheckBox { Content = KindName(k), IsChecked = true, Margin = new Thickness(0, 10, 26, 0) }).ToList();
            var kindRow = new StackPanel { Orientation = Orientation.Horizontal };
            kindBoxes.ForEach(k => kindRow.Children.Add(k));
            var find = new StackPanel();
            find.Children.Add(Ui.Bold("Find"));
            find.Children.Add(kindRow);
            bool giveCopies = true, again = false, replace = false;
            var choices = new StackPanel();
            choices.Children.Add(Ui.SettingRow("Also Give to Same-Name Copies", null, new UIElement[] { Ui.Switch(true, on => giveCopies = on) }));
            choices.Children.Add(Ui.SettingRow("Include Skipped Games", null, new UIElement[] { Ui.Switch(false, on => again = on) }));
            choices.Children.Add(Ui.SettingRow("Replace Existing Images", "Off: images with your border are left alone.", new UIElement[] { Ui.Switch(false, on => replace = on) }));
            foreach (var row in choices.Children.OfType<Grid>())
            {
                row.Margin = new Thickness(0, 6, 0, 6);
            }

            var body = new StackPanel();
            body.Children.Add(Dlg.Tile(find, new Thickness(14, 12, 14, 12)));
            var second = Dlg.Tile(choices, new Thickness(14, 8, 14, 8));
            second.Margin = new Thickness(0, 14, 0, 0);
            body.Children.Add(second);
            if (!Confirm("Get Images", games.Count + (games.Count == 1 ? " game" : " games") + " selected. You review every picture before it is saved, up to " + PerRun + " games at a time.", body, "Start"))
            {
                return;
            }

            var wanted = kinds.Where((k, i) => kindBoxes[i].IsChecked == true).ToList();
            if (wanted.Count == 0)
            {
                return;
            }

            if (!sources.IsReady(ImageSite.SteamGridDb))
            {
                sources.Setup(); // cancel = Steam only
            }

            var skipFile = System.IO.Path.Combine(dataPath, "batch-skipped-2.txt");
            var skipped = new HashSet<string>(File.Exists(skipFile) ? File.ReadAllLines(skipFile) : new string[0]);
            var library = api.Database.Games.ToList().ToLookup(g => SeriesDates.Key(g.Name));
            var temp = Util.NewTempDir();
            try
            {
                var found = Collect(games, game => wanted, PerRun, null, giveCopies, again, replace, skipped, library, temp);
                if (found.Count == 0)
                {
                    Toast.Show(api, "Nothing to do: the selected images are finished, or were skipped before.");
                    return;
                }

                if (!Review(found, temp, replace))
                {
                    return;
                }

                SaveReviewed(found, giveCopies, replace, library, skipped);
                File.WriteAllLines(skipFile, skipped.ToArray());
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        // ------------------------------------------------------------ finding

        private List<Proposal> Collect(List<Game> games, Func<Game, List<ImageKind>> kindsFor, int limit, HashSet<Guid> processed,
            bool giveCopies, bool again, bool replace, HashSet<string> skipped, ILookup<string, Game> library, string temp)
        {
            var found = new List<Proposal>();
            var seen = new HashSet<string>();
            var useSgdb = sources.IsReady(ImageSite.SteamGridDb);
            var errors = 0;
            string lastError = null;

            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = games.Count;
                var shown = 0;
                foreach (var game in games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if (progress.CancelToken.IsCancellationRequested || shown >= limit || errors >= 5)
                    {
                        break;
                    }

                    progress.CurrentProgressValue++;
                    progress.Text = game.Name + "  (" + shown + " to review)";
                    var before = found.Count;
                    var failed = false;
                    foreach (var kind in kindsFor(game))
                    {
                        // one row per name when the result is shared with the copies
                        var name = SeriesDates.Key(game.Name);
                        // replacing looks at every picture, finished or skipped before
                        if ((!replace && ((!again && skipped.Contains(game.Id + " " + kind)) || Finished(game, kind)))
                            || (giveCopies && !seen.Add(name + "|" + kind)))
                        {
                            continue;
                        }

                        var item = new Proposal { Game = game, Kind = kind };
                        var path = FilePath(Current(game, kind));
                        try
                        {
                            if (path != null)
                            {
                                item.Before = Small(Load(path));
                                if (!replace)
                                {
                                    string problem;
                                    var framed = Build(path, kind, out problem);
                                    if (framed != null)
                                    {
                                        Keep(item, framed, "border added", temp);
                                    }
                                }
                            }
                        }
                        catch (Exception)
                        {
                            // unreadable picture: get a new one
                        }

                        if (item.File == null && giveCopies && !replace)
                        {
                            var copy = library[name].FirstOrDefault(g => g.Id != game.Id && Finished(g, kind));
                            if (copy != null)
                            {
                                item.File = FilePath(Current(copy, kind));
                                item.After = Small(Load(item.File));
                                item.Origin = "from your " + SourceName(copy) + " copy";
                            }
                        }

                        if (item.File == null)
                        {
                            try
                            {
                                var picture = Find(game, kind, useSgdb, temp);
                                if (picture != null)
                                {
                                    FromFile(item, picture.Item1, picture.Item2, temp);
                                }
                                else if (kind == ImageKind.Icon)
                                {
                                    BuildHeader(item, useSgdb, temp);
                                }

                                errors = 0;
                            }
                            catch (Exception ex)
                            {
                                // a site problem, not a missing picture: leave it for the next run
                                errors++;
                                lastError = ex.Message;
                                failed = true;
                                continue;
                            }
                        }

                        found.Add(item);
                    }

                    if (!failed && processed != null)
                    {
                        processed.Add(game.Id); // looked at completely (a site problem leaves the game for later)
                    }

                    // games with nothing found don't use up the run's limit, as they are tried again every time
                    if (found.Skip(before).Any(p => p.File != null))
                    {
                        shown++;
                    }
                }
            }, new GlobalProgressOptions("Getting images...", true) { IsIndeterminate = false });

            if (lastError != null)
            {
                Dlg.Say(api, "Some Games Were Skipped", "They couldn't be looked up and are left for next time.\n\n" + lastError);
            }

            return found;
        }

        /// <summary>True if the game's picture already has the right size and border.</summary>
        private bool Finished(Game game, ImageKind kind)
        {
            var path = FilePath(Current(game, kind));
            if (path == null)
            {
                return false;
            }

            try
            {
                string problem;
                return Build(path, kind, out problem) == null && problem == null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The first picture any site has for the game, as (downloaded file, where from); null if none does.
        /// The exact name on every site first, then without "Definitive Edition" and the like.
        /// </summary>
        private Tuple<string, string> Find(Game game, ImageKind kind, bool useSgdb, string temp)
        {
            var sites = new List<ImageSite> { ImageSite.Steam };
            if (useSgdb)
            {
                sites.Add(ImageSite.SteamGridDb);
            }

            sites.Add(ImageSite.Gog);
            var names = new List<string> { game.Name };
            var shorter = ImageParsing.BaseName(game.Name);
            if (shorter != ImageParsing.CleanName(game.Name))
            {
                names.Add(shorter);
            }

            foreach (var wanted in names)
            {
                foreach (var site in sites)
                {
                    var picture = Fetch(game, kind, site, wanted, temp);
                    if (picture != null)
                    {
                        return picture;
                    }
                }
            }

            return null;
        }

        /// <summary>The site's top picture for the game called "wanted"; null if it has none.</summary>
        private Tuple<string, string> Fetch(Game game, ImageKind kind, ImageSite site, string wanted, string temp)
        {
            var matches = Task.Run(() => sources.Search(site, game, wanted, kind)).GetAwaiter().GetResult();
            var name = SeriesDates.Key(wanted);
            var shortened = wanted != game.Name;

            // the first result is certain only when it was looked up by the game's own store ID
            var byId = !shortened && matches.Count > 0 &&
                (site == ImageSite.Gog ? ImageSources.IsOwnGog(game, matches[0]) : ImageSources.SteamId(game) != null);
            var match = byId
                ? matches[0]
                : matches.FirstOrDefault(m => SeriesDates.Key(Regex.Replace(m.Name ?? string.Empty, @" \(\d{4}\)$", string.Empty)) == name);
            if (match == null && shortened)
            {
                // the site may only have another edition of it
                match = matches.FirstOrDefault(m => SeriesDates.Key(ImageParsing.BaseName(m.Name)) == name);
            }

            if (match == null)
            {
                return null;
            }

            var images = Task.Run(() => sources.Images(site, match, kind)).GetAwaiter().GetResult();
            foreach (var image in images.Take(3))
            {
                var bytes = Task.Run(() => ImageSources.Download(image.Full)).GetAwaiter().GetResult();
                if (bytes == null && image.Fallback != null)
                {
                    bytes = Task.Run(() => ImageSources.Download(image.Fallback)).GetAwaiter().GetResult();
                }

                if (bytes == null)
                {
                    continue;
                }

                var raw = System.IO.Path.Combine(temp, "download-" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(raw, bytes);
                var origin = ImageSources.SiteName(site);
                return Tuple.Create(raw, shortened ? origin + ", matched as " + match.Name : origin);
            }

            return null;
        }

        /// <summary>Makes a header from a background and a logo, the way the builder would; leaves the item empty if it can't.</summary>
        private void BuildHeader(Proposal item, bool useSgdb, string temp)
        {
            var logo = Find(item.Game, ImageKind.Logo, useSgdb, temp);
            if (logo == null)
            {
                return;
            }

            var back = Find(item.Game, ImageKind.Background, useSgdb, temp);
            if (back == null)
            {
                return;
            }

            var spot = HeaderBuilder.SteamSpot(ImageSources.SteamId(item.Game));
            try
            {
                string made = null;
                var folder = System.IO.Path.Combine(temp, "built");
                Directory.CreateDirectory(folder);
                // the builder draws with WPF, so this part runs on Playnite's window thread
                api.MainView.UIDispatcher.Invoke(new Action(() =>
                {
                    var start = new BuilderStart { Logo = Load(logo.Item1), Spot = spot, Silent = true };
                    made = HeaderBuilder.Build(api, sources, item.Game, Load(back.Item1), folder, false, start);
                }));
                if (made == null)
                {
                    return;
                }

                FromFile(item, made, "built: " + back.Item2 + " background + " + logo.Item2 + " logo", temp);
                item.Built = true;
                item.Back = back.Item1;
                item.Logo = logo.Item1;
                item.Spot = spot;
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't build a header for " + item.Game.Name + ": " + ex.Message);
            }
        }

        /// <summary>Crops the middle of a picture to shape and adds the border.</summary>
        private void FromFile(Proposal item, string path, string origin, string temp)
        {
            var source = Load(path);
            var size = TargetSize(item.Kind);
            var aspect = size.Item1 / (double)size.Item2;
            var width = Math.Min(source.PixelWidth, source.PixelHeight * aspect);
            var height = width / aspect;
            var crop = new Rect((source.PixelWidth - width) / 2, (source.PixelHeight - height) / 2, width, height);
            Keep(item, BorderPixels.Frame(Scale(source, crop, size.Item1, size.Item2), Radius(item.Kind)), origin, temp);
        }

        private static void Keep(Proposal item, Pixels picture, string origin, string temp)
        {
            var icon = item.Kind == ImageKind.Icon;
            var path = System.IO.Path.Combine(temp, Guid.NewGuid().ToString("N") + (icon ? ".png" : ".jpg"));
            BitmapEncoder encoder = icon ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
            var bitmap = ToBitmap(picture);
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }

            item.File = path;
            item.After = Small(bitmap);
            item.Origin = origin;
        }

        // ------------------------------------------------------------ saving (the review itself is in ImageReview.cs)

        private void SaveReviewed(List<Proposal> found, bool giveCopies, bool replace, ILookup<string, Game> library, HashSet<string> skipped)
        {
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            var count = 0;
            var listed = new HashSet<string>(found.Select(p => p.Game.Id + " " + p.Kind));
            using (api.Database.BufferedUpdate())
            {
                foreach (var item in found)
                {
                    var key = item.Game.Id + " " + item.Kind;
                    if (item.Box.IsChecked != true)
                    {
                        // keeping a picture you have isn't "skipped", and nothing found is tried again next time
                        if (!replace && item.File != null)
                        {
                            skipped.Add(key);
                        }

                        continue;
                    }

                    skipped.Remove(key);
                    Save(item.Game, item.Kind, null, item.File, stamp);
                    count++;
                    if (!giveCopies)
                    {
                        continue;
                    }

                    foreach (var copy in library[SeriesDates.Key(item.Game.Name)])
                    {
                        if (copy.Id != item.Game.Id && !listed.Contains(copy.Id + " " + item.Kind) && (replace || !Finished(copy, item.Kind)))
                        {
                            Save(copy, item.Kind, null, item.File, stamp);
                            count++;
                        }
                    }
                }
            }

            Toast.Show(api, count + " image(s) saved." + (count > 0 ? " The replaced pictures are backed up." : ""), count > 0 ? backupDir : null);
        }
    }
}
