using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>The Get Images review: the games on the left; the picture, what it replaces and the picture strip on the right.</summary>
    internal partial class MediaBorders
    {
        /// <summary>A small Toolkit question window; true if the main button was clicked.</summary>
        private bool Confirm(string heading, string subtitle, UIElement body, string okText)
        {
            var ok = new Button { Content = okText, Tag = Look.Primary, IsDefault = true };
            var window = Dlg.Shell(api, heading, subtitle, body, null, ok, new Button { Content = "Cancel", IsCancel = true });
            ok.Click += delegate { window.DialogResult = true; };
            window.Width = 480;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            return window.ShowDialog() == true;
        }

        private static string BoxText(Proposal item)
        {
            return KindName(item.Kind) + (item.File == null ? " (nothing found)" : item.Built ? " (built)" : string.Empty);
        }

        private bool Review(List<Proposal> found, string temp, bool replace)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var root = new DockPanel { Margin = new Thickness(14) };
            Dlg.Dress(root);

            // one entry per game on the left, with a tick for each picture
            var groups = found.GroupBy(p => p.Game.Id).Select(g => g.OrderBy(p => p.Kind).ToList())
                .OrderBy(g => g[0].Game.Name, StringComparer.OrdinalIgnoreCase).ToList();

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var note = Ui.Muted("Reviewing " + found.Count + (found.Count == 1 ? " image" : " images") + " for " + groups.Count + (groups.Count == 1 ? " game" : " games") +
                (replace ? ". Tick the ones to replace." : ". A new pick is ticked for you."));
            note.VerticalAlignment = VerticalAlignment.Center;
            note.Margin = new Thickness(14, 0, 0, 0);
            DockPanel.SetDock(note, Dock.Right);
            top.Children.Add(note);
            var heading = Ui.Text(string.Empty);
            heading.FontSize = 18;
            heading.FontWeight = FontWeights.SemiBold;
            heading.TextWrapping = TextWrapping.NoWrap;
            heading.TextTrimming = TextTrimming.CharacterEllipsis;
            top.Children.Add(heading);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var ok = new Button { Tag = Look.Primary, Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(15, 5, 15, 5) };
            ok.Click += delegate { window.DialogResult = true; };
            cancel.Click += delegate { window.Close(); };
            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            foot.Children.Add(ok);
            foot.Children.Add(cancel);
            DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(foot);

            var gameList = Dlg.Rows(new ListBox());
            gameList.ItemContainerStyle = EditorParts.GameRowStyle();
            gameList.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            var tiles = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = 3, Margin = new Thickness(0, 0, -14, 0) };
            var pictures = new Border();
            var stripHost = new Border();

            Proposal shown = null;
            var strips = new Dictionary<Proposal, PictureStrip>(); // of the game that is open
            var refresh = new Dictionary<Proposal, Action>(); // redraws a picture's tile
            var closing = false;

            // the search starts a moment after a picture is shown, so walking through the list doesn't load everything
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            later.Tick += delegate
            {
                later.Stop();
                PictureStrip strip;
                if (!closing && shown != null && strips.TryGetValue(shown, out strip))
                {
                    strip.Start(0);
                }
            };

            Action showPictures = null;
            // a picture chosen for "item": prepared, ticked and shown
            Action<Proposal, string, string, bool> take = (item, path, origin, builder) =>
            {
                try
                {
                    FromFile(item, path, origin, temp);
                    if (!builder)
                    {
                        item.Built = false; // a ready-made picture took its place
                    }

                    item.Box.Content = BoxText(item);
                    item.Box.IsEnabled = true;
                    item.Box.IsChecked = true;
                    Action redraw;
                    if (refresh.TryGetValue(item, out redraw))
                    {
                        redraw();
                    }

                    if (item == shown)
                    {
                        showPictures();
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Get Images review: " + ex.Message);
                    api.Dialogs.ShowErrorMessage("Couldn't use that picture.\n\n" + ex.Message, Title);
                }
            };

            Action<Proposal> build = item =>
            {
                var cover = item.Kind == ImageKind.Cover;
                var folder = System.IO.Path.Combine(temp, cover ? "edited-cover" : "edited-header");
                Directory.CreateDirectory(folder);
                string path;
                try
                {
                    if (item.Built)
                    {
                        // the same pictures it was built from
                        var start = new BuilderStart { Logo = Load(item.Logo), Spot = item.Spot };
                        path = HeaderBuilder.Build(api, sources, item.Game, Load(item.Back), folder, cover, start);
                    }
                    else
                    {
                        BitmapSource back = null;
                        if (!cover) // a wide background makes a poor cover, so you pick one in the builder
                        {
                            // the new background in this review, else the game's own
                            var newBack = found.FirstOrDefault(p => p.Game.Id == item.Game.Id && p.Kind == ImageKind.Background && p.File != null);
                            back = BuilderBackground(newBack != null ? newBack.File : FilePath(item.Game.BackgroundImage));
                        }

                        path = HeaderBuilder.Build(api, sources, item.Game, back, folder, cover);
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Get Images review: the builder failed: " + ex.Message);
                    api.Dialogs.ShowErrorMessage("Couldn't build that picture.\n\n" + ex.Message, Title);
                    return;
                }

                if (path != null)
                {
                    PictureStrip strip;
                    if (strips.TryGetValue(item, out strip))
                    {
                        strip.Unmark(0);
                    }

                    take(item, path, "Made in the builder", true);
                }
            };

            Func<string, string, BitmapSource, string, FrameworkElement> pane = (title, detail, picture, none) =>
            {
                var box = new DockPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 9) };
                head.Children.Add(Ui.Bold(title));
                if (!string.IsNullOrEmpty(detail))
                {
                    var from = Ui.Muted(detail);
                    from.TextWrapping = TextWrapping.NoWrap;
                    from.TextTrimming = TextTrimming.CharacterEllipsis;
                    from.Margin = new Thickness(9, 0, 0, 0);
                    from.VerticalAlignment = VerticalAlignment.Center;
                    head.Children.Add(from);
                }

                DockPanel.SetDock(head, Dock.Top);
                box.Children.Add(head);
                if (picture == null)
                {
                    var word = Ui.Muted(none);
                    word.HorizontalAlignment = HorizontalAlignment.Center;
                    word.VerticalAlignment = VerticalAlignment.Center;
                    box.Children.Add(new Border { Background = Tk.TileBrush, BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = word });
                }
                else
                {
                    var image = new Image { Source = picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                    box.Children.Add(image);
                }

                return box;
            };
            Func<string, BitmapSource> read = path =>
            {
                try
                {
                    return path == null ? null : Load(path);
                }
                catch (Exception ex)
                {
                    Util.Log("Get Images review: couldn't read " + path + ": " + ex.Message);
                    return null;
                }
            };

            showPictures = () =>
            {
                var item = shown;
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.RowDefinitions.Add(new RowDefinition());
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var now = pane("Current", null, read(FilePath(Current(item.Game, item.Kind))), "No " + KindName(item.Kind) + " Yet");
                var fresh = pane("New", item.Origin, read(item.File), "Nothing Found");
                Grid.SetColumn(fresh, 2);
                grid.Children.Add(now);
                grid.Children.Add(fresh);

                var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0), MinHeight = 30 };
                if (item.Kind != ImageKind.Background)
                {
                    var button = new Button { Content = "Build with Logo...", Padding = new Thickness(12, 5, 12, 5) };
                    button.Click += delegate { build(item); };
                    DockPanel.SetDock(button, Dock.Right);
                    bottom.Children.Add(button);
                }

                var hint = Ui.Muted(item.File == null ? "Pick one below" + (item.Kind == ImageKind.Background ? "." : ", or build one.")
                    : item.Built && item.Box.IsChecked != true ? "Built headers start unticked. Tick it, adjust it, or pick another below."
                    : "Pick another below if you like it better.");
                hint.MaxWidth = 900;
                hint.VerticalAlignment = VerticalAlignment.Center;
                bottom.Children.Add(hint);
                Grid.SetRow(bottom, 1);
                Grid.SetColumnSpan(bottom, 3);
                grid.Children.Add(bottom);
                pictures.Child = Dlg.Tile(grid, new Thickness(14, 12, 14, 12));
            };

            Action<Proposal> show = item =>
            {
                shown = item;
                PictureStrip strip;
                if (!strips.TryGetValue(item, out strip))
                {
                    var folder = System.IO.Path.Combine(temp, "picked");
                    Directory.CreateDirectory(folder);
                    strip = new PictureStrip(api, sources, item.Game, folder, false,
                        new List<StripTab> { HeaderBuilder.ReadyMade(sources, item.Kind, (path, from) => take(item, path, from, false)) }, true);
                    strips[item] = strip;
                }

                stripHost.Child = strip.Root;
                showPictures();
                later.Stop();
                later.Start();
            };

            var tileStyle = EditorParts.TileStyle();
            Action<List<Proposal>, Proposal> openGame = (group, first) =>
            {
                foreach (var old in strips.Values)
                {
                    old.Close(); // also lets go of its downloads
                }

                strips.Clear();
                refresh.Clear();
                tiles.Children.Clear();
                heading.Text = group[0].Game.Name;
                foreach (var one in group)
                {
                    var item = one;
                    var thumb = new Image { Stretch = Stretch.Uniform };
                    RenderOptions.SetBitmapScalingMode(thumb, BitmapScalingMode.HighQuality);
                    var pill = new ContentControl { Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 0) };
                    var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    words.Children.Add(Ui.Bold(KindName(item.Kind)));
                    words.Children.Add(pill);
                    var inside = new DockPanel();
                    var frame = new Border { Width = 84, Height = 38, Margin = new Thickness(0, 0, 10, 0), Child = thumb };
                    DockPanel.SetDock(frame, Dock.Left);
                    inside.Children.Add(frame);
                    inside.Children.Add(words);
                    var tile = new RadioButton { Style = tileStyle, Content = inside, Tag = item, IsChecked = item == first };
                    Action redraw = () =>
                    {
                        thumb.Source = item.After ?? item.Before;
                        pill.Content = EditorParts.Pill(item.File == null ? "Nothing Found" : item.Built ? "Built" : "New", item.File == null ? 0 : item.Built ? 2 : 1);
                    };
                    redraw();
                    refresh[item] = redraw;
                    tile.Checked += delegate { show(item); };
                    tiles.Children.Add(tile);
                }

                show(first);
            };

            Proposal wanted = null; // the picture whose tick was clicked, opened together with its game
            foreach (var one in groups)
            {
                var group = one;
                var entry = new StackPanel();
                var name = Ui.Text(group[0].Game.Name);
                name.FontWeight = FontWeights.SemiBold;
                entry.Children.Add(name);
                var row = new ListBoxItem { Content = entry, Tag = group };
                foreach (var each in group)
                {
                    var item = each;
                    item.Box = new CheckBox
                    {
                        Content = BoxText(item),
                        IsChecked = !replace && item.File != null && !item.Built,
                        IsEnabled = item.File != null,
                        Margin = new Thickness(4, 6, 0, 0)
                    };
                    item.Box.Click += delegate
                    {
                        if (row.IsSelected)
                        {
                            var tile = tiles.Children.OfType<RadioButton>().FirstOrDefault(t => t.Tag == item);
                            if (tile != null)
                            {
                                tile.IsChecked = true;
                            }

                            if (shown == item)
                            {
                                showPictures(); // the hint depends on the tick
                            }

                            return;
                        }

                        wanted = item;
                        row.IsSelected = true;
                        wanted = null;
                    };
                    entry.Children.Add(item.Box);
                }

                gameList.Items.Add(row);
            }

            gameList.SelectionChanged += delegate
            {
                var picked = gameList.SelectedItem as ListBoxItem;
                if (picked != null)
                {
                    var group = (List<Proposal>)picked.Tag;
                    // the first one that needs a look, else the first
                    openGame(group, wanted ?? group.FirstOrDefault(p => p.File == null || p.Built) ?? group[0]);
                }
            };

            // the count and All / None above the list
            var allBoxes = found.Select(p => p.Box).ToList();
            var tally = Ui.Muted(string.Empty);
            tally.VerticalAlignment = VerticalAlignment.Center;
            ListTools.Track(allBoxes, tally, ok, "Save Ticked");
            var left = new DockPanel();
            var bar = EditorParts.TickBar(tally, allBoxes);
            DockPanel.SetDock(bar, Dock.Top);
            left.Children.Add(bar);
            left.Children.Add(gameList);

            var right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star), MinHeight = 190 });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 170 });
            pictures.Margin = new Thickness(0, 14, 0, 14);
            Grid.SetRow(pictures, 1);
            Grid.SetRow(stripHost, 2);
            right.Children.Add(tiles);
            right.Children.Add(pictures);
            right.Children.Add(stripHost);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(282) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            var listTile = Dlg.Tile(left, new Thickness(8, 10, 8, 8));
            listTile.Margin = new Thickness(0, 0, 14, 0);
            Grid.SetColumn(right, 1);
            body.Children.Add(listTile);
            body.Children.Add(right);
            root.Children.Add(body);

            // pictures copied or dragged from the browser go to the picture that is open
            var pasted = System.IO.Path.Combine(temp, "Pasted");
            Action<string> use = path =>
            {
                if (shown != null)
                {
                    PictureStrip strip;
                    if (strips.TryGetValue(shown, out strip))
                    {
                        strip.Unmark(0);
                    }

                    take(shown, path, path.StartsWith(pasted, StringComparison.OrdinalIgnoreCase) ? "Pasted picture" : System.IO.Path.GetFileName(path), false);
                }
            };
            Action<string> problem = text => api.Dialogs.ShowMessage(text, Title);
            ImageInput.AllowDrop(root, pasted, use, problem);
            ImageInput.AllowPaste(root, pasted, use, problem);

            // Cancel, Esc and the X all come through here: don't lose a long review to one click
            window.Closing += (s, e) =>
            {
                if (window.DialogResult != true && Dlg.Ask(api, "Close Without Saving?", "Your choices in this review will be lost.", "Close Anyway", "Keep Reviewing") != 0)
                {
                    e.Cancel = true;
                }
            };
            window.Closed += delegate
            {
                closing = true;
                later.Stop();
                foreach (var strip in strips.Values)
                {
                    strip.Close();
                }
            };

            if (gameList.Items.Count > 0)
            {
                gameList.SelectedIndex = 0;
            }

            window.Title = "Get Images";
            window.Content = root;
            window.SizeToContent = SizeToContent.Manual;
            window.ResizeMode = ResizeMode.CanResize;
            var screen = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(980, screen.Width - 40);
            window.MinHeight = Math.Min(620, screen.Height - 40);
            window.Width = Math.Min(1240, screen.Width - 40);
            window.Height = Math.Min(880, screen.Height - 40);
            WindowSize.Keep(window, "get-images-review-8");
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Util.Log("Get Images review: " + found.Count + " images, " + groups.Count + " games");
            return window.ShowDialog() == true;
        }
    }
}
