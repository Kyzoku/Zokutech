using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>The Recent Activity page: what changed, newest first, with Undo where a backup still exists.</summary>
    internal class ActivityPage
    {
        public const string Name = "Recent Activity";
        private const string All = "All";
        private const string Problems = "Problems";
        private const int Step = 200; // lines drawn at once; Show More adds the next ones

        private static readonly string[] Filters = { All, ActivityLog.Apps, ActivityLog.Games, ActivityLog.Images, ActivityLog.Metadata, ActivityLog.Backups, Problems };
        private static readonly double[] Widths = { 92, 230, 0, 100, 130 };

        // kept while Playnite runs, so the page looks the same after an undo
        private static string filter = All;
        private static string wanted = string.Empty;
        private static int shown = Step;
        private static double scrolled;

        private readonly IPlayniteAPI api;
        private readonly AppUpdates updates;
        private readonly ClaudeEdits claude;
        private readonly Action openOwned;
        private readonly Action openReport;

        /// <summary>One line of the page: a change, or several of the same run.</summary>
        private class Line
        {
            public List<ActivityLog.Entry> Parts;

            public ActivityLog.Entry First
            {
                get { return Parts[0]; }
            }

            public bool Open
            {
                get { return First.Bad && !First.Solved; }
            }
        }

        public ActivityPage(IPlayniteAPI api, AppUpdates updates, ClaudeEdits claude, Action openOwned, Action openReport)
        {
            this.api = api;
            this.updates = updates;
            this.claude = claude;
            this.openOwned = openOwned;
            this.openReport = openReport;
        }

        // ------------------------------------------------------------ what there is to show

        private static List<Line> Lines(List<ActivityLog.Entry> entries)
        {
            var lines = new List<Line>();
            var runs = new Dictionary<string, Line>();
            foreach (var entry in entries)
            {
                // a problem, or a change with nothing beside it, is a line of its own
                var key = entry.Batch == null || entry.Bad || !entry.Game.HasValue ? null : entry.Batch + "|" + entry.Kind + "|" + entry.Topic + "|" + entry.At.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                Line line;
                if (key != null && runs.TryGetValue(key, out line))
                {
                    line.Parts.Add(entry);
                    continue;
                }

                line = new Line { Parts = new List<ActivityLog.Entry> { entry } };
                lines.Add(line);
                if (key != null)
                {
                    runs[key] = line;
                }
            }

            foreach (var line in lines.Where(l => l.Parts.Count > 1))
            {
                line.Parts = line.Parts.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }

            return lines;
        }

        /// <summary>The changes that can be taken back now: their backup exists and nothing newer is on top of them.</summary>
        private HashSet<ActivityLog.Entry> Undoable(List<ActivityLog.Entry> entries)
        {
            var can = new HashSet<ActivityLog.Entry>();
            var apps = new HashSet<Guid>();
            var pictures = updates.AppsWithEarlierImages();
            foreach (var entry in entries.Where(e => e.Undo != null && !e.Undone)) // newest first
            {
                if (entry.Undo == ActivityLog.UndoPortable && entry.Game.HasValue && updates.HasPortableBackup(entry.Key) && apps.Add(entry.Game.Value))
                {
                    can.Add(entry);
                }
                else if (entry.Undo == ActivityLog.UndoClaude && claude.IsLastBackup(entry.Key))
                {
                    can.Add(entry);
                }
                else if (entry.Undo == ActivityLog.UndoImages && entry.Ids != null)
                {
                    var mine = entry.Ids.Where(pictures.Contains).ToList();
                    if (mine.Count > 0)
                    {
                        can.Add(entry);
                        pictures.ExceptWith(mine); // an older line can't take these back any more
                    }
                }
            }

            return can;
        }

        private void Undo(ActivityLog.Entry entry)
        {
            if (entry.Undo == ActivityLog.UndoClaude)
            {
                claude.Undo();
            }
            else if (entry.Undo == ActivityLog.UndoImages)
            {
                updates.UndoImages(entry);
            }
            else
            {
                var game = api.Database.Games.Get(entry.Game.Value);
                if (game == null)
                {
                    Dlg.Say(api, "Can't Undo", entry.Name + " isn't in the library any more.");
                    return;
                }

                updates.UndoPortable(new List<Playnite.SDK.Models.Game> { game });
            }
        }

        private static string Names(IList<ActivityLog.Entry> parts)
        {
            var names = parts.Select(p => p.Name).Distinct().ToList();
            return names.Count == 1 ? names[0]
                : names.Count <= 6 ? string.Join(", ", names.Take(names.Count - 1).ToArray()) + " and " + names[names.Count - 1]
                : string.Join(", ", names.Take(5).ToArray()) + " and " + (names.Count - 5) + " more";
        }

        private static string Title(Line line)
        {
            var count = line.Parts.Count;
            return count == 1 ? line.First.Name : count.ToString("N0") + (line.First.Kind == ActivityLog.Apps ? " apps" : " games");
        }

        private static string Summary(Line line)
        {
            if (line.Parts.Count == 1)
            {
                return line.First.Text;
            }

            var did = line.Parts.Select(p => p.Did).Distinct().ToList();
            var names = Names(line.Parts);
            return did.Count > 1 ? names : did[0] == "Updated" ? "Updated " + names : did[0].TrimEnd(':') + ": " + names;
        }

        // ------------------------------------------------------------ drawing

        private static Grid Cells(params UIElement[] cells)
        {
            var grid = new Grid();
            for (var i = 0; i < Widths.Length; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Widths[i] > 0 ? new GridLength(Widths[i]) : new GridLength(1, GridUnitType.Star) });
                var cell = i < cells.Length ? cells[i] as FrameworkElement : null;
                if (cell == null)
                {
                    continue;
                }

                cell.VerticalAlignment = VerticalAlignment.Center;
                cell.Margin = new Thickness(0, 0, i == Widths.Length - 1 ? 0 : 12, 0);
                Grid.SetColumn(cell, i);
                grid.Children.Add(cell);
            }

            return grid;
        }

        /// <summary>What happened; the old version is softer than the new one, and an open problem has the warning color.</summary>
        private static TextBlock Details(ActivityLog.Entry entry)
        {
            var text = Dlg.OneLine(entry.Text, entry.Solved);
            if (entry.Bad && !entry.Solved)
            {
                text.Foreground = new SolidColorBrush(Ui.Warn);
            }
            else if (!string.IsNullOrEmpty(entry.From) && !string.IsNullOrEmpty(entry.To))
            {
                text.Inlines.Clear();
                text.Inlines.Add(new Run((entry.Did ?? string.Empty) + " "));
                text.Inlines.Add(new Run(entry.From) { Foreground = Tk.MutedBrush });
                text.Inlines.Add(new Run(" \u2192 " + entry.To));
            }

            return text;
        }

        private static Button Small(string text, Action click)
        {
            var button = new Button { Content = text, Padding = new Thickness(11, 3, 11, 3), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += delegate { click(); };
            return button;
        }

        private static TextBlock Undone()
        {
            var text = Ui.Muted("Undone");
            text.HorizontalAlignment = HorizontalAlignment.Left;
            return text;
        }

        public UIElement View(Action<ToolEntry> pick)
        {
            var entries = ActivityLog.List();
            var lines = Lines(entries);
            var can = Undoable(entries);
            var newestReport = entries.FirstOrDefault(e => e.Topic == "guides");
            Action<string, Action> run = (text, action) => pick(new ToolEntry(Name, text, string.Empty, action));

            var rows = new StackPanel();
            var scroll = PageParts.Scroll(rows);
            var chips = new List<Button>();
            var help = Ui.Muted(string.Empty);
            help.MaxWidth = double.PositiveInfinity;
            help.VerticalAlignment = VerticalAlignment.Center;
            var search = new TextBox { Width = 210, Padding = new Thickness(8, 5, 8, 5), FontSize = 12, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Text = wanted };

            Func<Line, UIElement> button = line =>
            {
                var entry = line.First;
                if (line.Parts.Count > 1)
                {
                    return Small("Show", () => run("Show " + Title(line), () => ShowRun(line)));
                }

                if (entry.Undone)
                {
                    return Undone();
                }

                if (can.Contains(entry))
                {
                    return Small("Undo...", () => run("Undo " + entry.Name, () => Undo(entry)));
                }

                if (line.Open)
                {
                    if (entry.Topic == "upload")
                    {
                        return Small("Open Page", openOwned);
                    }

                    var app = entry.Game.HasValue ? api.Database.Games.Get(entry.Game.Value) : null;
                    return app == null ? null : Small("Open App", () => run("App: " + app.Name, () => updates.OpenApp(app)));
                }

                if (entry == newestReport)
                {
                    return Small("Last Report", () => run("Show Last Report", openReport));
                }

                if (entry.Folder != null && Directory.Exists(entry.Folder))
                {
                    return Small("Open Folder", () => Process.Start("explorer.exe", "\"" + entry.Folder + "\""));
                }

                return null;
            };

            Func<Line, UIElement> title = line =>
            {
                var entry = line.First;
                var game = line.Parts.Count == 1 && entry.Game.HasValue ? api.Database.Games.Get(entry.Game.Value) : null;
                if (game == null)
                {
                    return Dlg.OneLine(Title(line));
                }

                if (updates.IsAppEntry(game))
                {
                    return AppUpdates.NameLink(entry.Name, () => run("App: " + game.Name, () => updates.OpenApp(game)));
                }

                // a game has no window here: Playnite shows it, so this window makes way
                var link = AppUpdates.NameLink(entry.Name, () => pick(new ToolEntry(Name, "Go to " + game.Name, string.Empty, () =>
                {
                    api.MainView.SwitchToLibraryView();
                    api.MainView.SelectGame(game.Id);
                }) { StayClosed = true }));
                link.ToolTip = "Show " + entry.Name + " in Playnite";
                return link;
            };

            Action fill = null;
            fill = () =>
            {
                rows.Children.Clear();
                for (var i = 0; i < chips.Count; i++)
                {
                    chips[i].Tag = Filters[i] == filter ? Look.Selected : null;
                }

                help.Text = filter == Problems ? "Updates, backups and uploads that failed or are waiting." : "Kept for " + ActivityLog.KeepDays + " days. Undo is there while its backup exists.";
                var text = wanted.Trim();
                var found = lines.Where(l => filter == All || (filter == Problems ? l.Open : l.First.Kind == filter))
                    .Where(l => text.Length == 0 || l.Parts.Any(p => Has(p.Name, text) || Has(p.Text, text))).ToList();
                if (found.Count == 0)
                {
                    var none = Ui.Muted(lines.Count == 0 ? "Nothing yet. Changes are listed from now on." : text.Length > 0 ? "Nothing found." : filter == Problems ? "No problems." : "Nothing here.");
                    none.Margin = new Thickness(0, 12, 0, 12);
                    rows.Children.Add(none);
                    return;
                }

                var day = DateTime.MinValue;
                var first = true;
                foreach (var line in found.Take(shown))
                {
                    var at = line.First.At;
                    if (at.Date != day)
                    {
                        day = at.Date;
                        first = true;
                        rows.Children.Add(DayTitle(day, found.Count(l => l.First.At.Date == day)));
                    }

                    var row = Cells(Dlg.OneLine(at.ToString("t", CultureInfo.CurrentCulture), true), title(line),
                        line.Parts.Count == 1 ? Details(line.First) : Dlg.OneLine(Summary(line)), Dlg.OneLine(line.First.Auto ? "Toolkit" : "You", true), button(line));
                    row.MinHeight = 26;
                    rows.Children.Add(new Border
                    {
                        Child = row,
                        Padding = new Thickness(8, 4, 8, 4),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)),
                        BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0)
                    });
                    first = false;
                }

                if (found.Count > shown)
                {
                    var more = Small("Show More (" + (found.Count - shown).ToString("N0") + ")", () =>
                    {
                        shown += Step;
                        fill();
                    });
                    more.Margin = new Thickness(8, 10, 0, 6);
                    rows.Children.Add(more);
                }
            };
            Action restart = () =>
            {
                shown = Step;
                scroll.ScrollToTop();
                fill();
            };

            // ---- the top tile
            var chipRow = new WrapPanel();
            foreach (var name in Filters)
            {
                var own = name;
                var count = lines.Count(l => own == All || (own == Problems ? l.Open : l.First.Kind == own));
                var chip = new Button { Content = own + "  " + count.ToString("N0"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 8) };
                chip.Click += delegate
                {
                    filter = own;
                    restart();
                };
                chips.Add(chip);
                chipRow.Children.Add(chip);
            }

            search.TextChanged += delegate
            {
                wanted = search.Text;
                restart();
            };
            var frame = Dlg.Tile(Dlg.Hint(search, "Search Activity..."), new Thickness(0));
            frame.Margin = new Thickness(12, 0, 0, 8);
            frame.VerticalAlignment = VerticalAlignment.Top;
            var chipLine = new DockPanel();
            DockPanel.SetDock(frame, Dock.Right);
            chipLine.Children.Add(frame);
            chipLine.Children.Add(chipRow);

            var clear = new Button { Content = "Clear List...", Padding = new Thickness(14, 6, 14, 6), IsEnabled = lines.Count > 0 };
            clear.Click += delegate
            {
                run("Clear Recent Activity", () =>
                {
                    if (Dlg.Ask(api, "Clear Recent Activity?", "Only this list is emptied. Backups stay, and so do the other places to undo a change.", "Cancel", "Clear List") == 1)
                    {
                        ActivityLog.Clear();
                    }
                });
            };
            var toolLine = new DockPanel();
            DockPanel.SetDock(clear, Dock.Right);
            toolLine.Children.Add(clear);
            toolLine.Children.Add(help);
            var topStack = new StackPanel();
            topStack.Children.Add(chipLine);
            topStack.Children.Add(toolLine);
            var top = Dlg.Tile(topStack, new Thickness(14, 12, 14, 12));
            top.Margin = new Thickness(0, 0, 0, 14);

            // ---- the list
            var head = Cells(new[] { "Time", "What", "Details", "Started By" }.Select(t => (UIElement)Dlg.ColumnTitle(t)).ToArray());
            var headLine = new Border { Child = head, Padding = new Thickness(8, 6, 8, 7), BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 0, 0, 1) };
            var ready = false;
            scroll.ScrollChanged += delegate
            {
                var bar = scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible;
                head.Margin = new Thickness(0, 0, bar ? Math.Max(0, scroll.ActualWidth - scroll.ViewportWidth) + 10 : 0, 0);
                if (ready)
                {
                    scrolled = scroll.VerticalOffset;
                }
            };
            scroll.Loaded += delegate
            {
                if (!ready)
                {
                    scroll.ScrollToVerticalOffset(scrolled);
                    scroll.UpdateLayout();
                    ready = true;
                }
            };
            var table = new DockPanel();
            DockPanel.SetDock(headLine, Dock.Top);
            table.Children.Add(headLine);
            table.Children.Add(scroll);

            var page = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            page.Children.Add(top);
            page.Children.Add(Dlg.Tile(table, new Thickness(6, 2, 6, 6)));
            fill();
            return page;
        }

        private static bool Has(string text, string part)
        {
            return text != null && text.IndexOf(part, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private static UIElement DayTitle(DateTime day, int count)
        {
            var name = Ui.Bold(day == DateTime.Today ? "Today" : day == DateTime.Today.AddDays(-1) ? "Yesterday" : day.ToString("dddd, MMM d", CultureInfo.InvariantCulture));
            var number = Ui.Muted(count.ToString("N0") + (filter == Problems ? (count == 1 ? " problem" : " problems") : count == 1 ? " change" : " changes"));
            number.Margin = new Thickness(12, 0, 0, 0);
            number.VerticalAlignment = VerticalAlignment.Center;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(name);
            line.Children.Add(number);
            return new Border { Child = line, Padding = new Thickness(8, 7, 8, 7), Background = new SolidColorBrush(Color.FromArgb(0x0C, 255, 255, 255)) };
        }

        /// <summary>The apps or games that were changed together, each with its own Undo.</summary>
        private void ShowRun(Line line)
        {
            var body = new Grid();
            var isApp = line.First.Kind == ActivityLog.Apps;
            Action fill = null;
            fill = () =>
            {
                var can = Undoable(ActivityLog.List());
                var table = new Dlg.Table(new double[] { 220, 0, 90 }, isApp ? "App" : "Game", "Details", string.Empty);
                foreach (var part in line.Parts)
                {
                    var entry = part;
                    var game = isApp && entry.Game.HasValue ? api.Database.Games.Get(entry.Game.Value) : null;
                    var name = game == null ? Dlg.OneLine(entry.Name) : AppUpdates.NameLink(entry.Name, () => updates.OpenApp(game));
                    name.Margin = new Thickness(0);
                    table.Add(name, Details(entry),
                        entry.Undone ? Undone() : can.Contains(entry) ? (UIElement)Small("Undo...", () =>
                        {
                            Undo(entry);
                            fill();
                        }) : null);
                }

                body.Children.Clear();
                body.Children.Add(table.Element);
            };
            fill();
            var window = Dlg.Shell(api, line.Parts.Count + (isApp ? " Apps" : " Games"), line.First.At.ToString("dddd, MMMM d", CultureInfo.InvariantCulture) + ", " +
                line.First.At.ToString("t", CultureInfo.CurrentCulture), body, null, new Button { Content = "Close", IsCancel = true, IsDefault = true });
            window.Width = 720;
            window.Height = Math.Min(210 + line.Parts.Count * 38, Math.Min(640, SystemParameters.WorkArea.Height * 0.9));
            window.ShowDialog();
        }
    }

    /// <summary>What the Recent Activity page needs to know from the app tools.</summary>
    internal partial class AppUpdates
    {
        public bool IsAppEntry(Playnite.SDK.Models.Game game)
        {
            return IsApp(game);
        }

        public bool HasPortableBackup(string zip)
        {
            return !string.IsNullOrEmpty(zip) && File.Exists(Path.Combine(BackupFolder, zip));
        }

        public HashSet<Guid> AppsWithEarlierImages()
        {
            try
            {
                return new HashSet<Guid>(LoadArt().Games.Keys);
            }
            catch (Exception)
            {
                return new HashSet<Guid>(); // its list is damaged; the app tools say so when they are used
            }
        }

        /// <summary>Puts back the images from before the Toolkit made its own, for the apps of one run.</summary>
        public void UndoImages(ActivityLog.Entry entry)
        {
            var with = AppsWithEarlierImages();
            var games = entry.Ids.Where(with.Contains).Select(id => api.Database.Games.Get(id)).Where(g => g != null).ToList();
            if (games.Count == 0)
            {
                Dlg.Say(api, "Nothing to Undo", "There are no earlier images for these any more.");
                return;
            }

            if (Dlg.Ask(api, "Undo App Images?", (games.Count == 1 ? games[0].Name + " gets" : games.Count + " apps get") + " back the images from before the Toolkit made its own.", "Cancel", "Undo Images") != 1)
            {
                return;
            }

            RestoreArt(games);
            var job = LoadAppJob();
            job.Visited.RemoveAll(id => entry.Ids.Contains(id)); // they can be done again in this round
            job.Last.RemoveAll(id => entry.Ids.Contains(id));
            SaveAppJob(job);
            ActivityLog.MarkUndone(ActivityLog.UndoImages, entry.Key);
        }
    }
}
