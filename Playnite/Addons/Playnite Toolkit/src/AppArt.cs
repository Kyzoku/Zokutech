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
            public string Look;    // "Circuit" for the circuit picture; null = the gradient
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
            public string Look;
            public double HeaderLogo = DefaultLogoSize;
            public double CoverLogo = DefaultLogoSize;
            public string Note;
            public bool Skip; // unticked in the preview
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

        /// <summary>The next batch from the Images page: draws and applies the images with no preview.</summary>
        public void CreateArt(List<Game> games, bool auto)
        {
            CreateArtCore(games, auto);
        }

        public void CreateArt(List<Game> games)
        {
            CreateArtCore(games, false);
        }

        private void CreateArtCore(List<Game> games, bool auto)
        {
            var apps = new HashSet<Guid>(Apps(Load()).Select(a => a.Id));
            games = games.Where(g => apps.Contains(g.Id)).OrderBy(g => g.Name).ToList();
            if (games.Count == 0)
            {
                Toast.Show(api, "None of these is in a category containing \"Apps (\".");
                return;
            }

            // the circuit picture is optional now: without it the gradient is the only look
            var circuit = new[] { ".png", ".jpg", ".jpeg", ".bmp" }.Select(e => Path.Combine(ArtDir, "circuit" + e)).FirstOrDefault(File.Exists);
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

                    progress.Text = "Looking for " + game.Name + "'s logo...";
                    try
                    {
                        ArtEntry entry;
                        art.Games.TryGetValue(game.Id, out entry);
                        var logo = FindLogo(game, entry);
                        if (logo == null)
                        {
                            missing.Add(game.Name + ": no logo. Save one as \"" + LogoName(game) + ".png\"");
                        }
                        else
                        {
                            var row = new ArtRow { Game = game, Status = StatusOf(game), Logo = logo, Color = entry == null ? null : entry.Color, Style = entry == null ? null : entry.Style, Look = entry == null ? null : entry.Look };
                            if (entry != null)
                            {
                                row.HeaderLogo = entry.HeaderLogo ?? DefaultLogoSize;
                                row.CoverLogo = entry.CoverLogo ?? DefaultLogoSize;
                            }


                            // drawn later, when you look at it; this only checks the logo's size
                            var picture = MediaBorders.Load(logo);
                            var size = Math.Max(picture.PixelWidth, picture.PixelHeight);
                            row.Note = size < 200 ? "logo is only " + size + "px; a bigger one would look sharper" : null;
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
            }, new GlobalProgressOptions("Looking for logos...", true) { IsIndeterminate = false });

            var small = rows.Where(r => r.Note != null).Select(r => r.Game.Name + ": " + r.Note).ToList();
            Util.WriteText(Path.Combine(ArtDir, "logos-needed.txt"), string.Join(Environment.NewLine,
                missing.Concat(small).ToArray()));
            if (auto)
            {
                if (rows.Count > 0 && DrawRest(painter, rows))
                {
                    ApplyArt(art, rows.Where(r => r.Headers != null).ToList());
                }
                else if (rows.Count == 0)
                {
                    Toast.Show(api, "No app in this batch has a logo yet.");
                }

                return;
            }

            PreviewArt(painter, art, rows, missing);
        }

        private void PreviewArt(ArtPainter painter, ArtState art, List<ArtRow> rows, List<string> missing)
        {
            var side = Dlg.Rows(new ListBox());
            var details = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var ok = new Button { Content = "Apply Ticked", Tag = Look.Primary };
            Action count = () =>
            {
                var ticked = rows.Count(r => !r.Skip);
                ok.Content = "Apply Ticked (" + ticked + ")";
                ok.IsEnabled = ticked > 0;
            };

            var ticks = new List<CheckBox>();
            var timers = new List<DispatcherTimer>(); // slider redraws still waiting
            var notes = new Dictionary<ArtRow, TextBlock>();
            foreach (var row in rows)
            {
                var current = row;
                var tick = new CheckBox { IsChecked = true, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                tick.Checked += delegate { current.Skip = false; count(); };
                tick.Unchecked += delegate { current.Skip = true; count(); };
                ticks.Add(tick);

                var name = Dlg.OneLine(row.Game.Name);
                name.VerticalAlignment = VerticalAlignment.Center;
                var note = Ui.Muted(row.Note == null ? string.Empty : "Small logo");
                note.Margin = new Thickness(8, 0, 0, 0);
                note.VerticalAlignment = VerticalAlignment.Center;
                notes[row] = note;

                var line = new DockPanel();
                DockPanel.SetDock(tick, Dock.Left);
                line.Children.Add(tick);
                DockPanel.SetDock(note, Dock.Right);
                line.Children.Add(note);
                line.Children.Add(name);
                side.Items.Add(new ListBoxItem
                {
                    Content = line,
                    Tag = row,
                    Padding = new Thickness(8, 6, 8, 6),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                });
            }

            side.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            side.SelectionChanged += delegate
            {
                var item = side.SelectedItem as ListBoxItem;
                if (item != null)
                {
                    var row = (ArtRow)item.Tag;
                    details.Content = ArtDetails(painter, row, timers, () => notes[row].Text = row.Note == null ? string.Empty : "Small logo");
                    details.ScrollToTop();
                }
            };

            // left: search, select all, the apps, the logos folder
            var search = Dlg.Field(new TextBox());
            var searchBox = Dlg.Hint(search, "Search apps...");
            searchBox.Margin = new Thickness(0, 0, 0, 9);
            search.TextChanged += delegate
            {
                foreach (ListBoxItem item in side.Items)
                {
                    item.Visibility = ((ArtRow)item.Tag).Game.Name.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0
                        ? Visibility.Visible : Visibility.Collapsed;
                }
            };

            // these act on the apps the search is showing
            Action<bool> tickShown = value =>
            {
                for (var i = 0; i < ticks.Count; i++)
                {
                    if (((ListBoxItem)side.Items[i]).Visibility == Visibility.Visible)
                    {
                        ticks[i].IsChecked = value;
                    }
                }
            };
            var all = DialogButton("Select All");
            all.Click += delegate { tickShown(true); };
            var none = DialogButton("Deselect All");
            none.Click += delegate { tickShown(false); };
            var select = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            select.Children.Add(all);
            select.Children.Add(none);

            var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            Func<UIElement> needed = () =>
            {
                var panel = new StackPanel();
                Dlg.AddGroup(panel, "Need a Logo", null, missing.Select(m => new[] { m }).ToList());
                return Dlg.Tile(panel, new Thickness(14, 12, 14, 12));
            };
            if (missing.Count > 0)
            {
                var show = DialogButton("Need a Logo (" + missing.Count + ")");
                show.Margin = new Thickness(0, 0, 0, 8);
                show.HorizontalAlignment = HorizontalAlignment.Left;
                show.Click += delegate
                {
                    side.SelectedItem = null;
                    details.Content = needed();
                };
                bottom.Children.Add(show);
            }

            var logos = DialogButton("Open Logos Folder");
            logos.Margin = new Thickness(0);
            logos.HorizontalAlignment = HorizontalAlignment.Left;
            logos.Click += delegate { OpenLogos(); };
            bottom.Children.Add(logos);

            var left = new DockPanel();
            DockPanel.SetDock(searchBox, Dock.Top);
            DockPanel.SetDock(select, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            left.Children.Add(searchBox);
            left.Children.Add(select);
            left.Children.Add(bottom);
            left.Children.Add(side);

            var tile = Dlg.Tile(left, new Thickness(12));
            tile.Width = 280;
            tile.Margin = new Thickness(0, 0, 14, 0);
            var body = new DockPanel();
            DockPanel.SetDock(tile, Dock.Left);
            body.Children.Add(tile);
            body.Children.Add(details);

            count();
            if (rows.Count > 0)
            {
                side.SelectedIndex = 0;
            }
            else
            {
                details.Content = missing.Count > 0 ? needed() : Note("Nothing to draw.");
            }

            var window = Dlg.Shell(api, "App Images", "Ticked apps get these images. The current ones are backed up first.", body, null,
                ok, new Button { Content = "Cancel", IsCancel = true });
            window.Width = Math.Min(1100, SystemParameters.WorkArea.Width * 0.95);
            window.Height = Math.Min(790, SystemParameters.WorkArea.Height * 0.9);
            window.MinWidth = 960;
            window.MinHeight = 500;
            WindowSize.Keep(window, "app-images");
            ok.Click += delegate { window.DialogResult = true; };
            var apply = window.ShowDialog() == true;
            timers.ForEach(t => t.Stop()); // nothing may draw while DrawRest does

            if (apply)
            {
                var chosen = rows.Where(r => !r.Skip).ToList();
                if (DrawRest(painter, chosen))
                {
                    ApplyArt(art, chosen.Where(r => r.Headers != null).ToList());
                }
            }
        }

        /// <summary>The right side of the artwork window: one app, drawn when you first look at it.</summary>
        private UIElement ArtDetails(ArtPainter painter, ArtRow row, List<DispatcherTimer> timers, Action drawn)
        {
            var header = Thumb(null, 314, 147);
            var cover = Thumb(null, 175, 262);
            var background = Thumb(null, 372, 120);
            var problem = Note(string.Empty);

            Action redraw = () =>
            {
                System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
                try
                {
                    Draw(painter, row);
                    header.Source = row.Headers[row.Status];
                    cover.Source = row.Cover;
                    background.Source = row.Background;
                    problem.Text = row.Note ?? string.Empty;
                    drawn();
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: couldn't draw " + row.Game.Name);
                    problem.Text = "Couldn't draw this one: " + ex.Message;
                }
                finally
                {
                    System.Windows.Input.Mouse.OverrideCursor = null;
                }
            };

            var name = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var title = Ui.Bold(row.Game.Name);
            title.FontSize = 15;
            title.Margin = new Thickness(0, 0, 10, 0);
            name.Children.Add(title);
            var tip = Ui.Muted("Click a picture to enlarge it.");
            tip.VerticalAlignment = VerticalAlignment.Bottom;
            name.Children.Add(tip);

            var look = new ComboBox { Width = 110, Margin = new Thickness(6, 0, 16, 0) };
            look.Items.Add("Gradient");
            look.Items.Add("Circuit");
            look.SelectedItem = row.Look == "Circuit" ? "Circuit" : "Gradient";
            look.SelectionChanged += delegate
            {
                row.Look = (look.SelectedItem as string) == "Circuit" ? "Circuit" : null;
                redraw();
            };

            var style = new ComboBox { Width = 130, Margin = new Thickness(6, 0, 16, 0) };
            foreach (var item in ArtPainter.Styles)
            {
                style.Items.Add(item);
            }

            style.SelectedItem = row.Style ?? ArtPainter.Styles[0];
            style.SelectionChanged += delegate
            {
                var chosen = style.SelectedItem as string;
                row.Style = chosen == ArtPainter.Styles[0] ? null : chosen;
                redraw();
            };

            // blank = the color taken from the logo; applied on Enter or when you leave the box
            var color = Dlg.Field(new TextBox { Text = row.Color ?? string.Empty });
            var colorBox = Dlg.Hint(color, "From logo");
            colorBox.Width = 104;
            colorBox.Margin = new Thickness(8, 0, 8, 0);
            var swatch = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(5) };
            swatch.BorderBrush = Tk.TileBorderBrush;
            swatch.BorderThickness = new Thickness(1);
            Action showColor = () =>
            {
                swatch.Visibility = row.Color == null ? Visibility.Collapsed : Visibility.Visible;
                swatch.Background = row.Color == null ? null : new SolidColorBrush((Color)ColorConverter.ConvertFromString(row.Color));
            };
            Action useColor = () =>
            {
                var wanted = color.Text.Trim();
                if (wanted.Length > 0 && !Regex.IsMatch(wanted, "^#[0-9A-Fa-f]{6}$"))
                {
                    color.BorderBrush = new SolidColorBrush(Ui.Bad);
                    problem.Text = "Type the color like #3A7BD5, or leave it empty to take it from the logo.";
                    return;
                }

                color.ClearValue(Control.BorderBrushProperty);
                if (wanted == (row.Color ?? string.Empty))
                {
                    return;
                }

                row.Color = wanted.Length == 0 ? null : wanted;
                showColor();
                redraw();
            };
            color.LostFocus += delegate { useColor(); };
            color.KeyDown += (sender, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter)
                {
                    useColor();
                }
            };
            showColor();

            var choices = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (painter.HasCircuit)
            {
                var lookLabel = Note("Look");
                lookLabel.VerticalAlignment = VerticalAlignment.Center;
                choices.Children.Add(lookLabel);
                choices.Children.Add(look);
            }

            var styleLabel = Note("Style");
            styleLabel.VerticalAlignment = VerticalAlignment.Center;
            var colorLabel = Note("Color");
            colorLabel.VerticalAlignment = VerticalAlignment.Center;
            choices.Children.Add(styleLabel);
            choices.Children.Add(style);
            choices.Children.Add(colorLabel);
            choices.Children.Add(colorBox);
            choices.Children.Add(swatch);

            Action<Panel, Image, string> show = (into, picture, label) =>
            {
                picture.Margin = new Thickness(0);
                picture.HorizontalAlignment = HorizontalAlignment.Left;
                into.Children.Add(picture);
                var below = Ui.Muted(label);
                below.FontSize = 11;
                below.Margin = new Thickness(0, 3, 0, 8);
                into.Children.Add(below);
            };
            var stacked = new StackPanel();
            show(stacked, header, "Header");
            show(stacked, background, "Background");
            var tall = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            show(tall, cover, "Cover");
            var pictures = new StackPanel { Orientation = Orientation.Horizontal };
            pictures.Children.Add(tall);
            pictures.Children.Add(stacked);

            // redraw once a slider has rested for a moment
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            timers.Add(timer);
            timer.Tick += delegate
            {
                timer.Stop();
                redraw();
            };
            Action later = () =>
            {
                row.Headers = null; // out of date until redrawn
                timer.Stop();
                timer.Start();
            };

            var top = new StackPanel();
            top.Children.Add(name);
            top.Children.Add(pictures);
            var panel = new StackPanel();
            panel.Children.Add(choices);
            panel.Children.Add(SizeSlider("Header Logo", row.HeaderLogo, value =>
            {
                row.HeaderLogo = value;
                later();
            }));
            panel.Children.Add(SizeSlider("Cover Logo", row.CoverLogo, value =>
            {
                row.CoverLogo = value;
                later();
            }));
            problem.Margin = new Thickness(0, 8, 0, 0);
            var page = new StackPanel();
            page.Children.Add(Dlg.Tile(top, new Thickness(14, 12, 14, 6)));
            var options = Dlg.Tile(panel, new Thickness(14, 12, 14, 12));
            options.Margin = new Thickness(0, 14, 0, 0);
            page.Children.Add(options);
            page.Children.Add(problem);
            redraw();
            return page;
        }

        /// <summary>Draws the ticked apps you never looked at. False if cancelled.</summary>
        private bool DrawRest(ArtPainter painter, List<ArtRow> rows)
        {
            var waiting = rows.Where(r => r.Headers == null).ToList();
            var failed = new List<string>();
            var cancelled = false;
            if (waiting.Count > 0)
            {
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.ProgressMaxValue = waiting.Count;
                    foreach (var row in waiting)
                    {
                        if (progress.CancelToken.IsCancellationRequested)
                        {
                            cancelled = true;
                            break;
                        }

                        progress.Text = "Drawing " + row.Game.Name + "...";
                        try
                        {
                            Draw(painter, row);
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, "Playnite Toolkit: no artwork for " + row.Game.Name);
                            failed.Add(row.Game.Name + ": " + ex.Message);
                        }

                        progress.CurrentProgressValue++;
                    }
                }, new GlobalProgressOptions("Drawing images...", true) { IsIndeterminate = false });
            }

            if (failed.Count > 0)
            {
                Dlg.Say(api, "Couldn't Draw These", string.Join("\n", failed.ToArray()));
            }

            return !cancelled;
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
            image.MouseLeftButtonUp += delegate
            {
                if (image.Source != null)
                {
                    Enlarge((BitmapSource)image.Source);
                }
            };
            return image;
        }

        /// <summary>Only a size that differs from the default is remembered.</summary>
        private static double? OwnSize(double size)
        {
            return Math.Abs(size - DefaultLogoSize) < 0.001 ? (double?)null : size;
        }

        private static UIElement SizeSlider(string label, double value, Action<double> changed)
        {
            var panel = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var name = new TextBlock { Text = label, Width = 100, VerticalAlignment = VerticalAlignment.Center };
            var percent = new TextBlock { Width = 48, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            percent.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var slider = new Slider
            {
                Minimum = 0.4,
                Maximum = 1.3,
                Value = value,
                TickFrequency = 0.05,
                IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            percent.Text = Math.Round(value * 100) + "%";
            Sliders.Attach(slider);
            slider.ValueChanged += delegate
            {
                percent.Text = Math.Round(slider.Value * 100) + "%";
                changed(slider.Value);
            };
            DockPanel.SetDock(name, Dock.Left);
            DockPanel.SetDock(percent, Dock.Right);
            panel.Children.Add(name);
            panel.Children.Add(percent);
            panel.Children.Add(slider);
            return panel;
        }

        /// <summary>One picture in a big window: up to twice its size. Click or Esc closes it.</summary>
        private void Enlarge(BitmapSource picture)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
            Look.Apply(window);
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
            var made = new List<Game>();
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

                        var type = Webp.On ? ".png" : ".jpg"; // a WebP is made from the full quality
                        var cover = Path.Combine(temp, "cover" + type);
                        var background = Path.Combine(temp, "background" + type);
                        ArtPainter.Save(row.Cover, cover);
                        ArtPainter.Save(row.Background, background);

                        var old = new[] { game.Icon, game.CoverImage, game.BackgroundImage };
                        game.Icon = api.Database.AddFile(MediaBorders.ForLibrary(HeaderFile(game.Id, row.Status), ImageKind.Icon, temp), game.Id);
                        game.CoverImage = api.Database.AddFile(MediaBorders.ForLibrary(cover, ImageKind.Cover, temp), game.Id);
                        game.BackgroundImage = api.Database.AddFile(MediaBorders.ForLibrary(background, ImageKind.Background, temp), game.Id);
                        game.Modified = DateTime.Now;
                        api.Database.Games.Update(game);
                        RemoveOld(game, old);
                        ArtMarks.SetMany(new[] { game.Id }, new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background }, true);

                        entry.Color = row.Color;
                        entry.Style = row.Style;
                        entry.Look = row.Look;
                        entry.HeaderLogo = OwnSize(row.HeaderLogo);
                        entry.CoverLogo = OwnSize(row.CoverLogo);
                        entry.Header = game.Icon;
                        entry.Status = row.Status;
                        art.Games[game.Id] = entry;
                        SaveArt(art);
                        made.Add(game);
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

            if (made.Count > 0)
            {
                ActivityLog.Add(new ActivityLog.Entry
                {
                    Kind = ActivityLog.Images,
                    Topic = "images",
                    Game = made.Count == 1 ? made[0].Id : (Guid?)null,
                    Name = made.Count == 1 ? made[0].Name : made.Count + " apps",
                    Did = "App images created",
                    Undo = ActivityLog.UndoImages,
                    Key = Guid.NewGuid().ToString("N"),
                    Ids = made.Select(g => g.Id).ToList()
                });
            }

            if (failed.Count == 0)
            {
                Toast.Show(api, "New images on " + done + " app(s).");
            }
            else
            {
                Dlg.Say(api, "Some Apps Had Problems", "New images on " + done + " app(s).\n\nProblems:\n" + string.Join("\n", failed.ToArray()));
            }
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
                var temp = Util.NewTempDir();
                try
                {
                    game.Icon = api.Database.AddFile(MediaBorders.ForLibrary(file, ImageKind.Icon, temp), game.Id);
                }
                finally
                {
                    Util.DeleteDir(temp);
                }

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

        /// <summary>A header was converted (or its original put back): it is still the one the Toolkit made.</summary>
        public void HeadersMoved(List<Tuple<Guid, string, string>> moved)
        {
            var art = LoadArt();
            var changed = false;
            foreach (var one in moved)
            {
                ArtEntry entry;
                if (art.Games.TryGetValue(one.Item1, out entry) && entry.Header == one.Item2)
                {
                    entry.Header = one.Item3;
                    changed = true;
                }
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
                Toast.Show(api, "The Toolkit hasn't made images for these.");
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
            Toast.Show(api, "Put back the earlier images on " + chosen.Count + " app(s).");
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
            // a ":" can't be in a file name, so "Name: Part" is looked up as "Name\uA789 Part" (a lookalike colon) first, then as before
            var name = LogoName(game);
            foreach (var candidate in new[] { name, Util.SafeFileName(game.Name) }.Distinct())
            {
                foreach (var extension in new[] { ".png", ".ico", ".jpg", ".jpeg", ".bmp" })
                {
                    var path = Path.Combine(LogoDir, candidate + extension);
                    if (File.Exists(path))
                    {
                        return path;
                    }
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

        /// <summary>The logo's file name without the extension; a ":" becomes the lookalike colon (U+A789).</summary>
        private static string LogoName(Game game)
        {
            return Util.SafeFileName((game.Name ?? string.Empty).Replace(':', '\uA789'));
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
                    painter.UseCircuit = row.Look == "Circuit";
                    painter.Style = row.Style;
                    painter.HeaderScale = row.HeaderLogo;
                    painter.CoverScale = row.CoverLogo;
                    var tint = row.Color != null ? (Color)ColorConverter.ConvertFromString(row.Color) : ArtPainter.Tint(logo);
                    row.Headers = Enumerable.Range(0, 4).Select(s => painter.Header(logo, tint, s)).ToArray();
                    row.Cover = painter.Cover(logo, tint, row.Game.Name);
                    row.Background = painter.Background(tint, logo);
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

            Dlg.Say(api, "Choose a File", title + ". The Toolkit keeps a copy.");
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
        // ------------------------------------------------------------ the Create App Images strip on the Images page

        private class AppJob
        {
            public bool All;      // false = only apps with no images yet
            public int Size = 100; // apps per batch
            public List<Guid> Visited = new List<Guid>(); // All Apps: the ones already done in this round
            public List<Guid> Last = new List<Guid>();    // the apps of the last batch, for Restore Last Batch
        }

        /// <summary>What the strip shows.</summary>
        public class AppImageStatus
        {
            public bool All;
            public int Size;
            public int Total;
            public int WithImages;
            public int Missing;      // no images yet and a logo to build them from
            public int Left;         // apps this job still has to do
            public int Batch;
            public int Batches;
            public int LastCount;    // apps in the last batch that can still be restored
            public List<Game> NoLogo = new List<Game>();
        }

        private AppJob LoadAppJob()
        {
            var file = Path.Combine(ArtDir, "app-images-job.json");
            try
            {
                if (File.Exists(file))
                {
                    var job = JsonConvert.DeserializeObject<AppJob>(Util.ReadText(file));
                    if (job != null)
                    {
                        if (!new[] { 50, 100, 200 }.Contains(job.Size))
                        {
                            job.Size = 100;
                        }

                        return job;
                    }
                }
            }
            catch (Exception)
            {
            }

            return new AppJob();
        }

        private void SaveAppJob(AppJob job)
        {
            Directory.CreateDirectory(ArtDir);
            Util.WriteText(Path.Combine(ArtDir, "app-images-job.json"), JsonConvert.SerializeObject(job, Formatting.Indented));
        }

        public void SetAppJob(bool? all, int? size)
        {
            var job = LoadAppJob();
            if (all.HasValue && all.Value != job.All)
            {
                job.All = all.Value;
                job.Visited.Clear();
            }

            if (size.HasValue)
            {
                job.Size = size.Value;
            }

            SaveAppJob(job);
        }

        public AppImageStatus AppImageNow()
        {
            var job = LoadAppJob();
            var art = LoadArt();
            var apps = Apps(Load()).Select(a => api.Database.Games.Get(a.Id)).Where(g => g != null).ToList();
            var result = new AppImageStatus { All = job.All, Size = job.Size, Total = apps.Count };
            result.LastCount = apps.Count(g => job.Last.Contains(g.Id) && art.Games.ContainsKey(g.Id));
            foreach (var game in apps)
            {
                if (art.Games.ContainsKey(game.Id))
                {
                    result.WithImages++;
                }
                else if (FindLogo(game, null) == null)
                {
                    result.NoLogo.Add(game);
                }
                else
                {
                    result.Missing++;
                }
            }

            if (job.All)
            {
                var seen = new HashSet<Guid>(job.Visited);
                result.Left = apps.Count(g => !seen.Contains(g.Id));
                result.Batches = Math.Max(1, (apps.Count + job.Size - 1) / job.Size);
                result.Batch = Math.Min(result.Batches, job.Visited.Count / job.Size + 1);
            }
            else
            {
                result.Left = result.Missing;
                result.Batches = Math.Max(1, (result.Missing + job.Size - 1) / job.Size);
                result.Batch = 1;
            }

            return result;
        }

        /// <summary>Builds the next batch of apps with no preview; the earlier images are backed up as usual.</summary>
        public void RunAppImageBatch()
        {
            var job = LoadAppJob();
            var art = LoadArt();
            var apps = Apps(Load()).Select(a => api.Database.Games.Get(a.Id)).Where(g => g != null)
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            List<Game> chosen;
            if (!job.All)
            {
                chosen = apps.Where(g => !art.Games.ContainsKey(g.Id) && FindLogo(g, null) != null).Take(job.Size).ToList();
            }
            else
            {
                var seen = new HashSet<Guid>(job.Visited);
                chosen = apps.Where(g => !seen.Contains(g.Id)).Take(job.Size).ToList();
                if (chosen.Count == 0)
                {
                    job.Visited.Clear(); // a finished round starts again
                    chosen = apps.Take(job.Size).ToList();
                }
            }

            if (chosen.Count == 0)
            {
                Toast.Show(api, "No app is waiting for images.");
                return;
            }

            CreateArtCore(chosen, true);
            if (job.All)
            {
                job.Visited.AddRange(chosen.Select(g => g.Id));
            }

            job.Last = chosen.Select(g => g.Id).ToList();
            SaveAppJob(job);
        }

        /// <summary>Puts back the pictures from before the last batch.</summary>
        public void RestoreLastAppBatch()
        {
            var job = LoadAppJob();
            var art = LoadArt();
            var games = job.Last.Select(id => api.Database.Games.Get(id)).Where(g => g != null && art.Games.ContainsKey(g.Id)).ToList();
            if (games.Count == 0)
            {
                Toast.Show(api, "There is no last batch to restore.");
                return;
            }

            if (Dlg.Ask(api, "Restore Last Batch", "Put back the earlier images of " + games.Count + (games.Count == 1 ? " app?" : " apps?"), "Restore", "Cancel") != 0)
            {
                return;
            }

            RestoreArt(games);
            job.Visited.RemoveAll(id => job.Last.Contains(id)); // they can be done again in this round
            job.Last.Clear();
            SaveAppJob(job);
        }

        /// <summary>The apps that can't get images yet because no logo is in the Logos folder.</summary>
        public void ShowAppsWithoutLogo()
        {
            var list = AppImageNow().NoLogo.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0)
            {
                Toast.Show(api, "Every app has a logo.");
                return;
            }

            var text = "Save a logo named like this in the Logos folder, then build again:\n\n"
                + string.Join("\n", list.Select(g => g.Name + "  \u2192  " + LogoName(g) + ".png").ToArray());
            if (Dlg.Ask(api, "Apps Without a Logo (" + list.Count + ")", text, "Open Logos Folder", "Close") == 0)
            {
                OpenLogos();
            }
        }
    }
}
