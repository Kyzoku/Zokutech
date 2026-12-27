using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Finds portable apps whose version in Playnite isn't the one really installed. Applying a found update used to
    /// write the new number without replacing the app's files. The program files and Playnite's log tell the real one.
    /// </summary>
    internal partial class AppUpdates
    {
        private class WrongVersion
        {
            public Game Game;
            public string Version;   // the likely real one
            public DateTime? Date;   // the program file's date
            public string Why;
            public bool Sure;
        }

        private static List<int> Parts(string version)
        {
            var text = Regex.Replace(version ?? string.Empty, @"\[[^\]]*\]", string.Empty);
            var match = Regex.Match(text, @"\d+(?:\.\d+)*");
            var parts = new List<int>();
            foreach (var part in match.Value.Split('.'))
            {
                int number;
                if (int.TryParse(part, out number))
                {
                    parts.Add(number);
                }
            }

            return parts;
        }

        /// <summary>True when an entry's version and a program file's version mean the same: 4.16 and 4.16.2400, or 3.1.7 and 3.1.7.0.</summary>
        internal static bool SameVersion(string entry, string file)
        {
            var a = Parts(entry);
            var b = Parts(file);
            var shared = Math.Min(a.Count, b.Count);
            return shared > 0 && (shared > 1 || a.Count == b.Count) &&
                   a.Take(shared).SequenceEqual(b.Take(shared)) && a.Skip(shared).All(n => n == 0);
        }

        /// <summary>
        /// The versions an app had before updates were applied to its entry, oldest first, read from log lines
        /// ("... app update: Name old -> new").
        /// </summary>
        internal static List<string> EarlierVersions(IEnumerable<string> lines, string name, string current)
        {
            const string mark = "app update: ";
            var steps = new List<string[]>();
            foreach (var line in lines)
            {
                var at = line.IndexOf(mark, StringComparison.Ordinal);
                var text = at < 0 ? string.Empty : line.Substring(at + mark.Length).TrimEnd();
                var arrow = text.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrow > name.Length && text.StartsWith(name + " ", StringComparison.Ordinal))
                {
                    steps.Add(new[] { text.Substring(name.Length + 1, arrow - name.Length - 1).Trim(), text.Substring(arrow + 4).Trim() });
                }
            }

            var found = new List<string>();
            var next = new Queue<string>();
            next.Enqueue((current ?? string.Empty).Trim());
            while (next.Count > 0)
            {
                var version = next.Dequeue();
                foreach (var step in steps.Where(s => s[1] == version && s[0].Length > 0 && s[0] != current && !found.Contains(s[0])).ToList())
                {
                    found.Add(step[0]);
                    next.Enqueue(step[0]);
                }
            }

            found.Reverse();
            return found.Distinct().ToList();
        }

        private List<string> UpdateLog()
        {
            var lines = new List<string>();
            foreach (var file in Directory.GetFiles(api.Paths.ConfigurationPath, "extensions*.log"))
            {
                try
                {
                    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.Contains("Playnite Toolkit app update: "))
                            {
                                lines.Add(line);
                            }
                        }
                    }
                }
                catch (IOException)
                {
                    // a log being replaced right now; the others still count
                }
            }

            return lines;
        }

        /// <summary>What is wrong with one app's version, or null when nothing says so.</summary>
        private WrongVersion FindWrongVersion(Game game, List<string> log)
        {
            PortableSetup setup;
            if (LoadPortable().TryGetValue(game.Id, out setup) && setup.Reviewed && setup.Version == game.Version)
            {
                return null; // the Toolkit put this version there itself
            }

            string problem;
            var root = PortableRoot(game, out problem);
            var earlier = root == null ? new List<string>() : EarlierVersions(log, game.Name, game.Version);
            if (earlier.Count == 0)
            {
                return null; // the Toolkit never changed it
            }

            var wrapper = PortableFiles.HasWrapper(root);
            var place = wrapper ? Path.Combine(root, "Data") : root;
            var programs = PortableFiles.List(place)
                .Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && f.Count(c => c == '\\') <= 3)
                .Select(f => PortableFiles.Full(place, f)).ToList();
            var versions = new List<string>();
            foreach (var program in programs)
            {
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(program);
                    versions.AddRange(new[] { info.ProductVersion, info.FileVersion }.Where(v => !string.IsNullOrWhiteSpace(v) && v.Trim('0', '.', ',', ' ').Length > 0));
                }
                catch (Exception)
                {
                    // no version to read
                }
            }

            if (versions.Any(v => SameVersion(game.Version, v)))
            {
                return null; // it really is this version
            }

            var main = programs.OrderByDescending(p => new FileInfo(p).Length).FirstOrDefault();
            var made = main == null ? (DateTime?)null : File.GetLastWriteTime(main).Date;
            var match = earlier.FirstOrDefault(e => versions.Any(v => SameVersion(e, v)));
            if (match != null)
            {
                return new WrongVersion { Game = game, Version = match, Date = made, Sure = true, Why = "The program file says " + match };
            }

            // no version inside the program: files older than the release can't be that release
            var claimed = game.ReleaseDate;
            var older = made.HasValue && versions.Count > 0 && claimed.HasValue && claimed.Value.Month.HasValue && claimed.Value.Day.HasValue &&
                        made.Value.AddDays(7) < claimed.Value.Date;
            return new WrongVersion
            {
                Game = game,
                Version = earlier[0],
                Date = made,
                Sure = older && earlier.Count == 1,
                Why = older ? "Its files are from " + made.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ", older than this version" : "Can't tell from its files; check it yourself"
            };
        }

        private void SetVersion(Game game, string version, DateTime? date)
        {
            Util.Log("Portable version corrected: " + game.Name + " " + game.Version + " -> " + version);
            ActivityLog.Add(ActivityLog.Apps, "version", game.Id, game.Name, "Version corrected", game.Version, version);
            game.Version = version;
            if (date.HasValue)
            {
                game.ReleaseDate = new ReleaseDate(date.Value);
            }

            api.Database.Games.Update(game);
            var state = Load();
            state.Pending.RemoveAll(p => p.Id == game.Id);
            Save(state);
        }

        /// <summary>Before Setup or an update: offers to correct a wrong version. False if the user cancelled.</summary>
        private bool VersionChecked(Game game)
        {
            WrongVersion wrong = null;
            if (!Work("Checking the installed version of " + game.Name + "...", "Couldn't Check the Version", progress => wrong = FindWrongVersion(game, UpdateLog())))
            {
                return false;
            }

            if (wrong == null || !wrong.Sure)
            {
                return true;
            }

            var answer = Dlg.Ask(api, "Which Version of " + game.Name + " Do You Have?", "Playnite says " + game.Version + ", but it looks like " + wrong.Version + " is installed.\n" + wrong.Why + ".",
                "Cancel", "Keep " + game.Version, "Use " + wrong.Version);
            if (answer <= 0)
            {
                return false;
            }

            if (answer == 2)
            {
                SetVersion(game, wrong.Version, wrong.Date);
            }

            return true;
        }

        /// <summary>The gear menu's Check Versions: every portable app and installed Winget app whose version looks wrong.</summary>
        public void CheckPortableVersions()
        {
            var wrong = new List<WrongVersion>();
            var winget = true;
            if (!Work("Checking the apps' versions...", "Couldn't Check the Versions", progress =>
            {
                var log = UpdateLog();
                foreach (var game in api.Database.Games.Where(IsPortable).OrderBy(g => g.Name).ToList())
                {
                    progress.CancelToken.ThrowIfCancellationRequested();
                    progress.Text = "Checking " + game.Name + "...";
                    try
                    {
                        var one = FindWrongVersion(game, log);
                        if (one != null)
                        {
                            wrong.Add(one);
                        }
                    }
                    catch (IOException ex)
                    {
                        Util.Log("Portable versions: couldn't check " + game.Name + ": " + ex.Message);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        Util.Log("Portable versions: couldn't check " + game.Name + ": " + ex.Message);
                    }
                }

                progress.Text = "Asking Winget what is installed...";
                var installed = InstalledWinget();
                winget = installed != null;
                foreach (var app in Apps(Load()).Where(a => winget && IsWingetApp(a) && Parts(a.Version).Count > 0))
                {
                    var packages = WingetPackages(app.Source);
                    List<string> versions;
                    var game = api.Database.Games.Get(app.Id);
                    if (game == null || IsPortable(game) || packages.Count != 1 || !installed.TryGetValue(packages[0][0], out versions))
                    {
                        continue; // not installed: its version is that of the backed-up installer
                    }

                    var newest = versions.Where(v => Parts(v).Count > 0).OrderByDescending(v => v, Comparer<string>.Create(CompareNumbers)).FirstOrDefault();
                    var bare = Regex.Replace(app.Version, @"\s*\[[^\]]*\]", string.Empty).Trim();
                    if (newest == null || SameVersion(bare, newest) || CompareNumbers(bare, newest) <= 0)
                    {
                        continue;
                    }

                    var label = Regex.Match(app.Version, @"\s*\[[^\]]*\]\s*$").Value.TrimEnd();
                    wrong.Add(new WrongVersion { Game = game, Version = newest + label, Sure = true, Why = "Winget says " + newest + " is installed" });
                }
            }))
            {
                return;
            }

            if (wrong.Count == 0)
            {
                Dlg.Say(api, "All Good", "Every version fits what is really there." + (winget ? string.Empty : "\nWinget didn't answer, so only the portable apps were checked."));
                return;
            }

            var widths = new[] { new GridLength(30), new GridLength(1, GridUnitType.Star), new GridLength(135), new GridLength(150), new GridLength(290) };
            Func<UIElement[], Grid> line = cells =>
            {
                var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                for (var i = 0; i < widths.Length; i++)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[i] });
                    var cell = cells[i] as FrameworkElement;
                    if (cell != null)
                    {
                        cell.VerticalAlignment = VerticalAlignment.Center;
                        Grid.SetColumn(cell, i);
                        grid.Children.Add(cell);
                    }
                }

                return grid;
            };

            var rows = new List<Tuple<WrongVersion, CheckBox, TextBox>>();
            var list = new StackPanel();
            foreach (var each in wrong.OrderBy(w => w.Sure ? 0 : 1).ThenBy(w => w.Game.Name, StringComparer.OrdinalIgnoreCase))
            {
                var tick = new CheckBox { IsChecked = each.Sure };
                var box = Dlg.Field(new TextBox { Text = each.Version, Margin = new Thickness(0, 0, 14, 0) });
                var why = Ui.Muted(each.Why);
                if (!each.Sure)
                {
                    why.Foreground = new SolidColorBrush(Ui.Warn);
                }

                list.Children.Add(line(new UIElement[] { tick, Ui.Text(each.Game.Name), Ui.Muted(each.Game.Version ?? string.Empty), box, why }));
                rows.Add(Tuple.Create(each, tick, box));
            }

            var body = new DockPanel();
            var head = line(new UIElement[] { null, Dlg.ColumnTitle("App"), Dlg.ColumnTitle("Playnite Says"), Dlg.ColumnTitle("Really Installed"), Dlg.ColumnTitle("Why") });
            DockPanel.SetDock(head, Dock.Top);
            body.Children.Add(head);
            body.Children.Add(PageParts.Scroll(list));
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            var fix = new Button { Content = "Correct Ticked", Tag = Look.Primary };
            var window = Dlg.Shell(api, "Check Versions", "Playnite shows a newer version for these than the one really there. Only the version and date in Playnite change here.",
                Dlg.Tile(body, new Thickness(14, 10, 14, 10)), null, cancel, fix);
            window.Width = 920;
            window.Height = Math.Min(680, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "portable-versions");
            fix.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true)
            {
                return;
            }

            var done = 0;
            using (ActivityLog.Group())
            using (api.Database.BufferedUpdate())
            {
                foreach (var row in rows.Where(r => r.Item2.IsChecked == true && r.Item3.Text.Trim().Length > 0))
                {
                    SetVersion(row.Item1.Game, row.Item3.Text.Trim(), row.Item1.Date);
                    done++;
                }
            }

            if (done > 0)
            {
                ages.RunIfOn();
                Toast.Show(api, done + " version(s) corrected. Check for Updates finds the newer ones again.");
            }
        }
    }
}
