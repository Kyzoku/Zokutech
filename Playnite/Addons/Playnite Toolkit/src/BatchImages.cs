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
            var panel = new StackPanel { Margin = new Thickness(16), Width = 440 };
            Func<string, bool, CheckBox> tick = (text, on) =>
            {
                var box = new CheckBox { Content = Line(text), IsChecked = on, Margin = new Thickness(0, 3, 0, 3) };
                panel.Children.Add(box);
                return box;
            };
            var intro = Line(games.Count + " game(s) selected. Images that already have your border are left alone, unless you replace them below.");
            intro.Margin = new Thickness(0, 0, 0, 14);
            panel.Children.Add(intro);
            var kinds = new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };
            var kindBoxes = kinds.Select(k => tick(KindName(k), true)).ToList();
            panel.Children.Add(new Separator { Margin = new Thickness(0, 10, 0, 10) });
            var copiesBox = tick("Also Give to Same-Name Copies", true);
            var againBox = tick("Include Skipped Games", false);
            var replaceBox = tick("Replace Existing Images", false);
            var sourcesNote = Line("Pictures come from Steam, then SteamGridDB, then GOG. A header none of them has is built " +
                "from a background and a logo, unticked. Up to " + PerRun +
                " games with pictures are reviewed at a time; run it again for the next ones.");
            sourcesNote.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(sourcesNote);
            if (!Confirm("Get Images", "Start", panel))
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

            var giveCopies = copiesBox.IsChecked == true;
            var replace = replaceBox.IsChecked == true;
            var skipFile = System.IO.Path.Combine(dataPath, "batch-skipped-2.txt");
            var skipped = new HashSet<string>(File.Exists(skipFile) ? File.ReadAllLines(skipFile) : new string[0]);
            var library = api.Database.Games.ToList().ToLookup(g => SeriesDates.Key(g.Name));
            var temp = Util.NewTempDir();
            try
            {
                var found = Collect(games, game => wanted, PerRun, null, giveCopies, againBox.IsChecked == true, replace, skipped, library, temp);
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
                api.Dialogs.ShowMessage("Some games couldn't be looked up and are left for next time.\n\n" + lastError, Title);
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

        // ------------------------------------------------------------ review

        private bool Confirm(string title, string okText, StackPanel panel)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            Look.Apply(window);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var ok = new Button { Content = okText, Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(0, 0, 10, 0) };
            ok.Click += delegate { window.DialogResult = true; };
            buttons.Children.Add(ok);
            buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(15, 5, 15, 5) });
            panel.Children.Add(buttons);
            window.Title = title;
            window.Content = panel;
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.ResizeMode = ResizeMode.NoResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            return window.ShowDialog() == true;
        }

        private bool Review(List<Proposal> found, string temp, bool replace)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var content = new DockPanel { Margin = new Thickness(16) };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "Save Ticked (0)", Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(0, 0, 10, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(15, 5, 15, 5) };
            ok.Click += delegate { window.DialogResult = true; };
            cancel.Click += delegate { window.Close(); };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            content.Children.Add(buttons);

            // one entry per game on the left, with a tick for each picture; the pictures themselves are on the right
            var groups = found.GroupBy(p => p.Game.Id).Select(g => g.OrderBy(p => p.Kind).ToList())
                .OrderBy(g => g[0].Game.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var gameList = new ListBox { Width = 290, Margin = new Thickness(0, 0, 14, 0) };
            gameList.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            var detail = new StackPanel();

            foreach (var group in groups)
            {
                var entry = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
                var name = Line(group[0].Game.Name);
                name.FontWeight = FontWeights.Bold;
                entry.Children.Add(name);
                var lbi = new ListBoxItem { Content = entry, Tag = group };
                foreach (var one in group)
                {
                    var item = one;
                    item.Box = new CheckBox
                    {
                        Content = Line(KindName(item.Kind) + (item.File == null ? "  (nothing found)" : item.Built ? "  (built)" : string.Empty)),
                        IsChecked = !replace && item.File != null && !item.Built,
                        IsEnabled = item.File != null,
                        Margin = new Thickness(16, 3, 0, 0)
                    };
                    item.Box.Click += delegate { lbi.IsSelected = true; };
                    entry.Children.Add(item.Box);
                }

                gameList.Items.Add(lbi);
            }

            Action<List<Proposal>> render = null;
            render = group =>
            {
                detail.Children.Clear();
                var heading = Line(group[0].Game.Name);
                heading.FontSize = 16;
                heading.FontWeight = FontWeights.Bold;
                detail.Children.Add(heading);
                foreach (var one in group)
                {
                    var item = one;
                    var title = Line(KindName(item.Kind) + "  (" + (item.Origin ?? "nothing found") + ")");
                    title.FontWeight = FontWeights.Bold;
                    title.Margin = new Thickness(0, 14, 0, 4);
                    detail.Children.Add(title);

                    var pictures = new StackPanel { Orientation = Orientation.Horizontal };
                    var before = new StackPanel();
                    before.Children.Add(Line("Current"));
                    before.Children.Add(Thumb(item.Before));
                    var after = new StackPanel();
                    after.Children.Add(Line("New"));
                    after.Children.Add(Thumb(item.After));
                    pictures.Children.Add(before);
                    pictures.Children.Add(after);
                    detail.Children.Add(pictures);

                    var choose = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                    Action<string, Func<string>> add = (text, pick) =>
                    {
                        var button = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
                        button.Click += delegate
                        {
                            try
                            {
                                var path = pick();
                                if (string.IsNullOrEmpty(path))
                                {
                                    return;
                                }

                                var builder = text.StartsWith("Build a ");
                                FromFile(item, path, builder ? "made in the builder" : text, temp);
                                if (!builder)
                                {
                                    item.Built = false; // a ready-made picture took its place
                                }

                                item.Box.Content = Line(KindName(item.Kind) + (item.Built ? "  (built)" : string.Empty));
                                item.Box.IsEnabled = true;
                                item.Box.IsChecked = true;
                                render(group);
                            }
                            catch (Exception ex)
                            {
                                api.Dialogs.ShowErrorMessage("Couldn't use that picture.\n\n" + ex.Message, Title);
                            }
                        };
                        choose.Children.Add(button);
                    };
                    Func<ImageSite, string> fromSite = site =>
                    {
                        if (!sources.IsReady(site))
                        {
                            sources.Setup(site);
                            if (!sources.IsReady(site))
                            {
                                return null;
                            }
                        }

                        var folder = System.IO.Path.Combine(temp, "picked");
                        Directory.CreateDirectory(folder);
                        return ImagePicker.Pick(api, sources, site, item.Game, item.Kind, folder);
                    };
                    add("Steam", () => fromSite(ImageSite.Steam));
                    add("SteamGridDB", () => fromSite(ImageSite.SteamGridDb));
                    add("Other Sources", () => fromSite(ImageSite.Others));
                    add("A File", () => api.Dialogs.SelectFile("Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif"));
                    if (item.Kind != ImageKind.Background)
                    {
                        var cover = item.Kind == ImageKind.Cover;
                        add(cover ? "Build a Cover..." : "Build a Header...", () =>
                        {
                            var folder = System.IO.Path.Combine(temp, cover ? "edited-cover" : "edited-header");
                            Directory.CreateDirectory(folder);
                            if (item.Built)
                            {
                                // the same pictures it was built from
                                var start = new BuilderStart { Logo = Load(item.Logo), Spot = item.Spot };
                                return HeaderBuilder.Build(api, sources, item.Game, Load(item.Back), folder, cover, start);
                            }

                            BitmapSource back = null;
                            if (!cover) // a wide background makes a poor cover, so you pick one in the builder
                            {
                                // the new background in this review, else the game's own
                                var newBack = group.FirstOrDefault(p => p.Kind == ImageKind.Background && p.File != null);
                                back = BuilderBackground(newBack != null ? newBack.File : FilePath(item.Game.BackgroundImage));
                            }

                            return HeaderBuilder.Build(api, sources, item.Game, back, folder, cover);
                        });
                    }

                    detail.Children.Add(choose);
                }
            };
            gameList.SelectionChanged += delegate
            {
                var picked = gameList.SelectedItem as ListBoxItem;
                if (picked != null)
                {
                    render((List<Proposal>)picked.Tag);
                }
            };

            var allBoxes = found.Select(p => p.Box).ToList();
            var tally = ListTools.CountText();
            ListTools.Track(allBoxes, tally, ok, "Save Ticked");
            var bar = ListTools.TopBar(replace
                ? "Tick the pictures to replace. Choosing a different picture ticks it too. Nothing else changes."
                : "Untick any you don't want. Choosing a different picture ticks it too. Built headers and games with nothing found are unticked.",
                tally, allBoxes);
            DockPanel.SetDock(bar, Dock.Top);
            content.Children.Add(bar);

            DockPanel.SetDock(gameList, Dock.Left);
            content.Children.Add(gameList);
            content.Children.Add(new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });

            // Cancel, Esc and the X all come through here: don't lose a long review to one click
            window.Closing += (s, e) =>
            {
                if (window.DialogResult != true && api.Dialogs.ShowMessage("Close without saving? Your choices in this review will be lost.",
                    Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                }
            };

            if (gameList.Items.Count > 0)
            {
                gameList.SelectedIndex = 0;
            }

            window.Title = "Review " + found.Count + " Image(s) - " + groups.Count + " Game(s)";
            window.Content = content;
            window.Width = 1050;
            window.Height = 720;
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "get-images-review");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            return window.ShowDialog() == true;
        }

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
