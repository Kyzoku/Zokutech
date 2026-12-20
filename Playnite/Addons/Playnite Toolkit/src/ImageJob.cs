using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// "Get Images for All Missing" on the Images page: one job over every game that matches a filter, done in
    /// batches. Each game is looked at once per job; the job and your choices are kept in images-job.json.
    /// </summary>
    internal partial class MediaBorders
    {
        internal static readonly string[] JobFilters =
        {
            "Missing", "Unchecked", "Needs Work"
        };

        internal static readonly string[] JobTypes =
        {
            "All", "Headers", "Covers", "Backgrounds"
        };

        internal static readonly int[] JobSizes = { 50, 100, 200 };

        private class JobState
        {
            public int Filter;
            public int Type; // 0 = all picture types, 1 = headers, 2 = covers, 3 = backgrounds
            public int Size = 100;
            public List<string> Visited = new List<string>(); // games already looked at in this job
        }

        /// <summary>Where the job stands, for the Images page.</summary>
        internal class JobStatus
        {
            public int Filter;
            public int Type;
            public int Size;
            public int[] Counts;      // games matching each filter right now
            public int Matching;      // games matching the chosen filter
            public List<Game> Pending; // matching games not looked at yet, by name
            public int Done;
            public int Total;
            public int Percent;
            public int Batch;
            public int Batches;
        }

        private JobState job;

        private string JobFile
        {
            get { return System.IO.Path.Combine(dataPath, "images-job.json"); }
        }

        private JobState Job()
        {
            if (job == null)
            {
                try
                {
                    if (File.Exists(JobFile))
                    {
                        job = JsonConvert.DeserializeObject<JobState>(File.ReadAllText(JobFile));
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't read images-job.json: " + ex.Message);
                }

                if (job == null)
                {
                    job = new JobState();
                }

                if (job.Filter < 0 || job.Filter >= JobFilters.Length)
                {
                    job.Filter = 0;
                }

                if (job.Type < 0 || job.Type >= JobTypes.Length)
                {
                    job.Type = 0;
                }

                if (!JobSizes.Contains(job.Size))
                {
                    job.Size = 100;
                }

                if (job.Visited == null)
                {
                    job.Visited = new List<string>();
                }
            }

            return job;
        }

        private void SaveJob()
        {
            try
            {
                File.WriteAllText(JobFile, JsonConvert.SerializeObject(Job()));
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't save images-job.json: " + ex.Message);
            }
        }

        internal void SetJobFilter(int filter)
        {
            var state = Job();
            if (state.Filter != filter)
            {
                state.Filter = filter;
                state.Visited.Clear(); // a different filter is a new job
                SaveJob();
            }
        }

        internal void SetJobType(int type)
        {
            var state = Job();
            if (state.Type != type)
            {
                state.Type = type;
                state.Visited.Clear(); // a different picture type is a new job
                SaveJob();
            }
        }

        internal void SetJobSize(int size)
        {
            Job().Size = size;
            SaveJob();
        }

        /// <summary>The picture types this game still needs for a filter; empty when it doesn't match.
        /// Missing = no picture and not done; Unchecked = has a picture, not done and not flagged; Needs Work = flagged.</summary>
        private static List<ImageKind> JobKinds(Game game, int filter, int type)
        {
            var result = new List<ImageKind>();
            foreach (var kind in new[] { ImageKind.Icon, ImageKind.Cover, ImageKind.Background })
            {
                if ((type == 1 && kind != ImageKind.Icon) || (type == 2 && kind != ImageKind.Cover) || (type == 3 && kind != ImageKind.Background))
                {
                    continue;
                }

                var has = !string.IsNullOrEmpty(Current(game, kind));
                var done = ArtMarks.IsDone(game.Id, kind);
                var needs = ArtMarks.NeedsWork(game.Id, kind);
                bool match;
                if (filter == 1)
                {
                    match = has && !done && !needs;
                }
                else if (filter == 2)
                {
                    match = needs;
                }
                else
                {
                    match = !has && !done;
                }

                if (match)
                {
                    result.Add(kind);
                }
            }

            return result;
        }

        private List<Game> JobGames(int filter, int type)
        {
            return api.Database.Games.Where(game => !AppUpdates.IsApp(game) && JobKinds(game, filter, type).Count > 0)
                .OrderBy(game => game.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal JobStatus JobStatusNow()
        {
            var state = Job();
            var counts = new int[JobFilters.Length];
            var current = new List<Game>();
            for (var i = 0; i < JobFilters.Length; i++)
            {
                var list = JobGames(i, state.Type);
                counts[i] = list.Count;
                if (i == state.Filter)
                {
                    current = list;
                }
            }

            var visited = new HashSet<string>(state.Visited);
            var pending = current.Where(game => !visited.Contains(game.Id.ToString())).ToList();
            var status = new JobStatus
            {
                Filter = state.Filter,
                Type = state.Type,
                Size = state.Size,
                Counts = counts,
                Matching = current.Count,
                Pending = pending,
                Done = visited.Count
            };
            status.Total = status.Done + pending.Count;
            status.Percent = status.Total == 0 ? 0 : (int)(status.Done * 100L / status.Total);
            status.Batches = Math.Max(1, (status.Total + state.Size - 1) / state.Size);
            status.Batch = Math.Min(status.Batches, status.Done / state.Size + 1);
            return status;
        }

        private void MarkVisited(IEnumerable<Guid> games)
        {
            var state = Job();
            var seen = new HashSet<string>(state.Visited);
            foreach (var id in games)
            {
                if (seen.Add(id.ToString()))
                {
                    state.Visited.Add(id.ToString());
                }
            }

            SaveJob();
        }

        /// <summary>Runs batches one after another: find, review, save, then ask whether to go on.</summary>
        internal void RunJob()
        {
            var state = Job();
            if (!sources.IsReady(ImageSite.SteamGridDb))
            {
                sources.Setup(); // cancel = Steam only
            }

            var skipFile = System.IO.Path.Combine(dataPath, "batch-skipped-2.txt");
            var first = true;
            while (true)
            {
                var status = JobStatusNow();
                if (status.Matching == 0)
                {
                    Toast.Show(api, "No games match this filter.");
                    return;
                }

                if (status.Pending.Count == 0)
                {
                    if (!first)
                    {
                        Toast.Show(api, "All " + status.Total.ToString("N0") + " games in this job have been checked.");
                        return;
                    }

                    state.Visited.Clear(); // the last job was finished: start a new one
                    SaveJob();
                    continue;
                }

                first = false;
                var batch = status.Pending.Take(state.Size).ToList();
                var filter = state.Filter;
                var type = state.Type;
                var replace = filter == 2;
                var processed = new HashSet<Guid>();
                var skipped = new HashSet<string>(File.Exists(skipFile) ? File.ReadAllLines(skipFile) : new string[0]);
                var library = api.Database.Games.ToList().ToLookup(game => SeriesDates.Key(game.Name));
                var temp = Util.NewTempDir();
                try
                {
                    Util.Log("Image job: batch " + status.Batch + " of " + status.Batches + ", " + batch.Count + " games, filter " + JobFilters[filter]);
                    var found = Collect(batch, game => JobKinds(game, filter, type), int.MaxValue, processed, true, false, replace, skipped, library, temp);
                    if (processed.Count == 0)
                    {
                        return; // every look-up failed or it was cancelled at once: nothing counts, try again later
                    }

                    if (!found.Any(p => p.File != null))
                    {
                        MarkVisited(processed);
                        Toast.Show(api, "Nothing new found in this batch.");
                    }
                    else
                    {
                        if (!Review(found, temp, replace))
                        {
                            return; // closed without saving: the job stays where it was
                        }

                        SaveReviewed(found, true, replace, library, skipped);
                        File.WriteAllLines(skipFile, skipped.ToArray());
                        MarkVisited(processed);
                    }
                }
                finally
                {
                    Util.DeleteDir(temp);
                }

                var after = JobStatusNow();
                if (after.Pending.Count == 0)
                {
                    Toast.Show(api, "Job complete: all " + after.Total.ToString("N0") + " games were checked.");
                    return;
                }

                var panel = new StackPanel { Margin = new Thickness(16), Width = 340 };
                var head = Line("Batch " + status.Batch + " of " + status.Batches + " Done");
                head.FontWeight = FontWeights.Bold;
                head.FontSize = 15;
                panel.Children.Add(head);
                var rest = Line(after.Pending.Count.ToString("N0") + " Games Left \u00B7 " + after.Percent + "% Complete");
                rest.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(rest);
                if (!Confirm("Get Images", "Start Next Batch", panel))
                {
                    return;
                }
            }
        }

        internal int SkippedCount()
        {
            var skipFile = System.IO.Path.Combine(dataPath, "batch-skipped-2.txt");
            return File.Exists(skipFile) ? File.ReadAllLines(skipFile).Count(text => text.Trim().Length > 0) : 0;
        }

        /// <summary>The pictures you unticked in earlier reviews (they are left out of new batches), with a tick to offer any of them again.</summary>
        internal void ShowSkipped()
        {
            var skipFile = System.IO.Path.Combine(dataPath, "batch-skipped-2.txt");
            var lines = File.Exists(skipFile) ? File.ReadAllLines(skipFile).ToList() : new List<string>();
            var rows = new List<Tuple<string, Game, ImageKind>>();
            foreach (var line in lines)
            {
                var parts = line.Split(' ');
                Guid id;
                ImageKind kind;
                if (parts.Length == 2 && Guid.TryParse(parts[0], out id) && Enum.TryParse(parts[1], out kind))
                {
                    var known = api.Database.Games.Get(id);
                    if (known != null)
                    {
                        rows.Add(Tuple.Create(line, known, kind));
                    }
                }
            }

            if (rows.Count == 0)
            {
                Toast.Show(api, "No skipped pictures.");
                return;
            }

            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            var content = new DockPanel { Margin = new Thickness(16) };
            var ok = new Button { Content = "Retry Ticked (0)", Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(0, 0, 10, 0) };
            var close = new Button { Content = "Close", IsCancel = true, Padding = new Thickness(15, 5, 15, 5) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(close);
            DockPanel.SetDock(buttons, Dock.Bottom);
            content.Children.Add(buttons);

            var list = new StackPanel();
            var boxes = new List<CheckBox>();
            foreach (var row in rows.OrderBy(r => r.Item2.Name, StringComparer.OrdinalIgnoreCase))
            {
                var tick = new CheckBox { Content = Line(row.Item2.Name + " - " + KindName(row.Item3)), Margin = new Thickness(0, 3, 0, 3), Tag = row.Item1 };
                boxes.Add(tick);
                list.Children.Add(tick);
            }

            var tally = ListTools.CountText();
            ListTools.Track(boxes, tally, ok, "Retry Ticked");
            var bar = ListTools.TopBar("Unticked pictures are left out of new batches. Tick any to offer them again.", tally, boxes);
            DockPanel.SetDock(bar, Dock.Top);
            content.Children.Add(bar);
            content.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            ok.Click += delegate { window.DialogResult = true; };

            window.Title = "Skipped Images";
            window.Content = content;
            window.Width = 520;
            window.Height = 560;
            window.ResizeMode = ResizeMode.CanResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            if (window.ShowDialog() != true)
            {
                return;
            }

            var again = new HashSet<string>(boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag));
            File.WriteAllLines(skipFile, lines.Where(text => !again.Contains(text)).ToArray());
            Toast.Show(api, again.Count + " picture(s) will be offered again.");
        }

        /// <summary>Add or Fix Image Borders for every game (apps have their own tool).</summary>
        internal void FixAllBorders()
        {
            FixCurrent(api.Database.Games.Where(game => !AppUpdates.IsApp(game)).ToList());
        }
    }
}
