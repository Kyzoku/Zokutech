using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Convert to WebP: the tile on the Images page, the run with its comparison, the originals, and converting a picture
    /// when it is marked Done. Only pictures in Playnite's own library folder are touched.
    /// </summary>
    internal partial class MediaBorders
    {
        private const string OriginalsName = "webp-originals";
        private static readonly ImageKind[] Kinds3 = { ImageKind.Icon, ImageKind.Cover, ImageKind.Background };

        /// <summary>Told when a header got another file: game, old name, new name. The app images keep track of theirs by name.</summary>
        public Action<List<Tuple<Guid, string, string>>> HeadersMoved;

        /// <summary>One converted picture whose original is kept.</summary>
        private class Original
        {
            public Guid Game;
            public string Kind;
            public string Was;   // its name in the library before
            public string Now;   // and as WebP
            public string File;  // the kept original, below the originals folder
            public long OldSize;
            public long NewSize;
            public string Run;   // which run it was part of
        }

        private class Conversion
        {
            public Game Game;
            public ImageKind Kind;
            public string Value;
            public string Path;
            public long OldSize;
            public string File;      // the WebP, waiting in the temp folder
            public long NewSize;
            public double Difference;
            public bool Smaller;
            public bool KeepOriginal;
            public string Problem;
        }

        // ------------------------------------------------------------ loading and saving

        private static Pixels FromWebp(string path)
        {
            return Webp.Decode(File.ReadAllBytes(path));
        }

        /// <summary>A picture the way Playnite shows it (it ignores color profiles).</summary>
        private static Pixels Flat(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                return ToPixels(decoder.Frames[0]);
            }
        }

        private static Webp.Made ToWebp(Pixels picture, ImageKind kind)
        {
            var size = TargetSize(kind);
            var round = kind == ImageKind.Icon;
            var bordered = picture.Width == size.Item1 && picture.Height == size.Item2 && BorderPixels.Inspect(picture, round) == BorderState.Done;
            return Webp.Try(picture, bordered, round);
        }

        /// <summary>
        /// The file to put in the library: a WebP made from it when WebP is used and it gets smaller, otherwise the file itself.
        /// </summary>
        internal static string ForLibrary(string path, ImageKind kind, string temp)
        {
            if (!Webp.On || !Webp.CanBecome(path))
            {
                return path;
            }

            try
            {
                var made = ToWebp(Flat(path), kind);
                if (made.Bytes.Length >= new FileInfo(path).Length)
                {
                    return path;
                }

                return WriteWebp(made.Bytes, temp);
            }
            catch (Exception ex)
            {
                Util.Log("WebP: " + System.IO.Path.GetFileName(path) + " is saved as it is: " + ex.Message);
                return path;
            }
        }

        private static string WriteWebp(byte[] bytes, string temp)
        {
            Directory.CreateDirectory(temp);
            var file = System.IO.Path.Combine(temp, Guid.NewGuid().ToString("N") + ".webp");
            File.WriteAllBytes(file, bytes);
            return file;
        }

        /// <summary>Writes a finished picture: WebP when that is used, else PNG for headers (see-through corners) and JPG for the rest.</summary>
        internal static string WritePicture(Pixels picture, ImageKind kind, string temp)
        {
            if (Webp.On)
            {
                try
                {
                    var made = ToWebp(picture, kind);
                    if (!made.Lossless || kind == ImageKind.Icon)
                    {
                        return WriteWebp(made.Bytes, temp);
                    }

                    // an exact copy of a large picture takes more room than the JPG below
                }
                catch (Exception ex)
                {
                    Util.Log("WebP: couldn't make one, so it is saved the old way: " + ex.Message);
                }
            }

            var icon = kind == ImageKind.Icon;
            var path = System.IO.Path.Combine(temp, Guid.NewGuid().ToString("N") + (icon ? ".png" : ".jpg"));
            var encoder = icon ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(ToBitmap(picture)));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }

            return path;
        }

        // ------------------------------------------------------------ what there is to do

        /// <summary>The pictures marked Done that can still become WebP.</summary>
        private List<Conversion> ReadyForWebp()
        {
            var found = new List<Conversion>();
            foreach (var game in api.Database.Games.ToList())
            {
                foreach (var kind in Kinds3)
                {
                    var one = ReadyOne(game, kind);
                    if (one != null)
                    {
                        found.Add(one);
                    }
                }
            }

            return found;
        }

        private Conversion ReadyOne(Game game, ImageKind kind)
        {
            var value = Current(game, kind);
            if (string.IsNullOrEmpty(value) || !Webp.CanBecome(value) || Util.IsUrl(value) || System.IO.Path.IsPathRooted(value) ||
                !ArtMarks.IsDone(game.Id, kind) || Webp.IsKept(value))
            {
                return null;
            }

            var path = FilePath(value);
            return path == null ? null : new Conversion { Game = game, Kind = kind, Value = value, Path = path };
        }

        /// <summary>Makes the WebP in the temp folder. Nothing in the library changes.</summary>
        private static void Make(Conversion one, string temp)
        {
            try
            {
                one.OldSize = new FileInfo(one.Path).Length;
                var made = ToWebp(Flat(one.Path), one.Kind);
                one.NewSize = made.Bytes.Length;
                one.Difference = made.Difference;
                one.Smaller = one.NewSize < one.OldSize;
                if (one.Smaller)
                {
                    one.File = WriteWebp(made.Bytes, temp);
                }
            }
            catch (Exception ex)
            {
                one.Problem = ex.Message;
                Util.Log("WebP: the " + KindWord(one.Kind).ToLowerInvariant() + " of " + one.Game.Name + " stays as it is: " + ex.Message);
            }
        }

        // ------------------------------------------------------------ the originals

        private static string OriginalsFolder(string dataPath)
        {
            return System.IO.Path.Combine(dataPath, OriginalsName);
        }

        private static string ListFile(string dataPath)
        {
            return System.IO.Path.Combine(OriginalsFolder(dataPath), "list.jsonl");
        }

        private static readonly object listGate = new object();

        private List<Original> Originals()
        {
            var list = new List<Original>();
            lock (listGate)
            {
                var file = ListFile(dataPath);
                if (!File.Exists(file))
                {
                    return list;
                }

                foreach (var line in File.ReadAllLines(file))
                {
                    try
                    {
                        var one = JsonConvert.DeserializeObject<Original>(line);
                        if (one != null && one.File != null && File.Exists(System.IO.Path.Combine(OriginalsFolder(dataPath), one.File)))
                        {
                            list.Add(one);
                        }
                    }
                    catch (JsonException)
                    {
                        // a line cut off when the computer stopped
                    }
                }
            }

            return list;
        }

        /// <summary>
        /// Puts the WebP on the game: the original is copied and listed first, then the game changes, then the old file goes.
        /// Runs on the UI thread. False when the picture was changed in the meantime.
        /// </summary>
        private bool Swap(Conversion one, string run, List<Tuple<Guid, string, string>> headers)
        {
            var game = api.Database.Games.Get(one.Game.Id);
            if (game == null || Current(game, one.Kind) != one.Value || !File.Exists(one.Path))
            {
                return false;
            }

            var root = OriginalsFolder(dataPath);
            var folder = System.IO.Path.Combine(root, game.Id.ToString());
            Directory.CreateDirectory(folder);
            var kept = Util.FreePath(folder, KindWord(one.Kind), System.IO.Path.GetExtension(one.Path));
            File.Copy(one.Path, kept);
            var id = api.Database.AddFile(one.File, game.Id);
            if (string.IsNullOrEmpty(id))
            {
                File.Delete(kept);
                throw new IOException("Playnite didn't take the new file");
            }

            var line = JsonConvert.SerializeObject(new Original
            {
                Game = game.Id,
                Kind = one.Kind.ToString(),
                Was = one.Value,
                Now = id,
                File = kept.Substring(root.Length + 1),
                OldSize = one.OldSize,
                NewSize = one.NewSize,
                Run = run
            });
            lock (listGate)
            {
                File.AppendAllText(ListFile(dataPath), line + Environment.NewLine);
            }

            Give(game, one.Kind, id);
            if (one.Kind == ImageKind.Icon)
            {
                headers.Add(Tuple.Create(game.Id, one.Value, id));
            }

            DropOld(game, one.Value);
            return true;
        }

        private void Give(Game game, ImageKind kind, string id)
        {
            if (kind == ImageKind.Icon)
            {
                game.Icon = id;
            }
            else if (kind == ImageKind.Cover)
            {
                game.CoverImage = id;
            }
            else
            {
                game.BackgroundImage = id;
            }

            api.Database.Games.Update(game);
        }

        private void DropOld(Game game, string old)
        {
            if (old != game.Icon && old != game.CoverImage && old != game.BackgroundImage)
            {
                api.Database.RemoveFile(old);
            }
        }

        private static void OnScreen(Action work)
        {
            Application.Current.Dispatcher.Invoke(work);
        }

        private void TellHeaders(List<Tuple<Guid, string, string>> headers)
        {
            if (headers.Count > 0 && HeadersMoved != null)
            {
                HeadersMoved(headers);
            }
        }

        // ------------------------------------------------------------ when a picture is marked Done

        private readonly object working = new object();

        /// <summary>Converts what was just marked Done, one after another in the background.</summary>
        private void WhenDone(List<Guid> games, List<ImageKind> kinds)
        {
            if (!Webp.On)
            {
                return;
            }

            Task.Run(() =>
            {
                lock (working)
                {
                    var temp = Util.NewTempDir();
                    try
                    {
                        var run = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                        long saved = 0;
                        var count = 0;
                        var stay = new List<string>();
                        foreach (var id in games)
                        {
                            foreach (var kind in kinds)
                            {
                                Conversion one = null;
                                OnScreen(() =>
                                {
                                    var game = api.Database.Games.Get(id);
                                    one = game == null ? null : ReadyOne(game, kind);
                                });
                                if (one == null)
                                {
                                    continue;
                                }

                                Make(one, temp);
                                if (one.File == null)
                                {
                                    if (one.Problem == null)
                                    {
                                        stay.Add(one.Value);
                                    }

                                    continue;
                                }

                                OnScreen(() =>
                                {
                                    var headers = new List<Tuple<Guid, string, string>>();
                                    if (Swap(one, run, headers))
                                    {
                                        saved += one.OldSize - one.NewSize;
                                        count++;
                                        TellHeaders(headers);
                                    }
                                });
                                File.Delete(one.File);
                            }
                        }

                        Webp.Keep(stay);
                        if (count > 0)
                        {
                            Webp.AddSaved(saved);
                            Util.Log("WebP: " + count + " image(s) marked Done converted, " + Util.FormatSize(saved) + " saved");
                        }
                    }
                    catch (Exception ex)
                    {
                        Util.Log("WebP: converting after Mark Done stopped: " + ex.Message);
                    }
                    finally
                    {
                        Util.DeleteDir(temp);
                    }
                }
            });
        }

        // ------------------------------------------------------------ the run

        private void ConvertDone(bool few)
        {
            var list = ReadyForWebp();
            if (few)
            {
                var some = new HashSet<Guid>(list.GroupBy(c => c.Game.Id).OrderByDescending(g => g.Count()).ThenBy(g => g.First().Game.Name).Take(5).Select(g => g.Key));
                list = list.Where(c => some.Contains(c.Game.Id)).ToList();
            }

            if (list.Count == 0)
            {
                Toast.Show(api, "Every image marked Done is WebP already.");
                return;
            }

            var temp = Util.NewTempDir();
            try
            {
                var stopped = false;
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.ProgressMaxValue = list.Count;
                    var done = 0;
                    var large = new object(); // Playnite is a 32-bit program, so big pictures go one at a time
                    var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(3, Environment.ProcessorCount - 1)) };
                    Parallel.ForEach(list, options, (one, state) =>
                    {
                        if (progress.CancelToken.IsCancellationRequested)
                        {
                            state.Stop();
                            return;
                        }

                        if (IsLarge(one.Path))
                        {
                            lock (large)
                            {
                                Make(one, temp);
                            }
                        }
                        else
                        {
                            Make(one, temp);
                        }

                        var now = Interlocked.Increment(ref done);
                        progress.CurrentProgressValue = now;
                        progress.Text = "Making WebP copies... " + now.ToString("N0") + " of " + list.Count.ToString("N0") + "\nNothing is replaced yet.";
                    });
                    stopped = progress.CancelToken.IsCancellationRequested;
                }, new GlobalProgressOptions("Making WebP copies...", true) { IsIndeterminate = false });
                if (stopped)
                {
                    return;
                }

                var problem = list.Where(c => c.Problem != null).ToList();
                if (problem.Count == list.Count)
                {
                    Dlg.Say(api, "WebP Images Couldn't Be Made", problem[0].Problem + "\nNothing was changed. The log has the details.");
                    return;
                }

                if (!Compare(list, few))
                {
                    return;
                }

                Webp.Keep(list.Where(c => c.Problem == null && (c.KeepOriginal || !c.Smaller)).Select(c => c.Value));
                Replace(list.Where(c => c.File != null && !c.KeepOriginal).ToList());
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        private static bool IsLarge(string path)
        {
            var size = SizeOf(path);
            return size != null && (long)size[0] * size[1] > 4000000;
        }

        /// <summary>Width and height read from the start of a file, or null.</summary>
        internal static int[] SizeOf(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var head = new byte[(int)Math.Min(stream.Length, 1 << 18)];
                return ImageSize.Read(head, stream.Read(head, 0, head.Length));
            }
        }

        private void Replace(List<Conversion> list)
        {
            var run = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var headers = new List<Tuple<Guid, string, string>>();
            long saved = 0;
            var count = 0;
            var changed = 0;
            string error = null;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = list.Count;
                IDisposable update = null;
                OnScreen(() => update = api.Database.BufferedUpdate());
                try
                {
                    foreach (var one in list)
                    {
                        if (progress.CancelToken.IsCancellationRequested)
                        {
                            break;
                        }

                        OnScreen(() =>
                        {
                            if (Swap(one, run, headers))
                            {
                                count++;
                                saved += one.OldSize - one.NewSize;
                            }
                            else
                            {
                                changed++;
                            }
                        });
                        progress.CurrentProgressValue++;
                        progress.Text = "Replacing images... " + count.ToString("N0") + " of " + list.Count.ToString("N0");
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                finally
                {
                    OnScreen(() =>
                    {
                        update.Dispose();
                        TellHeaders(headers);
                    });
                }
            }, new GlobalProgressOptions("Replacing images...", true) { IsIndeterminate = false });

            Webp.AddSaved(saved);
            Util.Log("WebP: " + count + " of " + list.Count + " images converted, " + Util.FormatSize(saved) + " saved" + (changed > 0 ? ", " + changed + " had changed" : string.Empty) + (error == null ? string.Empty : ", stopped: " + error));
            if (count > 0)
            {
                ActivityLog.Add(ActivityLog.Images, "webp", null, count.ToString("N0") + (count == 1 ? " image" : " images"), "Converted to WebP, " + Util.FormatSize(saved) + " saved");
            }

            if (error != null)
            {
                Dlg.Say(api, "The Conversion Stopped", error + "\n" + count.ToString("N0") + " images were converted. The rest are unchanged, so you can start it again.");
                return;
            }

            Toast.Show(api, count.ToString("N0") + (count == 1 ? " image" : " images") + " converted, " + Util.FormatSize(saved) + " saved. The originals are kept.");
        }

        /// <summary>Old and new side by side, the most changed first. True when the images should be replaced.</summary>
        private bool Compare(List<Conversion> list, bool few)
        {
            var good = list.Where(c => c.File != null).OrderByDescending(c => c.Difference).ToList();
            // the 20 most changed, in the order of the game list
            var shown = good.Take(20).OrderBy(c => c.Game.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Game.Id).ThenBy(c => Array.IndexOf(Kinds3, c.Kind)).ToList();
            Func<Conversion, string> which = one => KindWord(one.Kind) +
                (shown.Any(o => o.Game.Id != one.Game.Id && o.Game.Name == one.Game.Name) ? " \u00B7 " + SourceName(one.Game) : string.Empty); // tells two copies apart
            var stats = new ContentControl { Focusable = false };
            var go = new Button { Tag = Look.Primary };
            Action count = () =>
            {
                var use = good.Where(c => !c.KeepOriginal).ToList();
                var before = use.Sum(c => c.OldSize);
                var after = use.Sum(c => c.NewSize);
                var row = PageParts.Stats(
                    PageParts.Stat(Util.FormatSize(before), "Now", null),
                    PageParts.Stat(Util.FormatSize(after), "As WebP", null),
                    PageParts.Stat(Util.FormatSize(before - after), "Saved (" + (before == 0 ? 0 : (before - after) * 100 / before) + "%)", Ui.Good),
                    PageParts.Stat((list.Count - use.Count).ToString("N0"), "Kept as It Is", null));
                row.Margin = new Thickness(0);
                stats.Content = row;
                go.Content = "Convert " + use.Count.ToString("N0") + (use.Count == 1 ? " Image" : " Images");
                go.IsEnabled = use.Count > 0;
            };
            count();

            Conversion now = null;
            var title = Ui.Bold(string.Empty);
            title.FontSize = 15;
            title.Margin = new Thickness(0, 0, 10, 0);
            var what = Ui.Muted(string.Empty);
            what.VerticalAlignment = VerticalAlignment.Bottom;
            var view = new Grid();
            view.ColumnDefinitions.Add(new ColumnDefinition());
            view.ColumnDefinitions.Add(new ColumnDefinition());
            var keep = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            keep.Click += delegate
            {
                now.KeepOriginal = keep.IsChecked == true;
                count();
            };

            Func<string, long, BitmapSource, FrameworkElement> pane = (name, size, picture) =>
            {
                var panel = new Grid();
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition());
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition());
                var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                head.Children.Add(Ui.Bold(name));
                var note = Ui.Muted(Util.FormatSize(size));
                note.Margin = new Thickness(8, 0, 0, 0);
                note.VerticalAlignment = VerticalAlignment.Bottom;
                head.Children.Add(note);
                panel.Children.Add(head);
                Action<BitmapSource, int> add = (source, at) =>
                {
                    var image = new Image { Source = source, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                    Grid.SetRow(image, at);
                    panel.Children.Add(image);
                };
                add(picture, 1);
                var label = Ui.Muted("Middle, Enlarged");
                label.Margin = new Thickness(0, 10, 0, 6);
                Grid.SetRow(label, 2);
                panel.Children.Add(label);
                // a piece from the middle, twice as wide as high
                var width = Math.Min(picture.PixelWidth, Math.Max(200, picture.PixelWidth / 3));
                var height = Math.Max(1, Math.Min(picture.PixelHeight, width / 2));
                add(new CroppedBitmap(picture, new Int32Rect((picture.PixelWidth - width) / 2, (picture.PixelHeight - height) / 2, width, height)), 3);
                return panel;
            };

            Action<Conversion> show = one =>
            {
                now = one;
                title.Text = one.Game.Name;
                what.Text = which(one) + " \u00B7 " + one.Difference.ToString("0.0", CultureInfo.InvariantCulture) + "% different";
                keep.IsChecked = one.KeepOriginal;
                view.Children.Clear();
                try
                {
                    var before = pane("Original", one.OldSize, ToBitmap(Flat(one.Path)));
                    before.Margin = new Thickness(0, 0, 7, 0);
                    var after = pane("WebP", one.NewSize, Load(one.File));
                    after.Margin = new Thickness(7, 0, 0, 0);
                    Grid.SetColumn(after, 1);
                    view.Children.Add(before);
                    view.Children.Add(after);
                }
                catch (Exception ex)
                {
                    Util.Log("WebP: couldn't show " + one.Game.Name + ": " + ex.Message);
                }
            };

            var rows = Dlg.Rows(new ListBox());
            rows.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            foreach (var one in shown)
            {
                var line = new DockPanel();
                var percent = Ui.Text(one.Difference.ToString("0.0", CultureInfo.InvariantCulture) + "%");
                percent.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(percent, Dock.Right);
                line.Children.Add(percent);
                var words = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                words.Children.Add(Dlg.OneLine(one.Game.Name));
                words.Children.Add(Ui.Muted(which(one)));
                line.Children.Add(words);
                rows.Items.Add(new ListBoxItem { Content = line, Tag = one, HorizontalContentAlignment = HorizontalAlignment.Stretch });
            }

            rows.SelectionChanged += delegate
            {
                var item = rows.SelectedItem as ListBoxItem;
                if (item != null)
                {
                    show((Conversion)item.Tag);
                }
            };
            Action<int> step = by =>
            {
                rows.SelectedIndex = Math.Max(0, Math.Min(rows.Items.Count - 1, rows.SelectedIndex + by));
                rows.ScrollIntoView(rows.SelectedItem);
            };
            var previous = new Button { Content = "\u25C0 Previous", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            previous.Click += delegate { step(-1); };
            var next = new Button { Content = "Next \u25B6", Padding = new Thickness(12, 4, 12, 4) };
            next.Click += delegate { step(1); };
            var steps = new StackPanel { Orientation = Orientation.Horizontal };
            steps.Children.Add(previous);
            steps.Children.Add(next);
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(steps, Dock.Right);
            top.Children.Add(steps);
            var name2 = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            name2.Children.Add(title);
            name2.Children.Add(what);
            top.Children.Add(name2);

            var keepLine = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            keepLine.Children.Add(keep);
            var keepText = Ui.Text("Keep the Original for This One");
            keepText.VerticalAlignment = VerticalAlignment.Center;
            keepLine.Children.Add(keepText);

            var right = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(keepLine, Dock.Bottom);
            right.Children.Add(top);
            right.Children.Add(keepLine);
            right.Children.Add(view);

            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            var statTile = Dlg.Tile(stats, new Thickness(16, 12, 16, 12));
            statTile.Margin = new Thickness(0, 0, 0, 14);
            Grid.SetColumnSpan(statTile, 2);
            var listTile = Dlg.Tile(rows, new Thickness(8));
            listTile.Margin = new Thickness(0, 0, 14, 0);
            Grid.SetRow(listTile, 1);
            var viewTile = Dlg.Tile(right, new Thickness(14, 12, 14, 12));
            Grid.SetRow(viewTile, 1);
            Grid.SetColumn(viewTile, 1);
            body.Children.Add(statTile);
            body.Children.Add(listTile);
            body.Children.Add(viewTile);

            var foot = Ui.Muted("Originals are kept until you delete them.");
            foot.VerticalAlignment = VerticalAlignment.Center;
            var window = Dlg.Shell(api, "Check Before Converting", good.Count.ToString("N0") + (good.Count == 1 ? " image is ready. " : " images are ready. ") +
                (good.Count > shown.Count ? "These are the 20 that changed most. " : string.Empty) + "Nothing is replaced yet.", body, foot,
                new Button { Content = "Cancel", IsCancel = true }, go);
            window.Width = 1100;
            window.Height = Math.Min(780, SystemParameters.WorkArea.Height * 0.95);
            window.ResizeMode = ResizeMode.CanResize;
            WindowSize.Keep(window, "webp-compare");
            go.Click += delegate { window.DialogResult = true; };
            if (shown.Count > 0)
            {
                rows.SelectedIndex = 0;
            }
            else
            {
                keepLine.Visibility = Visibility.Collapsed;
                title.Text = "Nothing Gets Smaller";
            }

            return window.ShowDialog() == true;
        }

        // ------------------------------------------------------------ back again, and deleting the originals

        private void RestoreOriginals()
        {
            var all = Originals();
            if (all.Count == 0)
            {
                Toast.Show(api, "There are no originals to put back.");
                return;
            }

            var newest = all.Max(o => o.Run);
            var last = all.Where(o => o.Run == newest).ToList();
            var several = last.Count < all.Count;
            var buttons = several
                ? new[] { "Cancel", "Last Run (" + last.Count.ToString("N0") + ")", "All (" + all.Count.ToString("N0") + ")" }
                : new[] { "Cancel", "Restore" };
            var answer = Dlg.Ask(api, "Put Back the Originals?", "The WebP copies are removed. Pictures you replaced since then stay as they are.", buttons);
            if (answer < 1)
            {
                return;
            }

            var chosen = several && answer == 1 ? last : all;
            var back = new HashSet<Original>();
            var headers = new List<Tuple<Guid, string, string>>();
            long lost = 0;
            string error = null;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                progress.ProgressMaxValue = chosen.Count;
                IDisposable update = null;
                OnScreen(() => update = api.Database.BufferedUpdate());
                try
                {
                    foreach (var each in chosen)
                    {
                        var one = each;
                        if (progress.CancelToken.IsCancellationRequested)
                        {
                            break;
                        }

                        OnScreen(() =>
                        {
                            var kind = (ImageKind)Enum.Parse(typeof(ImageKind), one.Kind);
                            var game = api.Database.Games.Get(one.Game);
                            if (game == null || Current(game, kind) != one.Now)
                            {
                                return;
                            }

                            var id = api.Database.AddFile(System.IO.Path.Combine(OriginalsFolder(dataPath), one.File), game.Id);
                            if (string.IsNullOrEmpty(id))
                            {
                                throw new IOException("Playnite didn't take the file");
                            }

                            Give(game, kind, id);
                            DropOld(game, one.Now);
                            if (kind == ImageKind.Icon)
                            {
                                headers.Add(Tuple.Create(game.Id, one.Now, id));
                            }

                            back.Add(one);
                            lost += one.OldSize - one.NewSize;
                        });
                        progress.CurrentProgressValue++;
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                finally
                {
                    OnScreen(() =>
                    {
                        update.Dispose();
                        TellHeaders(headers);
                    });
                }
            }, new GlobalProgressOptions("Putting back the originals...", true) { IsIndeterminate = false });

            Forget(back);
            Webp.AddSaved(-lost);
            Util.Log("WebP: " + back.Count + " of " + chosen.Count + " originals put back" + (error == null ? string.Empty : ", stopped: " + error));
            if (error != null)
            {
                Dlg.Say(api, "Not Everything Was Put Back", error + "\n" + back.Count.ToString("N0") + " originals are back. You can start it again for the rest.");
                return;
            }

            var other = chosen.Count - back.Count;
            Toast.Show(api, back.Count.ToString("N0") + (back.Count == 1 ? " original is" : " originals are") + " back." + (other > 0 ? " " + other.ToString("N0") + " had been changed since." : string.Empty));
        }

        /// <summary>Takes originals that are back in the library off the list and deletes their copies.</summary>
        private void Forget(HashSet<Original> gone)
        {
            if (gone.Count == 0)
            {
                return;
            }

            var files = new HashSet<string>(gone.Select(g => g.File), StringComparer.OrdinalIgnoreCase);
            var left = Originals().Where(o => !files.Contains(o.File)).Select(o => JsonConvert.SerializeObject(o)).ToArray();
            lock (listGate)
            {
                Util.WriteText(ListFile(dataPath), string.Concat(left.Select(l => l + Environment.NewLine).ToArray()));
            }

            foreach (var file in files)
            {
                try
                {
                    var path = System.IO.Path.Combine(OriginalsFolder(dataPath), file);
                    File.Delete(path);
                    if (!Directory.EnumerateFileSystemEntries(System.IO.Path.GetDirectoryName(path)).Any())
                    {
                        Directory.Delete(System.IO.Path.GetDirectoryName(path));
                    }
                }
                catch (IOException ex)
                {
                    Util.Log("WebP: couldn't delete " + file + ": " + ex.Message);
                }
            }
        }

        public class Stored
        {
            public int Count;
            public long Size;
            public DateTime Oldest;
            public string Folder;
        }

        /// <summary>The kept originals, for the Images and Cleanup pages.</summary>
        public Stored StoredOriginals()
        {
            var stored = new Stored { Folder = OriginalsFolder(dataPath), Oldest = DateTime.Now };
            if (Directory.Exists(stored.Folder))
            {
                foreach (var file in new DirectoryInfo(stored.Folder).GetFiles("*", SearchOption.AllDirectories).Where(f => f.Extension != ".jsonl"))
                {
                    stored.Count++;
                    stored.Size += file.Length;
                    stored.Oldest = file.Directory.CreationTime < stored.Oldest ? file.Directory.CreationTime : stored.Oldest;
                }
            }

            return stored;
        }

        public void DeleteOriginals()
        {
            var stored = StoredOriginals();
            if (stored.Count == 0)
            {
                Toast.Show(api, "There are no originals to delete.");
                return;
            }

            if (Dlg.Ask(api, "Delete " + stored.Count.ToString("N0") + (stored.Count == 1 ? " Original?" : " Originals?"),
                    "The WebP images stay. The originals (" + Util.FormatSize(stored.Size) + ") go to the Recycle Bin, and Restore Originals can't put them back any more.",
                    "Cancel", "Delete Originals") != 1)
            {
                return;
            }

            try
            {
                lock (listGate)
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(stored.Folder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }

                Util.Log("WebP: " + stored.Count + " originals deleted, " + Util.FormatSize(stored.Size));
                ActivityLog.Add(ActivityLog.Backups, "cleanup", null, "Originals From Before WebP", Util.FormatSize(stored.Size) + " cleared");
                Toast.Show(api, "The originals are in the Recycle Bin.");
            }
            catch (Exception ex)
            {
                Util.Log("WebP: couldn't delete the originals: " + ex.Message);
                Dlg.Say(api, "The Originals Weren't Deleted", ex.Message);
            }
        }

        // ------------------------------------------------------------ the tile on the Images page

        public UIElement WebpTile(Action<ToolEntry> pick, Action rebuild)
        {
            var ready = ReadyForWebp().Count;
            var already = api.Database.Games.Sum(g => Kinds3.Count(k => Webp.Named(Current(g, k))));
            var stored = StoredOriginals();
            var inside = new StackPanel();
            inside.Children.Add(PageParts.Stats(
                PageParts.Stat(ready.ToString("N0"), "Ready to Convert", null),
                PageParts.Stat(already.ToString("N0"), "Already WebP", null),
                PageParts.Stat(Util.FormatSize(Webp.Saved), "Saved So Far", Webp.Saved > 0 ? Ui.Good : (Color?)null),
                PageParts.Stat(Util.FormatSize(stored.Size), "Originals Kept", null)));

            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var on = Dlg.Switch(new CheckBox { IsChecked = Webp.On, VerticalAlignment = VerticalAlignment.Center });
            on.Click += delegate
            {
                Webp.On = on.IsChecked == true;
                Util.Log("WebP: from now on " + (Webp.On ? "on" : "off"));
            };
            line.Children.Add(on);
            var words = Ui.Text("Use WebP From Now On");
            words.Margin = new Thickness(8, 0, 10, 0);
            words.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(words);
            var help = Ui.Muted("New images, and older ones when you mark them Done.");
            help.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(help);
            inside.Children.Add(line);

            Func<string, Action, Action> run = (name, work) => () => pick(new ToolEntry("Images", name, string.Empty, work));
            var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            var start = Ui.Button("Convert Done Images...", run("Convert Done Images", () => ConvertDone(false)));
            start.Tag = Look.Primary;
            start.Padding = new Thickness(18, 6, 18, 6);
            start.IsEnabled = ready > 0;
            buttons.Children.Add(start);
            var test = Ui.Button("Try 5 Games First...", run("Try 5 Games First", () => ConvertDone(true)));
            test.Padding = new Thickness(14, 6, 14, 6);
            test.IsEnabled = ready > 0;
            buttons.Children.Add(test);
            var more = PageParts.More(new[]
            {
                Tuple.Create("Restore Originals...", run("Restore Originals", RestoreOriginals), (string)null),
                Tuple.Create("Delete Originals (" + Util.FormatSize(stored.Size) + ")...", run("Delete Originals", DeleteOriginals), (string)null)
            });
            more.IsEnabled = stored.Count > 0;
            buttons.Children.Add(more);
            inside.Children.Add(buttons);

            return PageParts.Card("Convert to WebP", "Much smaller files that look the same. Only images marked Done.", inside);
        }
    }
}
