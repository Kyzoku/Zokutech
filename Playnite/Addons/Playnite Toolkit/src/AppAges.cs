using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Keeps the age of software entries (categories containing "Apps (") up to date from the release date:
    /// the numbered region ("00. Current" ... "24. Discontinued") and the ending of the platform name
    /// ("PC Apps (Current)" ... "PC Apps (Discontinued)").
    /// </summary>
    internal class AppAges
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Regex PlatformName = new Regex(@"^(.*) \((Current|Possibly Discontinued|Probably Discontinued|Discontinued)\)$");
        private static readonly Regex AgeRegion = new Regex(@"^\d\d\. ");

        private class Change
        {
            public Game Game;
            public string Line;
            public List<Guid> Platforms; // null = leave as it is
            public int? RegionMonths;    // null = leave as it is
            public string OldStatus;     // null = still the same status, only older or younger
            public string NewStatus;
            public string Was;           // for the preview: the status, or else the age
            public string Becomes;
        }

        private readonly IPlayniteAPI api;
        private readonly string onFile; // exists once you've accepted the first preview

        public Action Changed; // runs after ages were written

        public AppAges(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
            onFile = Path.Combine(dataPath, "app-ages-on.txt");
        }

        /// <summary>Run at startup and after library updates. Does nothing until the first preview is accepted.</summary>
        /// <summary>True once the first preview was accepted and the ages are kept up to date by themselves.</summary>
        public bool IsOn
        {
            get { return File.Exists(onFile); }
        }

        /// <summary>Stops the automatic run (the Settings switch).</summary>
        public void TurnOff()
        {
            try
            {
                if (File.Exists(onFile))
                {
                    File.Delete(onFile);
                }
            }
            catch (Exception)
            {
            }
        }

        public void RunIfOn()
        {
            if (!File.Exists(onFile))
            {
                return;
            }

            var problems = new List<string>();
            var changes = Find(problems);
            AutoTasks.Ran(AutoTasks.Ages);
            if (changes.Count == 0)
            {
                return;
            }

            using (ActivityLog.Auto())
            {
                Apply(changes);
            }

            Notice(changes);
        }

        private const string NoticeId = "toolkit-app-ages";
        private readonly List<Change> moved = new List<Change>(); // not looked at yet

        /// <summary>Tells about apps that got another status. That an app is a month older isn't news.</summary>
        private void Notice(List<Change> changes)
        {
            List<Change> all;
            lock (moved)
            {
                foreach (var change in changes.Where(c => c.NewStatus != null))
                {
                    var before = moved.FirstOrDefault(m => m.Game.Id == change.Game.Id);
                    if (before == null)
                    {
                        moved.Add(change);
                        continue;
                    }

                    before.NewStatus = change.NewStatus;
                    if (before.NewStatus == before.OldStatus)
                    {
                        moved.Remove(before); // back where it was
                    }
                }

                all = moved.ToList();
            }

            if (changes.All(c => c.NewStatus == null))
            {
                return;
            }

            api.Notifications.Remove(NoticeId);
            if (all.Count > 0)
            {
                api.Notifications.Add(new NotificationMessage(NoticeId, "Playnite Toolkit: " + (all.Count == 1
                    ? all[0].Game.Name + " went from " + all[0].OldStatus + " to " + all[0].NewStatus + "."
                    : all.Count + " apps have another status now. Click to see which."), NotificationType.Info, ShowMoved));
            }
        }

        private void ShowMoved()
        {
            List<Change> all;
            lock (moved)
            {
                all = moved.OrderBy(m => m.Game.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                moved.Clear();
            }

            api.Notifications.Remove(NoticeId);
            if (all.Count == 0)
            {
                return;
            }

            var list = new StackPanel();
            Action<UIElement, UIElement, UIElement> row = (name, was, now) =>
            {
                var line = new Grid { Margin = new Thickness(0, 5, 0, 5) };
                var cells = new[] { name, was, now };
                for (var i = 0; i < cells.Length; i++)
                {
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(185) });
                    Grid.SetColumn(cells[i], i);
                    line.Children.Add(cells[i]);
                }

                list.Children.Add(line);
            };
            row(Dlg.ColumnTitle("App"), Dlg.ColumnTitle("Was"), Dlg.ColumnTitle("Now"));
            foreach (var change in all)
            {
                row(Ui.Text(change.Game.Name), Ui.Muted(change.OldStatus), Ui.Text(change.NewStatus));
            }

            var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, Tag = Look.Primary };
            var window = Dlg.Shell(api, "App Status Changes", "From the release date of the version you have.",
                Dlg.Tile(PageParts.Scroll(list), new Thickness(16, 8, 16, 10)), null, close);
            window.Width = 720;
            window.Height = Math.Min(230 + all.Count * 30, 640);
            window.ShowDialog();
        }

        /// <summary>The button in the Toolkit window: shows what would change, then turns on the automatic run.</summary>
        public void UpdateNow()
        {
            var problems = new List<string>();
            var changes = Find(problems);
            var body = new DockPanel();
            if (problems.Count > 0)
            {
                var left = new StackPanel();
                Dlg.AddGroup(left, "Not Changed", null, problems.Select(p => new[] { p }).ToList());
                var scroll = PageParts.Scroll(left);
                scroll.MaxHeight = 150;
                var tile = Dlg.Tile(scroll, new Thickness(14, 12, 14, 12));
                tile.Margin = new Thickness(0, changes.Count > 0 ? 12 : 0, 0, 0);
                DockPanel.SetDock(tile, Dock.Bottom);
                body.Children.Add(tile);
            }

            if (changes.Count > 0)
            {
                var table = new Dlg.Table(new double[] { 0, 190, 200 }, "App", "Now", "Becomes");
                foreach (var change in changes)
                {
                    table.Add(Dlg.OneLine(change.Game.Name), Dlg.OneLine(change.Was, true), Dlg.OneLine(change.Becomes));
                }

                body.Children.Add(table.Element);
            }

            var ok = new Button { Content = changes.Count == 0 ? "Keep Up to Date" : "Apply and Keep Up to Date", Tag = Look.Primary };
            var window = Dlg.Shell(api, "App Ages", changes.Count == 0 ? "Every app is already up to date."
                : changes.Count + (changes.Count == 1 ? " app would change." : " apps would change."), body, null, ok, new Button { Content = "Cancel", IsCancel = true });
            window.Width = 720;
            window.MaxHeight = SystemParameters.WorkArea.Height * 0.85;
            window.SizeToContent = SizeToContent.Height;
            ok.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true)
            {
                return;
            }

            Apply(changes);
            File.WriteAllText(onFile, "App ages update by themselves. Delete this file to stop that.");
        }

        private List<Change> Find(List<string> problems)
        {
            var changes = new List<Change>();
            var today = DateTime.Today;
            foreach (var game in api.Database.Games.ToList().OrderBy(g => g.Name))
            {
                if (game.Categories == null || !game.Categories.Any(c => c.Name != null && c.Name.Contains("Apps (")))
                {
                    continue;
                }

                if (!game.ReleaseDate.HasValue || !game.ReleaseDate.Value.Month.HasValue)
                {
                    problems.Add(game.Name + ": no release date with at least a month");
                    continue;
                }

                var date = game.ReleaseDate.Value;
                var months = Months(new DateTime(date.Year, date.Month.Value, date.Day ?? 1), today);
                var change = new Change { Game = game };
                var parts = new List<string>();

                // platform: same beginning, new ending
                var status = months < 6 ? "Current"
                    : months < 12 ? "Possibly Discontinued"
                    : months < 24 ? "Probably Discontinued" : "Discontinued";
                var platforms = game.Platforms ?? new List<Platform>();
                var ids = new List<Guid>();
                var platformChanged = false;
                foreach (var p in platforms)
                {
                    var id = p.Id;
                    var m = PlatformName.Match(p.Name ?? string.Empty);
                    if (m.Success && m.Groups[2].Value != status)
                    {
                        var wanted = m.Groups[1].Value + " (" + status + ")";
                        var target = api.Database.Platforms.FirstOrDefault(x => x.Name == wanted);
                        if (target == null)
                        {
                            problems.Add(game.Name + ": there is no platform called \"" + wanted + "\"");
                        }
                        else
                        {
                            id = target.Id;
                            platformChanged = true;
                            change.OldStatus = change.OldStatus ?? m.Groups[2].Value;
                            change.NewStatus = status;
                            parts.Add(p.Name + " -> " + wanted);
                        }
                    }

                    ids.Add(id);
                }

                if (platformChanged)
                {
                    change.Platforms = ids.Distinct().ToList();
                }

                // region: the number is what counts, so your own wording of a region name is kept
                var step = Math.Min(months, 24);
                var current = game.Regions == null ? new List<Region>() : game.Regions.Where(r => IsAge(r.Name)).ToList();
                if (current.Count != 1 || !current[0].Name.StartsWith(Prefix(step), StringComparison.Ordinal))
                {
                    change.RegionMonths = step;
                    var old = current.Count == 0 ? "(no age)" : string.Join(", ", current.Select(r => r.Name).ToArray());
                    var existing = FindRegion(step);
                    var wanted = existing != null ? existing.Name : RegionName(step);
                    parts.Add(old + " -> " + wanted);
                    change.Was = current.Count == 0 ? "Not set" : old;
                    change.Becomes = wanted;
                }

                if (parts.Count > 0)
                {
                    if (change.NewStatus != null)
                    {
                        change.Was = change.OldStatus;
                        change.Becomes = change.NewStatus;
                    }

                    change.Line = game.Name + ":  " + string.Join(";  ", parts.ToArray());
                    changes.Add(change);
                }
            }

            return changes;
        }

        private void Apply(List<Change> changes)
        {
            using (api.Database.BufferedUpdate())
            {
                foreach (var change in changes)
                {
                    var game = api.Database.Games.Get(change.Game.Id);
                    if (game == null)
                    {
                        continue;
                    }

                    if (change.Platforms != null)
                    {
                        game.PlatformIds = change.Platforms;
                    }

                    if (change.RegionMonths.HasValue)
                    {
                        var region = FindRegion(change.RegionMonths.Value)
                            ?? api.Database.Regions.Add(RegionName(change.RegionMonths.Value));
                        var keep = game.Regions == null
                            ? new List<Guid>()
                            : game.Regions.Where(r => !IsAge(r.Name)).Select(r => r.Id).ToList();
                        keep.Add(region.Id);
                        game.RegionIds = keep;
                    }

                    api.Database.Games.Update(game);
                    logger.Info("Playnite Toolkit app age: " + change.Line);
                }
            }

            using (ActivityLog.Group())
            {
                foreach (var change in changes)
                {
                    var moved = change.NewStatus != null;
                    ActivityLog.Add(ActivityLog.Apps, "ages", change.Game.Id, change.Game.Name, moved ? "App status:" : "App age:",
                        moved ? change.OldStatus : change.Was, moved ? change.NewStatus : change.Becomes);
                }
            }

            if (Changed != null)
            {
                Changed();
            }
        }

        private static bool IsAge(string name)
        {
            return name != null && AgeRegion.IsMatch(name);
        }

        private Region FindRegion(int months)
        {
            return api.Database.Regions.FirstOrDefault(r => r.Name != null && r.Name.StartsWith(Prefix(months), StringComparison.Ordinal));
        }

        private static string Prefix(int months)
        {
            return months.ToString("00", CultureInfo.InvariantCulture) + ". ";
        }

        private static string RegionName(int months)
        {
            if (months == 0)
            {
                return "00. Current";
            }

            if (months >= 24)
            {
                return "24. Discontinued";
            }

            var rest = months % 12;
            var tail = rest == 0 ? string.Empty : rest + (rest == 1 ? " Month" : " Months");
            if (months < 12)
            {
                return Prefix(months) + tail;
            }

            return Prefix(months) + "1 Year" + (rest == 0 ? string.Empty : ", " + tail);
        }

        /// <summary>Whole months between two dates; the last day of a short month completes a month.</summary>
        private static int Months(DateTime from, DateTime to)
        {
            var months = (to.Year - from.Year) * 12 + to.Month - from.Month;
            if (to.Day < from.Day && to.Day != DateTime.DaysInMonth(to.Year, to.Month))
            {
                months--;
            }

            return Math.Max(0, months);
        }
    }
}
