using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Artwork for software entries: a header (the game's icon) for each age status, a cover and a background,
    /// all drawn from the app's logo and a circuit picture tinted in the logo's color.
    /// Everything lives in AppArt inside the add-on's data folder.
    /// </summary>
    internal partial class AppUpdates
    {
        private class ArtState
        {
            public Dictionary<Guid, ArtEntry> Games = new Dictionary<Guid, ArtEntry>();
        }

        private const double DefaultLogoSize = 0.75; // header and cover logo, unless you move a slider

        private class ArtEntry
        {
            public string Color;   // your own "#RRGGBB"; null = taken from the logo
            public string Style;   // logo style; null = the default
            public double? HeaderLogo; // your logo size, 1 = full; null = DefaultLogoSize
            public double? CoverLogo;
            public string Header;  // the database file we set as the icon
            public int Status;
            public Dictionary<string, string> Originals = new Dictionary<string, string>(); // kind -> backup file, "" = had none
        }

        private class ArtRow
        {
            public Game Game;
            public int Status;
            public string Logo;
            public string Color;
            public string Style;
            public double HeaderLogo = DefaultLogoSize;
            public double CoverLogo = DefaultLogoSize;
            public string Note;
            public bool Skip; // unticked in the preview, kept over a redraw
            public BitmapSource[] Headers;
            public BitmapSource Cover;
            public BitmapSource Background;
        }

        private static readonly Regex StatusName = new Regex(@"\((Current|Possibly Discontinued|Probably Discontinued|Discontinued)\)$");

        private string ArtDir { get { return Path.Combine(Path.GetDirectoryName(stateFile), "AppArt"); } }
        private string LogoDir { get { return Path.Combine(ArtDir, "Logos"); } }
        private string HeaderFile(Guid id, int status) { return Path.Combine(ArtDir, "Headers", id.ToString(), status + ".png"); }

        public void OpenLogos()
        {
            Directory.CreateDirectory(LogoDir);
            Process.Start(LogoDir);
        }

        /// <summary>The tab button: apps without artwork yet, or all of them once every app has it.</summary>
        public void CreateArtForApps()
        {
            var art = LoadArt();
            var all = Apps(Load()).Select(a => api.Database.Games.Get(a.Id)).Where(g => g != null).ToList();
            var fresh = all.Where(g => !art.Games.ContainsKey(g.Id)).ToList();
            CreateArt(fresh.Count > 0 ? fresh : all);
        }

        public void CreateArt(List<Game> games)
        {
            var apps = new HashSet<Guid>(Apps(Load()).Select(a => a.Id));
            games = games.Where(g => apps.Contains(g.Id)).OrderBy(g => g.Name).ToList();
            if (games.Count == 0)
            {
                api.Dialogs.ShowMessage("None of these is in a category containing \"Apps (\".", ToolkitPlugin.Title);
                return;
            }

            var circuit = ArtFile("circuit", "Choose the grey circuit picture", "Pictures|*.png;*.jpg;*.jpeg;*.bmp");
            if (circuit == null)
            {
                return;
            }

            var art = LoadArt();
            Directory.CreateDirectory(LogoDir);
            var painter = new ArtPainter(circuit, new[] { "ttf", "otf" }.Select(e => Path.Combine(ArtDir, "font." + e)).FirstOrDefault(File.Exists));
            var rows = new List<ArtRow>();
            var missing = new List<string>();
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = games.Count;
                foreach (var game in games)
                {
                    if (progress.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    progress.Text = "Drawing " + game.Name + "...";
                    try
                    {
                        ArtEntry entry;
                        art.Games.TryGetValue(game.Id, out entry);
                        var logo = FindLogo(game, entry);
                        if (logo == null)
                        {
                            missing.Add(game.Name + ": no logo. Save one as \"" + Util.SafeFileName(game.Name) + ".png\"");
                        }
                        else
                        {
                            var row = new ArtRow { Game = game, Status = StatusOf(game), Logo = logo, Color = entry == null ? null : entry.Color, Style = entry == null ? null : entry.Style };
                            if (entry != null)
                            {
                                row.HeaderLogo = entry.HeaderLogo ?? DefaultLogoSize;
                                row.CoverLogo = entry.CoverLogo ?? DefaultLogoSize;
                            }


                            Draw(painter, row);
                            rows.Add(row);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "Playnite Toolkit: no artwork for " + game.Name);
                        missing.Add(game.Name + ": " + ex.Message);
                    }

                    progress.CurrentProgressValue++;
                }
            }, new GlobalProgressOptions("Drawing artwork...", true) { IsIndeterminate = false });

            var small = rows.Where(r => r.Note != null).Select(r => r.Game.Name + ": " + r.Note).ToList();
            Util.WriteText(Path.Combine(ArtDir, "logos-needed.txt"), string.Join(Environment.NewLine,
                missing.Concat(small).ToArray()));
            PreviewArt(painter, art, rows, missing);
        }

        private void PreviewArt(ArtPainter painter, ArtState art, List<ArtRow> rows, List<string> missing)
        {
            while (true)
            {
                var ticks = new List<CheckBox>();
                var colors = new List<TextBox>();
                var styles = new List<ComboBox>();
                var list = new StackPanel();

                // apps whose slider moved are redrawn once it has rested for a moment
                var stale = new Dictionary<ArtRow, Action>();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                Action refresh = () =>
                {
                    timer.Stop();
                    var waiting = stale.ToList();
                    stale.Clear();
                    foreach (var pair in waiting)
                    {
                        try
                        {
                            Draw(painter, pair.Key);
                            pair.Value();
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, "Playnite Toolkit: couldn't redraw " + pair.Key.Game.Name);
                        }
                    }
                };
                timer.Tick += delegate { refresh(); };

                foreach (var row in rows)
                {
                    var current = row;
                    var tick = new CheckBox
                    {
                        IsChecked = !row.Skip,
                        Content = row.Game.Name + (row.Note == null ? string.Empty : "   (" + row.Note + ")")
                    };
                    tick.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                    var color = new TextBox { Text = row.Color ?? string.Empty, Width = 80 };
                    ticks.Add(tick);
                    colors.Add(color);
                    var style = new ComboBox { Width = 120, Margin = new Thickness(0, 0, 8, 0) };
                    foreach (var name in ArtPainter.Styles)
                    {
                        style.Items.Add(name);
                    }

                    style.SelectedItem = row.Style ?? ArtPainter.Styles[0];
                    styles.Add(style);
                    var choices = new StackPanel { Orientation = Orientation.Horizontal };
                    choices.Children.Add(style);
                    choices.Children.Add(color);
                    list.Children.Add(Row("Logo style and color:", choices));
                    list.Children.Add(tick);
                    var pictures = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 14) };
                    var header = Thumb(row.Headers[row.Status], 314, 147);
                    var cover = Thumb(row.Cover, 175, 262);
                    Action show = () =>
                    {
                        header.Source = current.Headers[current.Status];
                        cover.Source = current.Cover;
                    };
                    var sizes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                    sizes.Children.Add(SizeSlider("Header logo", row.HeaderLogo, value =>
                    {
                        current.HeaderLogo = value;
                        stale[current] = show;
                        timer.Stop();
                        timer.Start();
                    }));
                    sizes.Children.Add(SizeSlider("Cover logo", row.CoverLogo, value =>
                    {
                        current.CoverLogo = value;
                        stale[current] = show;
                        timer.Stop();
                        timer.Start();
                    }));
                    list.Children.Add(sizes);
                    pictures.Children.Add(header);
                    pictures.Children.Add(cover);
                    pictures.Children.Add(Thumb(row.Background, 372, 120));
                    list.Children.Add(pictures);
                }

                if (missing.Count > 0)
                {
                    list.Children.Add(Note("\nNeed a logo (use \"Open logos folder\"):\n" + string.Join("\n", missing.ToArray())));
                }

                var redraw = false;
                var apply = Window("App artwork - " + rows.Count + " ready",
                    "Ticked apps get these images. Your current ones are backed up first. To change a logo style, or a " +
                    "color (#RRGGBB), set it above the app's name and click Redraw. Click a picture to enlarge it.",
                    list, "Apply ticked", "Redraw", () => redraw = true, true, ticks);
                refresh(); // a slider moved just before the button was pressed
                if (redraw)
                {
                    for (var i = 0; i < rows.Count; i++)
                    {
                        rows[i].Skip = ticks[i].IsChecked != true;
                    }

                    for (var i = 0; i < rows.Count; i++)
                    {
                        var wanted = colors[i].Text.Trim();
                        var chosen = styles[i].SelectedItem as string;
                        chosen = chosen == ArtPainter.Styles[0] ? null : chosen;
                        if (wanted.Length > 0 && !Regex.IsMatch(wanted, "^#[0-9A-Fa-f]{6}$"))
                        {
                            api.Dialogs.ShowMessage(rows[i].Game.Name + ": type the color like #3A7BD5", ToolkitPlugin.Title);
                        }
                        else if (wanted != (rows[i].Color ?? string.Empty) || chosen != rows[i].Style)
                        {
                            rows[i].Color = wanted.Length == 0 ? null : wanted;
                            rows[i].Style = chosen;
                            Draw(painter, rows[i]);
                        }
                    }

                    continue;
                }

                if (apply)
                {
                    ApplyArt(art, rows.Where((r, i) => ticks[i].IsChecked == true).ToList());
                }

                return;
            }
        }

        private Image Thumb(BitmapSource picture, double width, double height)
        {
            var image = new Image
            {
                Source = picture,
                Width = width,
                Height = height,
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Click to enlarge"
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.MouseLeftButtonUp += delegate { Enlarge((BitmapSource)image.Source); };
            return image;
        }

        /// <summary>Only a size that differs from the default is remembered.</summary>
        private static double? OwnSize(double size)
        {
            return Math.Abs(size - DefaultLogoSize) < 0.001 ? (double?)null : size;
        }

        private static UIElement SizeSlider(string label, double value, Action<double> changed)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 24, 0) };
            var name = new TextBlock { Text = label, Width = 90, VerticalAlignment = VerticalAlignment.Center };
            var percent = new TextBlock { Width = 45, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            percent.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var slider = new Slider
            {
                Minimum = 0.4,
                Maximum = 1.3,
                Value = value,
                Width = 180,
                TickFrequency = 0.05,
                IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            percent.Text = Math.Round(value * 100) + "%";
            slider.ValueChanged += delegate
            {
                percent.Text = Math.Round(slider.Value * 100) + "%";
                changed(slider.Value);
            };
            panel.Children.Add(name);
            panel.Children.Add(slider);
            panel.Children.Add(percent);
            return panel;
        }

        /// <summary>One picture in a big window: up to twice its size. Click or Esc closes it.</summary>
        private void Enlarge(BitmapSource picture)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
            var image = new Image
            {
                Source = picture,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(12),
                MaxWidth = picture.PixelWidth * 2,
                MaxHeight = picture.PixelHeight * 2
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.MouseLeftButtonUp += delegate { window.Close(); };
            window.KeyDown += (sender, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    window.Close();
                }
            };
            window.Title = picture.PixelWidth + " x " + picture.PixelHeight + " - click to close";
            window.Content = image;
            window.Width = SystemParameters.WorkArea.Width * 0.85;
            window.Height = SystemParameters.WorkArea.Height * 0.85;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowDialog();
        }

        private void ApplyArt(ArtState art, List<ArtRow> rows)
        {
            var failed = new List<string>();
            var done = 0;
            using (api.Database.BufferedUpdate())
            {
                foreach (var row in rows)
                {
                    var temp = Util.NewTempDir();
                    try
                    {
                        var game = api.Database.Games.Get(row.Game.Id);
                        if (game == null)
                        {
                            continue;
                        }

                        ArtEntry entry;
                        if (!art.Games.TryGetValue(game.Id, out entry))
                        {
                            entry = new ArtEntry();
                        }

                        Backup(game, entry, "Icon", game.Icon);
                        Backup(game, entry, "Cover", game.CoverImage);
                        Backup(game, entry, "Background", game.BackgroundImage);
                        for (var s = 0; s < 4; s++)
                        {
                            ArtPainter.Save(row.Headers[s], HeaderFile(game.Id, s));
                        }

                        var cover = Path.Combine(temp, "cover.jpg");
                        var background = Path.Combine(temp, "background.jpg");
                        ArtPainter.Save(row.Cover, cover);
                        ArtPainter.Save(row.Background, background);

                        var old = new[] { game.Icon, game.CoverImage, game.BackgroundImage };
                        game.Icon = api.Database.AddFile(HeaderFile(game.Id, row.Status), game.Id);
                        game.CoverImage = api.Database.AddFile(cover, game.Id);
                        game.BackgroundImage = api.Database.AddFile(background, game.Id);
                        game.Modified = DateTime.Now;
                        api.Database.Games.Update(game);
                        RemoveOld(game, old);

                        entry.Color = row.Color;
                        entry.Style = row.Style;
                        entry.HeaderLogo = OwnSize(row.HeaderLogo);
                        entry.CoverLogo = OwnSize(row.CoverLogo);
                        entry.Header = game.Icon;
                        entry.Status = row.Status;
                        art.Games[game.Id] = entry;
                        SaveArt(art);
                        done++;
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Playnite Toolkit: couldn't apply artwork to " + row.Game.Name);
                        failed.Add(row.Game.Name + ": " + ex.Message);
                    }
                    finally
                    {
                        Util.DeleteDir(temp);
                    }
                }
            }

            api.Dialogs.ShowMessage("New artwork on " + done + " app(s)." +
                (failed.Count == 0 ? string.Empty : "\n\nProblems:\n" + string.Join("\n", failed.ToArray())), ToolkitPlugin.Title);
        }

        /// <summary>After ages change: give each app the header for its new status, unless you've changed its icon.</summary>
        public void SyncHeaders()
        {
            var art = LoadArt();
            var changed = false;
            foreach (var pair in art.Games)
            {
                var game = api.Database.Games.Get(pair.Key);
                if (game == null || pair.Value.Header == null || game.Icon != pair.Value.Header)
                {
                    continue;
                }

                var status = StatusOf(game);
                var file = HeaderFile(game.Id, status);
                if (status == pair.Value.Status || !File.Exists(file))
                {
                    continue;
                }

                var old = new[] { game.Icon };
                game.Icon = api.Database.AddFile(file, game.Id);
                game.Modified = DateTime.Now;
                api.Database.Games.Update(game);
                RemoveOld(game, old);
                pair.Value.Header = game.Icon;
                pair.Value.Status = status;
                changed = true;
            }

            if (changed)
            {
                SaveArt(art);
            }
        }

        public void RestoreArt(List<Game> games)
        {
            var art = LoadArt();
            var chosen = games.Where(g => art.Games.ContainsKey(g.Id)).ToList();
            if (chosen.Count == 0)
            {
                api.Dialogs.ShowMessage("The Toolkit hasn't made artwork for these.", ToolkitPlugin.Title);
                return;
            }

            using (api.Database.BufferedUpdate())
            {
                foreach (var selected in chosen)
                {
                    var game = api.Database.Games.Get(selected.Id);
                    var originals = art.Games[selected.Id].Originals;
                    var old = new[] { game.Icon, game.CoverImage, game.BackgroundImage };
                    foreach (var pair in originals)
                    {
                        var file = pair.Value.Length == 0 ? null : Path.Combine(ArtDir, "Backup", game.Id.ToString(), pair.Value);
                        if (file != null && !File.Exists(file))
                        {
                            continue;
                        }

                        var value = file == null ? null : api.Database.AddFile(file, game.Id);
                        if (pair.Key == "Icon")
                        {
                            game.Icon = value;
                        }
                        else if (pair.Key == "Cover")
                        {
                            game.CoverImage = value;
                        }
                        else
                        {
                            game.BackgroundImage = value;
                        }
                    }

                    game.Modified = DateTime.Now;
                    api.Database.Games.Update(game);
                    RemoveOld(game, old);
                    art.Games.Remove(game.Id);
                }
            }

            SaveArt(art);
            api.Dialogs.ShowMessage("Put back the earlier images on " + chosen.Count + " app(s).", ToolkitPlugin.Title);
        }

        /// <summary>Keeps the very first image of each kind; later runs don't overwrite it.</summary>
        private void Backup(Game game, ArtEntry entry, string kind, string value)
        {
            if (entry.Originals.ContainsKey(kind))
            {
                return;
            }

            var path = DatabasePath(value);
            var name = string.Empty;
            if (path != null)
            {
                var folder = Path.Combine(ArtDir, "Backup", game.Id.ToString());
                Directory.CreateDirectory(folder);
                name = kind + Path.GetExtension(path);
                File.Copy(path, Path.Combine(folder, name), true);
            }

            entry.Originals[kind] = name;
        }

        private void RemoveOld(Game game, string[] old)
        {
            foreach (var value in old)
            {
                if (!string.IsNullOrEmpty(value) && !Util.IsUrl(value) && !Path.IsPathRooted(value) &&
                    value != game.Icon && value != game.CoverImage && value != game.BackgroundImage)
                {
                    api.Database.RemoveFile(value);
                }
            }
        }

        private string DatabasePath(string value)
        {
            if (string.IsNullOrEmpty(value) || Util.IsUrl(value))
            {
                return null;
            }

            var path = Path.IsPathRooted(value) ? value : api.Database.GetFullFilePath(value);
            return File.Exists(path) ? path : null;
        }

        /// <summary>A picture in the Logos folder named after the app; otherwise its icon, if that is a square logo.</summary>
        private string FindLogo(Game game, ArtEntry entry)
        {
            var name = Util.SafeFileName(game.Name);
            foreach (var extension in new[] { ".png", ".ico", ".jpg", ".jpeg", ".bmp" })
            {
                var path = Path.Combine(LogoDir, name + extension);
                if (File.Exists(path))
                {
                    return path;
                }
            }

            var icon = DatabasePath(game.Icon);
            if (icon == null || (entry != null && game.Icon == entry.Header))
            {
                return null;
            }

            var picture = MediaBorders.Load(icon);
            var shape = (double)picture.PixelWidth / picture.PixelHeight;
            if (shape < 0.8 || shape > 1.25)
            {
                return null;
            }

            // the icon is about to become a header, so keep the logo
            var copy = Path.Combine(LogoDir, name + Path.GetExtension(icon).ToLowerInvariant());
            File.Copy(icon, copy, true);
            return copy;
        }

        private static int StatusOf(Game game)
        {
            foreach (var platform in game.Platforms ?? new List<Platform>())
            {
                var m = StatusName.Match(platform.Name ?? string.Empty);
                if (m.Success)
                {
                    return Array.IndexOf(ArtPainter.Labels, m.Groups[1].Value.ToUpperInvariant());
                }
            }

            var date = game.ReleaseDate;
            if (!date.HasValue || !date.Value.Month.HasValue)
            {
                return 0;
            }

            var released = new DateTime(date.Value.Year, date.Value.Month.Value, date.Value.Day ?? 1);
            var today = DateTime.Today;
            return released > today.AddMonths(-6) ? 0 : released > today.AddMonths(-12) ? 1 : released > today.AddMonths(-24) ? 2 : 3;
        }

        private static void Draw(ArtPainter painter, ArtRow row)
        {
            // WPF drawing needs its own single-threaded apartment
            Exception failed = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var logo = ArtPainter.Trim(MediaBorders.Load(row.Logo));
                    var size = Math.Max(logo.PixelWidth, logo.PixelHeight);
                    row.Note = size < 200 ? "logo is only " + size + "px; a bigger one would look sharper" : null;
                    painter.Exact = row.Color != null;
                    painter.Style = row.Style;
                    painter.HeaderScale = row.HeaderLogo;
                    painter.CoverScale = row.CoverLogo;
                    var tint = row.Color != null ? (Color)ColorConverter.ConvertFromString(row.Color) : ArtPainter.Tint(logo);
                    row.Headers = Enumerable.Range(0, 4).Select(s => painter.Header(logo, tint, s)).ToArray();
                    row.Cover = painter.Cover(logo, tint, row.Game.Name);
                    row.Background = painter.Background(tint);
                }
                catch (Exception ex)
                {
                    failed = ex;
                }
                finally
                {
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failed != null)
            {
                throw new InvalidOperationException(failed.Message, failed);
            }
        }

        private string ArtFile(string baseName, string title, string filter)
        {
            var found = new[] { ".png", ".jpg", ".jpeg", ".bmp" }.Select(e => Path.Combine(ArtDir, baseName + e)).FirstOrDefault(File.Exists);
            if (found != null)
            {
                return found;
            }

            api.Dialogs.ShowMessage(title + ". The Toolkit keeps a copy.", ToolkitPlugin.Title);
            var chosen = api.Dialogs.SelectFile(filter);
            if (string.IsNullOrEmpty(chosen))
            {
                return null;
            }

            Directory.CreateDirectory(ArtDir);
            var copy = Path.Combine(ArtDir, baseName + Path.GetExtension(chosen).ToLowerInvariant());
            File.Copy(chosen, copy, true);
            return copy;
        }

        private ArtState LoadArt()
        {
            var file = Path.Combine(ArtDir, "app-art.json");
            if (File.Exists(file))
            {
                // a damaged file stops here rather than being overwritten and losing the backups list
                return JsonConvert.DeserializeObject<ArtState>(Util.ReadText(file)) ?? new ArtState();
            }

            return new ArtState();
        }

        private void SaveArt(ArtState art)
        {
            Directory.CreateDirectory(ArtDir);
            Util.WriteText(Path.Combine(ArtDir, "app-art.json"), JsonConvert.SerializeObject(art, Formatting.Indented));
        }
    }
}
