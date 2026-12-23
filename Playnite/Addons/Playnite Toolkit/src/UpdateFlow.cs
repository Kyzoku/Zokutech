using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// What happens after a check: the App Updates list (Portable, Winget, Manual), Install Updates with a result for each
    /// app, and Finish Winget Updates. An entry's version changes only once the new version is really there.
    /// </summary>
    internal partial class AppUpdates
    {
        private class UpdateRow
        {
            public Found Found;
            public Game Game;
            public int Section;      // 0 Portable, 1 Winget, 2 Manual
            public string Text;      // what happens
            public bool Warn;
            public bool CanTick = true;
            public bool Tick;
            public string Button;    // "Set Up..."
        }

        private class StepResult
        {
            public bool Ok;
            public string Text;

            public static StepResult Good(string text)
            {
                return new StepResult { Ok = true, Text = text };
            }

            public static StepResult Bad(string text)
            {
                return new StepResult { Text = text };
            }
        }

        // ------------------------------------------------------------ small helpers

        private static T FromUi<T>(Func<T> ask)
        {
            var answer = default(T);
            OnUi(() => { answer = ask(); });
            return answer;
        }

        /// <summary>
        /// Leaves out updates that only wait for UniGetUI. A still newer version goes back on the list, since its
        /// installer has to be backed up again.
        /// </summary>
        private List<Found> Fresh(State state, List<Found> found)
        {
            state.Finish.RemoveAll(f =>
            {
                var game = api.Database.Games.Get(f.Id);
                return game == null || game.Version == f.NewVersion;
            });
            var fresh = found.Where(f => !state.Ignored.Contains(f.Id) && state.Finish.All(w => w.Id != f.Id || w.NewVersion != f.NewVersion)).ToList();
            state.Finish.RemoveAll(w => fresh.Any(f => f.Id == w.Id));
            return fresh;
        }

        private static bool IsWingetApp(App app)
        {
            return app != null && app.Category == "Winget" && app.Source != null && app.Source.StartsWith("winget:", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A winget source's packages: the id, and the installer's file name if it has one.</summary>
        private static List<string[]> WingetPackages(string source)
        {
            return source.Substring(7).Split(';').Where(p => p.Trim().Length > 0).Select(p =>
            {
                var pair = p.Split('>');
                return new[] { pair[0].Trim(), pair.Length > 1 ? pair[1].Trim() : null };
            }).ToList();
        }

        /// <summary>Every installed package Winget knows, with its version. Null if Winget couldn't say.</summary>
        private static Dictionary<string, List<string>> InstalledWinget()
        {
            var temp = Util.NewTempDir();
            try
            {
                var file = Path.Combine(temp, "installed.json");
                Winget("export --output \"" + file + "\" --source winget --include-versions");
                return File.Exists(file) ? ReadExport(Util.ReadText(file)) : null;
            }
            catch (Exception ex)
            {
                Util.Log("Winget updates: couldn't list what is installed: " + ex.Message);
                return null;
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        internal static Dictionary<string, List<string>> ReadExport(string json)
        {
            var all = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var package in JToken.Parse(json).SelectTokens("$..Packages[*]"))
            {
                var id = (string)package["PackageIdentifier"];
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                List<string> versions;
                if (!all.TryGetValue(id, out versions))
                {
                    all[id] = versions = new List<string>();
                }

                var version = (string)package["Version"];
                if (!string.IsNullOrEmpty(version))
                {
                    versions.Add(version);
                }
            }

            return all;
        }

        /// <summary>
        /// Compares what is installed with the new version. Null = none of the packages is installed. An entry for
        /// several packages counts as updated when every installed one is at a version named in the new number.
        /// </summary>
        internal static bool? IsUpdated(IEnumerable<string> ids, Dictionary<string, List<string>> installed, string newVersion, out string now)
        {
            var here = ids.Where(installed.ContainsKey).ToList();
            now = string.Join(", ", here.SelectMany(i => installed[i]).Distinct().ToArray());
            if (here.Count == 0)
            {
                return null;
            }

            var parts = Regex.Split(newVersion ?? string.Empty, @"[|\u2022]");
            return here.All(i => installed[i].Any(v => parts.Any(p => SameVersion(p, v))));
        }

        /// <summary>The entry's web links by name: no Directory, local files or blank spacers. The new version's own page comes first.</summary>
        private static List<KeyValuePair<string, string>> WebLinks(Game game, string releasePage)
        {
            var links = game == null || game.Links == null ? new List<KeyValuePair<string, string>>()
                : game.Links.Where(l => Util.IsUrl(l.Url) && !string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase))
                    .Select(l => new KeyValuePair<string, string>(string.IsNullOrWhiteSpace(l.Name) ? l.Url : l.Name.Trim(), l.Url)).ToList();
            if (Util.IsUrl(releasePage) && links.All(l => !string.Equals(l.Value.TrimEnd('/'), releasePage.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
            {
                links.Insert(0, new KeyValuePair<string, string>("New Version's Page", releasePage));
            }

            return links;
        }

        private static void AddLinks(ItemsControl menu, List<KeyValuePair<string, string>> links)
        {
            foreach (var each in links)
            {
                var link = each;
                var item = new MenuItem { Header = new TextBlock { Text = link.Key }, ToolTip = link.Value };
                item.Click += delegate
                {
                    try
                    {
                        Process.Start(link.Value);
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Couldn't open " + link.Value + ": " + ex.Message);
                    }
                };
                menu.Items.Add(item);
            }
        }

        /// <summary>A button that lists the app's web links, so any of them can be opened without leaving the window.</summary>
        private static Button LinksButton(Game game, string releasePage)
        {
            var links = WebLinks(game, releasePage);
            var button = new Button { Content = "Links \u25BE", Padding = new Thickness(10, 3, 10, 3), IsEnabled = links.Count > 0 };
            var menu = new ContextMenu();
            AddLinks(menu, links);
            Look.Dress(menu);
            button.Click += delegate
            {
                menu.PlacementTarget = button;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            return button;
        }

        private static bool CanRun(Game game)
        {
            return game.IsInstalled && game.GameActions != null && game.GameActions.Any(a => a.IsPlayAction);
        }

        /// <summary>
        /// Starts an app so its own updater can be used. A plain program is started directly: Playnite then doesn't minimize,
        /// and the update list stays in reach. Anything else (a script, several play actions) is left to Playnite.
        /// </summary>
        private void RunApp(Game game)
        {
            try
            {
                var actions = game.GameActions.Where(a => a.IsPlayAction).ToList();
                var file = actions.Count == 1 && actions[0].Type == GameActionType.File ? PlayFile(game, actions[0]) : null;
                if (file == null || !File.Exists(file))
                {
                    api.StartGame(game.Id);
                    return;
                }

                var folder = ExpandFor(game, actions[0].WorkingDir);
                Process.Start(new ProcessStartInfo(file)
                {
                    Arguments = ExpandFor(game, actions[0].Arguments) ?? string.Empty,
                    WorkingDirectory = !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : Path.GetDirectoryName(file),
                    UseShellExecute = true
                });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode != 1223) // 1223: the user said no to the administrator question
                {
                    Dlg.Say(api, game.Name + " Couldn't Be Started", ex.Message);
                }
            }
            catch (Exception ex)
            {
                Dlg.Say(api, game.Name + " Couldn't Be Started", ex.Message);
            }
        }

        private bool AllIgnored(List<Game> games)
        {
            var ignored = Load().Ignored;
            return games.Count > 0 && games.All(g => ignored.Contains(g.Id));
        }

        /// <summary>Ignores these apps' updates, or stops ignoring them when all of them are ignored already.</summary>
        public void ToggleIgnored(List<Game> games)
        {
            var ids = games.Where(IsApp).Select(g => g.Id).ToList();
            if (ids.Count == 0)
            {
                return;
            }

            var ignore = !AllIgnored(games.Where(IsApp).ToList());
            var state = Load();
            state.Ignored.RemoveAll(ids.Contains);
            if (ignore)
            {
                state.Ignored.AddRange(ids);
                state.Pending.RemoveAll(p => ids.Contains(p.Id));
                state.Finish.RemoveAll(p => ids.Contains(p.Id));
                state.Queue.RemoveAll(ids.Contains);
            }

            Save(state);
            appsTicked.RemoveWhere(ids.Contains); // they move to another filter, so a hidden tick must not stay behind
            var what = ids.Count == 1 ? games.First(IsApp).Name : ids.Count + " apps";
            Util.Log((ignore ? "Ignoring updates: " : "No longer ignoring updates: ") + string.Join(", ", games.Where(IsApp).Select(g => g.Name).ToArray()));
            Toast.Show(api, ignore ? "Updates for " + what + " are ignored. To change it: Apps, More, Stop Ignoring Updates." : "Updates for " + what + " are checked again.");
        }

        public string IgnoreLabel(List<Game> games)
        {
            return AllIgnored(games) ? "Stop Ignoring Updates" : "Ignore Updates";
        }

        /// <summary>Writes a new version and date to an entry and takes it off the lists.</summary>
        private void WriteVersion(Found found)
        {
            OnUi(() =>
            {
                var game = api.Database.Games.Get(found.Id);
                if (game != null)
                {
                    logger.Info("Playnite Toolkit app update: " + game.Name + " " + game.Version + " -> " + found.NewVersion);
                    game.Version = found.NewVersion;
                    game.ReleaseDate = new ReleaseDate(found.Date);
                    api.Database.Games.Update(game);
                }
            });
            var state = Load();
            state.Pending.RemoveAll(p => p.Id == found.Id);
            state.Finish.RemoveAll(p => p.Id == found.Id);
            Save(state);
        }

        private static TextBlock Colored(string text, Color color)
        {
            var block = Ui.Text(text);
            block.Foreground = new SolidColorBrush(color);
            return block;
        }

        /// <summary>
        /// One line of a table; the widths are the same in every section. 0 = as wide as the longest text in that column
        /// (the list needs Grid.IsSharedSizeScope), -1 = what is left.
        /// </summary>
        private static Grid FlowLine(double[] widths, params FrameworkElement[] cells)
        {
            var grid = new Grid { MinHeight = 34 };
            for (var i = 0; i < widths.Length; i++)
            {
                var column = new ColumnDefinition { Width = widths[i] < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[i]) };
                if (widths[i] == 0)
                {
                    column.Width = GridLength.Auto;
                    column.MinWidth = 200;
                    column.MaxWidth = 460;
                    column.SharedSizeGroup = "Column" + i;
                }

                grid.ColumnDefinitions.Add(column);
                if (i < cells.Length && cells[i] != null)
                {
                    cells[i].VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(cells[i], i);
                    grid.Children.Add(cells[i]);
                }
            }

            return grid;
        }

        /// <summary>An app's name on one line.</summary>
        private static TextBlock NameText(string name)
        {
            var text = Ui.Text(name);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.ToolTip = name;
            text.Margin = new Thickness(0, 0, 24, 0);
            return text;
        }

        /// <summary>A button inside a table line. Whole-pixel sizes keep its right and bottom edge from being cut off.</summary>
        private static Button RowButton(Button button, double width)
        {
            button.MinWidth = width;
            button.Height = 26;
            button.Padding = new Thickness(8, 0, 8, 0);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.UseLayoutRounding = true;
            button.SnapsToDevicePixels = true;
            return button;
        }

        private static Border Ruled(UIElement child)
        {
            return new Border { BorderBrush = Tk.TileBorderBrush, BorderThickness = new Thickness(0, 1, 0, 0), Child = child };
        }

        // ------------------------------------------------------------ the App Updates list

        public void ReviewPending()
        {
            var state = Load();
            if (state.Finish.Count > 0 || state.Pending.Count > 0)
            {
                LookForUpdated(state.Finish.Count > 0);
            }

            Review(new List<string>());
        }

        private void Review(List<string> problems)
        {
            var ticks = new Dictionary<Guid, bool>(); // kept while the list is redrawn after a setup
            while (ShowUpdates(problems, ticks))
            {
            }
        }

        private List<UpdateRow> UpdateRows(State state)
        {
            var apps = Apps(state).ToDictionary(a => a.Id);
            var setups = LoadPortable();
            var running = RunningFiles();
            var rows = new List<UpdateRow>();
            foreach (var found in state.Pending.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                App app;
                var game = api.Database.Games.Get(found.Id);
                if (game == null || !apps.TryGetValue(found.Id, out app))
                {
                    continue;
                }

                var row = new UpdateRow { Found = found, Game = game };
                if (IsPortable(game))
                {
                    PortableSetup setup;
                    if (setups.TryGetValue(game.Id, out setup) && CanUpdate(setup, app.Source))
                    {
                        string problem;
                        var root = PortableRoot(game, out problem);
                        row.Tick = found.Sure;
                        row.Text = "Replaces the files" +
                            (root != null && running.Any(r => PortableFiles.Inside(r, root)) ? " (running, will be restarted)" : string.Empty) +
                            (setup.Reviewed ? string.Empty : " (you see a preview first)");
                    }
                    else if (setup == null && HasSteps(game, app.Source))
                    {
                        row.Section = 2; // updated by the user, with the installer
                        row.Text = "Run its installer, then mark it";
                        row.Button = "How To...";
                    }
                    else
                    {
                        row.CanTick = false;
                        row.Warn = true;
                        row.Text = "Needs setup first, or update it yourself";
                        row.Button = "Set Up...";
                    }
                }
                else if (IsWingetApp(app))
                {
                    row.Section = 1;
                    row.Tick = found.Sure;
                    row.Text = game.IsInstalled ? (state.ByUniGetUI ? "Backs up the installer, then UniGetUI" : "Backs up the installer and installs it") : "Backs up the installer (not installed here)";
                }
                else if (!state.ByUniGetUI && game.IsInstalled && WingetId(app.Source) != null && StepsFor(game, app.Source) == null)
                {
                    row.Section = 1;
                    row.Tick = found.Sure;
                    row.Text = "Installs it";
                }
                else
                {
                    row.Section = 2;
                    row.Button = StepsFor(game, app.Source, found.Download) != null ? "How To..." : null;
                    row.Text = found.Rolling ? "A newer build is out (" + Day(found.Date) + ")" : "Marks it as updated";
                }

                rows.Add(row);
            }

            return rows;
        }

        /// <summary>Shows the list. True = draw it again (an app was set up or marked).</summary>
        private bool ShowUpdates(List<string> problems, Dictionary<Guid, bool> ticks)
        {
            var state = Load();
            var rows = UpdateRows(state);
            if (rows.Count == 0 && problems.Count == 0)
            {
                if (state.Finish.Count > 0)
                {
                    FinishWinget();
                }
                else
                {
                    Toast.Show(api, "No app updates waiting.");
                }

                return false;
            }

            var again = false;
            Window window = null;
            var widths = new[] { 34.0, 0, 250, -1, 290 };
            var titles = new[] { "Portable", "Winget", "Manual" };
            var body = new StackPanel { UseLayoutRounding = true };
            Grid.SetIsSharedSizeScope(body, true);
            var boxes = new List<Tuple<UpdateRow, CheckBox>>();
            var install = new Button { Tag = Look.Primary };
            var changes = new List<Action>(); // each section's own count
            Action count = () =>
            {
                var ticked = boxes.Count(b => b.Item2.IsChecked == true);
                install.Content = ticked > 0 && boxes.Where(b => b.Item2.IsChecked == true).All(b => b.Item1.Section == 2) ? "Mark as Updated (" + ticked + ")" : "Install Updates (" + ticked + ")";
                install.IsEnabled = ticked > 0;
                changes.ForEach(c => c());
            };

            for (var s = 0; s < titles.Length; s++)
            {
                var section = s;
                var some = rows.Where(r => r.Section == section).ToList();
                var byHand = section == 2 ? Due(state).Count : 0;
                if (some.Count == 0 && byHand == 0)
                {
                    continue;
                }

                var panel = new StackPanel();
                var all = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), IsEnabled = some.Any(r => r.CanTick), ToolTip = "Tick or untick this section" };
                var title = Ui.Bold(titles[section]);
                title.FontSize = 15;
                title.Margin = new Thickness(0, 0, 12, 0);
                var note = Ui.Muted(string.Empty);
                note.VerticalAlignment = VerticalAlignment.Center;
                var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                head.Children.Add(all);
                head.Children.Add(title);
                head.Children.Add(note);
                if (section == 0 && some.Any(r => !r.CanTick))
                {
                    var setAll = RowButton(new Button { Content = "Set Up All", Margin = new Thickness(14, 0, 0, 0), ToolTip = "Sets up every portable app where nothing has to be decided" }, 90);
                    setAll.Click += delegate
                    {
                        SetUpAll();
                        again = true;
                        window.Close();
                    };
                    head.Children.Add(setAll);
                }
                panel.Children.Add(head);
                if (some.Count > 0)
                {
                    panel.Children.Add(FlowLine(widths, null, Dlg.ColumnTitle("App"), Dlg.ColumnTitle("Version"), Dlg.ColumnTitle("What Happens")));
                }

                var mine = new List<CheckBox>();
                foreach (var each in some)
                {
                    var row = each;
                    bool before;
                    var box = new CheckBox { IsEnabled = row.CanTick, IsChecked = row.CanTick && (ticks.TryGetValue(row.Found.Id, out before) ? before : row.Tick) };
                    box.Click += delegate
                    {
                        ticks[row.Found.Id] = box.IsChecked == true;
                        count();
                    };
                    mine.Add(box);
                    boxes.Add(Tuple.Create(row, box));

                    var version = Ui.Text((string.IsNullOrEmpty(row.Found.OldVersion) ? "none" : row.Found.OldVersion) + "  \u2192  " + (row.Found.Rolling ? "newer build" : row.Found.NewVersion));
                    version.ToolTip = row.Found.Rolling ? "This project doesn't number its newest build. The version is read from the program after you update it." : row.Found.DateGuessed ? "No release date was given" : "Released " + Day(row.Found.Date);
                    version.Margin = new Thickness(0, 0, 10, 0);
                    var what = row.Warn ? Colored(row.Text, Ui.Warn) : Ui.Muted(row.Text);
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 2, 3) };
                    if (row.Button != null)
                    {
                        var button = RowButton(new Button { Content = row.Button }, 80);
                        button.Click += delegate
                        {
                            if (section == 2)
                            {
                                if (ShowSteps(row))
                                {
                                    ticks.Remove(row.Found.Id);
                                    again = true;
                                    window.Close();
                                }
                            }
                            else if (SetUpOne(row.Game))
                            {
                                ticks.Remove(row.Found.Id);
                                again = true;
                                window.Close();
                            }
                        };
                        button.Margin = new Thickness(0, 0, section == 2 ? 6 : 0, 0);
                        buttons.Children.Add(button);
                    }

                    {
                        var menu = new ContextMenu();
                        if (section == 2)
                        {
                            if (CanRun(row.Game))
                            {
                                var start = RowButton(new Button { Content = "Run", Margin = new Thickness(0, 0, 6, 0), ToolTip = "Start it to use its own updater. This list stays open." }, 60);
                                start.Click += delegate
                                {
                                    RunApp(row.Game);
                                    box.IsChecked = true; // the next step is marking it
                                    ticks[row.Found.Id] = true;
                                    count();
                                };
                                buttons.Children.Add(start);
                            }

                            buttons.Children.Add(RowButton(LinksButton(row.Game, row.Found.Page), 80));
                        }
                        else
                        {
                            if (CanRun(row.Game))
                            {
                                var start = new MenuItem { Header = "Run App" };
                                start.Click += delegate { RunApp(row.Game); };
                                menu.Items.Add(start);
                            }

                            var links = WebLinks(row.Game, row.Found.Page);
                            if (links.Count > 0)
                            {
                                AddLinks(menu, links);
                                menu.Items.Add(new Separator());
                            }
                        }

                        var mark = new MenuItem { Header = "I Updated It Myself..." };
                        mark.Click += delegate
                        {
                            if (Dlg.Ask(api, "Mark " + row.Found.Name + " as Updated?", "Only do this if you already updated it yourself. This just changes the version in Playnite.",
                                    "Cancel", "Mark as Updated") == 1)
                            {
                                MarkByProgram(row);
                                again = true;
                                window.Close();
                            }
                        };
                        if (section == 0)
                        {
                            menu.Items.Add(mark); // for apps updated some other way
                            if (!InPortableCategory(row.Game))
                            {
                                var back = new MenuItem { Header = "Stop Letting the Toolkit Update It" };
                                back.Click += delegate
                                {
                                    ForgetSetup(row.Game);
                                    again = true;
                                    window.Close();
                                };
                                menu.Items.Add(back);
                            }
                        }
                        else if (section == 2 && row.Button == null && CanSetUp(row.Game))
                        {
                            var take = new MenuItem { Header = "Let the Toolkit Update It..." };
                            take.Click += delegate
                            {
                                if (SetUpOne(row.Game))
                                {
                                    ticks.Remove(row.Found.Id);
                                    again = true;
                                    window.Close();
                                }
                            };
                            menu.Items.Add(take);
                        }

                        if (section == 2)
                        {
                            var steps = new MenuItem { Header = "Update Steps..." };
                            steps.Click += delegate
                            {
                                EditSteps(new List<Game> { row.Game });
                                again = true;
                                window.Close();
                            };
                            menu.Items.Add(steps);
                        }

                        var ignore = new MenuItem { Header = "Ignore Updates" };
                        ignore.Click += delegate
                        {
                            ToggleIgnored(new List<Game> { row.Game });
                            again = true;
                            window.Close();
                        };
                        menu.Items.Add(ignore);
                        Look.Dress(menu);
                        var more = RowButton(new Button { Content = "\u22EF", Margin = new Thickness(6, 0, 0, 0), ToolTip = "More" }, 36);
                        more.Click += delegate
                        {
                            menu.PlacementTarget = more;
                            menu.IsOpen = true;
                        };
                        buttons.Children.Add(more);
                    }

                    panel.Children.Add(Ruled(FlowLine(widths, box, NameText(row.Found.Name), version, what, buttons)));
                }

                if (byHand > 0)
                {
                    var line = new DockPanel { MinHeight = 34, LastChildFill = false };
                    var text = Ui.Muted(byHand + (byHand == 1 ? " more app is" : " more apps are") + " due for a check by hand; the Toolkit can't look those up.");
                    text.VerticalAlignment = VerticalAlignment.Center;
                    var openDue = RowButton(new Button { Content = "Open List", Margin = new Thickness(0, 0, 2, 0) }, 90);
                    openDue.Click += delegate
                    {
                        ShowManual();
                        again = true;
                        window.Close();
                    };
                    DockPanel.SetDock(openDue, Dock.Right);
                    line.Children.Add(openDue);
                    line.Children.Add(text);
                    panel.Children.Add(Ruled(line));
                }

                all.Click += delegate
                {
                    foreach (var pair in boxes.Where(b => b.Item1.Section == section && b.Item1.CanTick))
                    {
                        pair.Item2.IsChecked = all.IsChecked == true;
                        ticks[pair.Item1.Found.Id] = all.IsChecked == true;
                    }

                    count();
                };
                changes.Add(() =>
                {
                    var on = mine.Count(b => b.IsChecked == true);
                    all.IsChecked = on > 0 && on == mine.Count(b => b.IsEnabled);
                    note.Text = section == 2 ? "Run the app or open its page to update it, then tick it here." : on + " of " + some.Count + " ticked";
                });

                var tile = Dlg.Tile(panel, new Thickness(16, 12, 16, 10));
                tile.Margin = new Thickness(0, 0, 0, 14);
                body.Children.Add(tile);
            }

            if (problems.Count > 0)
            {
                var text = Ui.Muted(string.Join("\n", problems.ToArray()));
                text.MaxWidth = double.PositiveInfinity;
                body.Children.Add(PageParts.Card("Couldn't Check", "Try these again later.", text));
            }

            var close = new Button { Content = "Close", IsCancel = true };
            var direct = Dlg.Switch(new CheckBox { IsChecked = !state.ByUniGetUI, VerticalAlignment = VerticalAlignment.Center });
            direct.Click += delegate
            {
                var latest = Load();
                latest.ByUniGetUI = direct.IsChecked != true;
                Save(latest);
                again = true;
                window.Close(); // the list says what happens, so draw it again
            };
            var directText = Ui.Text("Install Winget Updates Here");
            directText.VerticalAlignment = VerticalAlignment.Center;
            directText.Margin = new Thickness(8, 0, 0, 0);
            directText.ToolTip = "Off: only back up the installers, and update in UniGetUI yourself";
            var footer = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            footer.Children.Add(direct);
            footer.Children.Add(directText);
            window = Dlg.Shell(api, "App Updates", rows.Count + " found. Nothing changes until you choose Install Updates.", PageParts.Scroll(body), footer, close, install);
            window.Width = 1180;
            window.Height = Math.Min(820, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "app-updates");
            install.Click += delegate { window.DialogResult = true; };
            count();
            if (window.ShowDialog() != true)
            {
                return again;
            }

            var chosen = boxes.Where(b => b.Item2.IsChecked == true).Select(b => b.Item1).ToList();
            if (chosen.All(r => r.Section == 2))
            {
                // only marks apps the user updated, so there is nothing to watch: write the versions and show the list again
                var marked = new List<string>();
                foreach (var row in chosen)
                {
                    var written = MarkByProgram(row);
                    ticks.Remove(row.Found.Id);
                    if (written != null)
                    {
                        marked.Add(row.Found.Name + " is now " + written + ".");
                    }
                }

                ages.RunIfOn();
                if (marked.Count > 0)
                {
                    Toast.Show(api, marked.Count == 1 ? marked[0] : marked.Count + " apps marked as updated.");
                }

                return Load().Pending.Count > 0;
            }

            InstallUpdates(chosen);
            return false;
        }

        // ------------------------------------------------------------ Install Updates

        /// <summary>The right-click and Apps page button: updates the chosen portable apps, setting them up first if needed.</summary>
        public void UpdatePortable(List<Game> games)
        {
            var portable = games.Where(IsPortable).OrderBy(g => g.Name).ToList();
            if (portable.Count == 0)
            {
                Dlg.Say(api, "Not Set Up", "This is for apps in the category \"Apps (Portable)\" and apps with a Portable Setup.");
                return;
            }

            var ignored = Load().Ignored;
            if (portable.All(g => ignored.Contains(g.Id)))
            {
                Dlg.Say(api, "Updates Are Ignored", "Choose Stop Ignoring Updates first (Apps, More).");
                return;
            }

            var rows = new List<UpdateRow>();
            foreach (var game in portable.Where(g => !ignored.Contains(g.Id)))
            {
                string source;
                Load().Sources.TryGetValue(game.Id, out source);
                PortableSetup setup;
                LoadPortable().TryGetValue(game.Id, out setup);
                var ready = CanUpdate(setup, source);
                if (!ready && setup == null && HasSteps(game, source))
                {
                    UpdateBySteps(game); // it updates with its installer
                    continue;
                }

                if (ready ? !VersionChecked(game) : !SetUpOne(game))
                {
                    continue;
                }

                var found = Load().Pending.FirstOrDefault(p => p.Id == game.Id) ?? new Found { Id = game.Id, Name = game.Name, OldVersion = game.Version };
                rows.Add(new UpdateRow { Found = found, Game = game });
            }

            if (rows.Count > 0)
            {
                InstallUpdates(rows);
            }
        }

        /// <summary>Looks for a newer version of one app and shows how it is updated.</summary>
        private void UpdateBySteps(Game game)
        {
            var found = Load().Pending.FirstOrDefault(p => p.Id == game.Id);
            if (found == null)
            {
                var app = Apps(Load()).FirstOrDefault(a => a.Id == game.Id);
                var all = new List<Found>();
                var problems = new List<string>();
                if (app != null && Checkable(app))
                {
                    if (!Work("Checking " + game.Name + "...", "Couldn't Check for an Update", progress => Check(new List<App> { app }, all, problems, progress.CancelToken, null)))
                    {
                        return;
                    }

                    if (problems.Count > 0)
                    {
                        Dlg.Say(api, "Couldn't Check for an Update", string.Join("\n", problems.ToArray()));
                        return;
                    }
                }

                found = all.FirstOrDefault();
                if (found == null)
                {
                    Dlg.Say(api, game.Name + " Is Up to Date", app != null && Checkable(app) ? "There is no newer version than " + game.Version + "." : "It has no source to check, so no newer version is known.");
                    return;
                }

                var state = Load();
                state.Pending.RemoveAll(p => p.Id == game.Id);
                state.Pending.Add(found);
                Save(state);
            }

            ShowSteps(new UpdateRow { Found = found, Game = game, Section = 2 });
        }

        private void InstallUpdates(List<UpdateRow> rows)
        {
            rows = rows.OrderBy(r => r.Section).ThenBy(r => r.Found.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var portable = rows.Where(r => r.Section == 0).ToList();
            var closeRunning = false;
            if (portable.Count > 0)
            {
                var files = RunningFiles();
                var running = portable.Where(r =>
                {
                    string problem;
                    var root = PortableRoot(r.Game, out problem);
                    return root != null && files.Any(f => PortableFiles.Inside(f, root));
                }).Select(r => " - " + r.Game.Name).ToList();
                if (running.Count > 0)
                {
                    var answer = Dlg.Ask(api, running.Count == 1 ? "1 App Is Running" : running.Count + " Apps Are Running",
                        "These have to close to be updated. The Toolkit can start them again afterwards. Save your work in them first.\n" + string.Join("\n", running.ToArray()),
                        "Cancel", "Skip These", "Close and Restart");
                    if (answer <= 0)
                    {
                        return;
                    }

                    closeRunning = answer == 2;
                }

                if (!TakePortable())
                {
                    return;
                }
            }

            // ---- the window: one line per app, filled in as the work goes
            var widths = new[] { 34.0, 0, -1 };
            var marks = new List<TextBlock>();
            var results = new List<TextBlock>();
            var list = new StackPanel { UseLayoutRounding = true };
            Grid.SetIsSharedSizeScope(list, true);
            list.Children.Add(FlowLine(widths, null, Dlg.ColumnTitle("App"), Dlg.ColumnTitle("Result")));
            foreach (var row in rows)
            {
                var mark = Ui.Muted("\u00B7");
                var result = Ui.Muted("Waiting");
                result.MaxWidth = double.PositiveInfinity;
                marks.Add(mark);
                results.Add(result);
                list.Children.Add(Ruled(FlowLine(widths, mark, NameText(row.Found.Name), result)));
            }

            var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = rows.Count, Margin = new Thickness(0, 14, 0, 0), BorderThickness = new Thickness(0), Foreground = new SolidColorBrush(Tk.Lift), Background = Tk.ControlBrush };
            var body = new DockPanel();
            DockPanel.SetDock(bar, Dock.Bottom);
            body.Children.Add(bar);
            body.Children.Add(Dlg.Tile(PageParts.Scroll(list), new Thickness(16, 8, 16, 10)));
            var done = Ui.Muted(string.Empty);
            done.VerticalAlignment = VerticalAlignment.Center;
            var stop = new Button { Content = "Stop" };
            var next = new Button { Content = "Finish Winget Updates...", Tag = Look.Primary, Visibility = Visibility.Collapsed };
            var window = Dlg.Shell(api, "Installing Updates", "Stop cancels a download, but files being replaced are always finished.", body, done, stop, next);
            window.Width = 900;
            window.Height = Math.Min(640, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "app-installing");

            var working = true;
            var goOn = false;
            var cancel = new CancellationTokenSource();
            Action halt = () =>
            {
                stop.IsEnabled = false;
                stop.Content = "Stopping...";
                cancel.Cancel();
            };
            stop.Click += delegate
            {
                if (working)
                {
                    halt();
                }
                else
                {
                    window.Close();
                }
            };
            next.Click += delegate
            {
                goOn = true;
                window.Close();
            };
            window.Closing += (s, e) =>
            {
                if (working)
                {
                    e.Cancel = true;
                    if (stop.IsEnabled)
                    {
                        halt();
                    }
                }
            };

            Action<int, string, string, Color?> show = (index, mark, text, color) => OnUi(() =>
            {
                var brush = color.HasValue ? new SolidColorBrush(color.Value) : (Brush)new SolidColorBrush(Tk.Text);
                marks[index].Text = mark;
                results[index].Text = text;
                marks[index].Foreground = results[index].Foreground = brush;
            });
            window.Loaded += delegate
            {
                done.Text = "0 of " + rows.Count + " done";
                Task.Run(() =>
                {
                    Dictionary<string, List<string>> installed = null;
                    var asked = false;
                    try
                    {
                        for (var i = 0; i < rows.Count; i++)
                        {
                            var index = i;
                            var row = rows[i];
                            StepResult result;
                            if (cancel.IsCancellationRequested)
                            {
                                result = StepResult.Bad("Not started");
                            }
                            else
                            {
                                Action<string> say = text => show(index, "\u2026", text, null);
                                say("Starting...");
                                try
                                {
                                    if (row.Section == 1 && !asked)
                                    {
                                        say("Asking Winget what is installed...");
                                        installed = InstalledWinget();
                                        asked = true;
                                    }

                                    result = row.Section == 0 ? InstallPortable(row, closeRunning, cancel.Token, say)
                                        : row.Section == 1 ? InstallWinget(row, installed, cancel.Token, say)
                                        : MarkUpdated(row);
                                }
                                catch (OperationCanceledException)
                                {
                                    result = StepResult.Bad("Stopped; nothing was changed");
                                }
                                catch (Exception ex)
                                {
                                    logger.Warn(ex, "Playnite Toolkit: couldn't update " + row.Found.Name);
                                    result = StepResult.Bad("Not updated: " + Explain(ex));
                                }

                                Util.Log("Update: " + row.Found.Name + ": " + result.Text);
                            }

                            show(index, result.Ok ? "\u2713" : "!", result.Text, result.Ok ? Ui.Good : Ui.Warn);
                            OnUi(() =>
                            {
                                bar.Value = index + 1;
                                done.Text = (index + 1) + " of " + rows.Count + " done";
                            });
                        }
                    }
                    finally
                    {
                        if (portable.Count > 0)
                        {
                            Interlocked.Exchange(ref portableBusy, 0);
                        }

                        OnUi(() =>
                        {
                            working = false;
                            stop.IsEnabled = true;
                            stop.Content = "Close";
                            next.Visibility = Load().Finish.Count > 0 && rows.Any(r => r.Section == 1) ? Visibility.Visible : Visibility.Collapsed;
                        });
                    }
                });
            };

            Dlg.Host = window; // questions during the work open on top of this window
            try
            {
                window.ShowDialog();
            }
            finally
            {
                Dlg.Host = null;
                cancel.Dispose();
            }

            ages.RunIfOn();
            if (goOn)
            {
                FinishWinget();
            }
        }

        private StepResult MarkUpdated(UpdateRow row)
        {
            var written = FromUi(() => MarkByProgram(row));
            return written == null ? StepResult.Bad("Left on the list") : StepResult.Good("Marked as " + written);
        }

        private StepResult InstallPortable(UpdateRow row, bool closeRunning, CancellationToken cancel, Action<string> say)
        {
            var game = row.Game;
            PortableSetup setup;
            string problem;
            if (!LoadPortable().TryGetValue(game.Id, out setup))
            {
                return StepResult.Bad("Needs setup first");
            }

            var root = PortableRoot(game, out problem);
            if (root == null || !Directory.Exists(setup.Folder) || !PortableFiles.Inside(setup.Folder, root) ||
                (PortableFiles.Inside(root, setup.Folder) && PortableFiles.HasWrapper(root)))
            {
                return StepResult.Bad(problem ?? "Its folder isn't the one from Portable Setup. Set it up again.");
            }

            if (!closeRunning && RunningFrom(root).Count > 0)
            {
                return StepResult.Bad("Skipped: it's running");
            }

            var temp = Util.NewTempDir();
            try
            {
                Prepared ready;
                try
                {
                    var last = -1L;
                    ready = Prepare(game, root, setup, temp, cancel, say, (got, size) =>
                    {
                        var percent = size > 0 ? got * 100 / size : 0;
                        if (percent != last)
                        {
                            last = percent;
                            say("Downloading  " + percent + "% of " + Util.FormatSize(size));
                        }
                    });
                }
                catch (PortableFiles.LayoutException ex)
                {
                    return StepResult.Bad("Not updated: " + ex.Message + " If it keeps happening, open Portable Setup and pick the file again.");
                }

                if (ready == null)
                {
                    return StepResult.Good("You already have the newest version");
                }

                if (!setup.Reviewed || Count(ready.Plan, PortableFiles.Act.Look) > 0)
                {
                    say("Waiting for you to look at the preview");
                    if (!FromUi(() => Preview(game, ready)))
                    {
                        return StepResult.Bad("Skipped");
                    }
                }

                var restart = RunningFrom(root).Count > 0;
                if (restart && !closeRunning)
                {
                    return StepResult.Bad("Skipped: it's running");
                }

                if (restart)
                {
                    say("Closing it...");
                    if (!CloseQuietly(root, game, setup))
                    {
                        return StepResult.Bad("Skipped: it didn't close");
                    }
                }

                cancel.ThrowIfCancellationRequested();
                try
                {
                    say("Replacing its files...");
                    Install(game, ready);
                }
                finally
                {
                    if (restart)
                    {
                        StartApp(game, root, setup.Folder);
                    }
                }

                return StepResult.Good("Updated to " + ready.Found.NewVersion + (restart ? ", restarted" : string.Empty));
            }
            finally
            {
                Util.DeleteDir(temp);
            }
        }

        /// <summary>Closes an app the user agreed to close. Forcing it is asked once per app, then remembered.</summary>
        private bool CloseQuietly(string root, Game game, PortableSetup setup)
        {
            Func<int, bool> closed = seconds =>
            {
                for (var i = 0; i < seconds * 4; i++)
                {
                    if (RunningFrom(root).Count == 0)
                    {
                        return true;
                    }

                    Thread.Sleep(250);
                }

                return RunningFrom(root).Count == 0;
            };
            var windows = 0;
            RememberRunning(root, RunningFrom(root));
            foreach (var process in RunningFrom(root))
            {
                try
                {
                    windows += process.CloseMainWindow() ? 1 : 0;
                }
                catch (Exception)
                {
                    // no window, or already gone
                }
            }

            if (closed(windows > 0 ? 5 : 1))
            {
                return true;
            }

            AskToExit(RunningFrom(root)); // a tray app: closing its window only hides it
            if (closed(3))
            {
                return true;
            }

            if (!setup.ForceClose)
            {
                if (FromUi(() => Dlg.Ask(api, game.Name + " Didn't Close", "It was asked to exit but is still running. It may be asking you something.\n" +
                        "Force Close loses anything unsaved in it. The Toolkit remembers this for " + game.Name + " and won't ask again.",
                        "Skip It", "Force Close")) != 1)
                {
                    return false;
                }

                setup.ForceClose = true;
                SavePortable(game.Id, setup);
            }

            foreach (var process in RunningFrom(root))
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex)
                {
                    Util.Log("Portable update: couldn't close " + game.Name + ": " + ex.Message);
                }
            }

            return closed(5);
        }

        private StepResult InstallWinget(UpdateRow row, Dictionary<string, List<string>> installed, CancellationToken cancel, Action<string> say)
        {
            var game = row.Game;
            var app = Apps(Load()).FirstOrDefault(a => a.Id == game.Id);
            if (app == null || !IsWingetSource(app.Source))
            {
                return StepResult.Bad("It has no winget: source any more");
            }

            var packages = WingetPackages(app.Source);
            var keeps = IsWingetApp(app); // only the Winget category keeps its installers
            string problem = null;
            if (keeps)
            {
                say("Getting the installer...");
                problem = BackUpInstaller(game, packages, cancel);
            }

            var state = Load();
            if (!keeps)
            {
                // nothing to back up
            }
            else if (problem == null)
            {
                state.Queue.RemoveAll(id => id == game.Id);
                state.Have[game.Id] = row.Found.Date;
            }
            else if (!state.Queue.Contains(game.Id))
            {
                state.Queue.Add(game.Id); // stays under Installers to Download
            }

            Save(state);

            string now = null;
            var updated = installed == null ? null : IsUpdated(packages.Select(p => p[0]), installed, row.Found.NewVersion, out now);
            if (updated == true)
            {
                WriteVersion(row.Found); // the program was already updated
                return !keeps ? StepResult.Good("Already installed, so the version is updated") : problem == null ? StepResult.Good("Installer backed up; already installed, so the version is updated") : StepResult.Bad("Already installed, but the installer wasn't backed up: " + problem);
            }

            if (updated == null && !game.IsInstalled)
            {
                if (problem != null)
                {
                    return StepResult.Bad("Installer not backed up: " + problem);
                }

                WriteVersion(row.Found); // the installer is the only copy, so its version counts
                return StepResult.Good("Installer backed up, version updated");
            }

            if (packages.Any(p => BecomesStoreApp(p[0])))
            {
                // Windows would keep it somewhere else, with new settings, and shortcuts to the old program stop working
                return StepResult.Bad("Not updated: Winget now only has it as a Microsoft Store style package, which replaces the normal program and moves it. " +
                    "Update it from its own page, or give it a GitHub source. Don't update it in UniGetUI either");
            }

            string failed = null;
            if (!Load().ByUniGetUI)
            {
                foreach (var package in packages)
                {
                    cancel.ThrowIfCancellationRequested();
                    say("Installing it (Windows may ask for permission)...");
                    failed = UpgradeByWinget(package[0], cancel) ?? failed;
                }

                say("Checking what is installed now...");
                var after = InstalledWinget();
                updated = after == null ? null : IsUpdated(packages.Select(p => p[0]), after, row.Found.NewVersion, out now);
                if (updated == true || (updated == null && failed == null))
                {
                    WriteVersion(row.Found);
                    return problem == null ? StepResult.Good("Updated to " + row.Found.NewVersion) : StepResult.Bad("Updated, but its installer wasn't backed up: " + problem);
                }

                failed = failed ?? "it is still " + now;
                if (!keeps)
                {
                    return StepResult.Bad("Not updated: " + failed + ". Use Run or its page instead.");
                }
            }

            state = Load();
            state.Pending.RemoveAll(p => p.Id == game.Id);
            state.Finish.RemoveAll(p => p.Id == game.Id);
            state.Finish.Add(row.Found);
            Save(state);
            if (failed != null)
            {
                return StepResult.Bad("Not installed: " + failed + ". " + (problem == null ? "Its installer is backed up. " : string.Empty) + "Try it in UniGetUI");
            }

            return problem == null ? StepResult.Good("Installer backed up. Next: UniGetUI") : StepResult.Bad("Installer not backed up (" + problem + "). Next: UniGetUI");
        }

        /// <summary>Puts the new installer in the app's backup folder. Null when it worked, otherwise why not.</summary>
        private string BackUpInstaller(Game game, List<string[]> packages, CancellationToken cancel)
        {
            var link = game.Links == null ? null
                : game.Links.FirstOrDefault(l => string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase));
            if (link == null || string.IsNullOrEmpty(link.Url) || !Directory.Exists(link.Url))
            {
                return link == null ? "no Directory link; add one, then choose Download Installer" : "its backup folder wasn't found";
            }

            if (packages.Count > 1 && packages.Any(p => p[1] == null))
            {
                return "several packages, so each needs a file name in its source";
            }

            foreach (var package in packages)
            {
                try
                {
                    Fetch(link.Url, package[0], package[1], cancel);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: couldn't download " + package[0]);
                    return ex.Message;
                }
            }

            return null;
        }

        // ------------------------------------------------------------ Finish Winget Updates

        public void FinishWinget()
        {
            var state = Load();
            Fresh(state, new List<Found>()); // drops entries that were deleted or already have the version
            Save(state);
            if (state.Finish.Count == 0)
            {
                Toast.Show(api, "No Winget updates to finish.");
                return;
            }

            var apps = Apps(state).ToDictionary(a => a.Id);
            var widths = new[] { 34.0, 0, 190, 190, -1 };
            var list = new StackPanel { UseLayoutRounding = true };
            Grid.SetIsSharedSizeScope(list, true);
            var boxes = new List<Tuple<Found, CheckBox>>();
            var finish = new Button { Tag = Look.Primary };
            Action count = () =>
            {
                var ticked = boxes.Count(b => b.Item2.IsChecked == true);
                finish.Content = "Finish Updating (" + ticked + ")";
                finish.IsEnabled = ticked > 0;
            };
            Action check = () =>
            {
                Dictionary<string, List<string>> installed = null;
                Work("Asking Winget what is installed...", "Couldn't Ask Winget", progress => installed = InstalledWinget());
                list.Children.Clear();
                boxes.Clear();
                list.Children.Add(FlowLine(widths, null, Dlg.ColumnTitle("App"), Dlg.ColumnTitle("New Version"), Dlg.ColumnTitle("Installed Now")));
                foreach (var found in state.Finish.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    App app;
                    string now = null;
                    bool? updated = null;
                    if (installed != null && apps.TryGetValue(found.Id, out app) && IsWingetApp(app))
                    {
                        updated = IsUpdated(WingetPackages(app.Source).Select(p => p[0]), installed, found.NewVersion, out now);
                    }

                    var box = new CheckBox { IsChecked = updated == true };
                    box.Click += delegate { count(); };
                    boxes.Add(Tuple.Create(found, box));
                    var status = updated == true ? Colored("Updated", Ui.Good) : updated == false ? Colored("Still the old version", Ui.Warn)
                        : Colored(installed == null ? "Winget didn't answer; tick it if it's updated" : "Winget doesn't list it; tick it if it's updated", Ui.Warn);
                    list.Children.Add(Ruled(FlowLine(widths, box, NameText(found.Name), Ui.Text(found.NewVersion), Ui.Muted(string.IsNullOrEmpty(now) ? "?" : now), status)));
                }

                count();
            };

            var body = new DockPanel();
            var hint = Ui.Muted("Only ticked apps get the new version number. The rest stay on this list until they are updated.");
            hint.MaxWidth = double.PositiveInfinity;
            hint.Margin = new Thickness(2, 12, 0, 0);
            DockPanel.SetDock(hint, Dock.Bottom);
            body.Children.Add(hint);
            body.Children.Add(Dlg.Tile(PageParts.Scroll(list), new Thickness(16, 8, 16, 10)));

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            var open = new Button { Content = "Open UniGetUI", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
            open.Click += delegate { OpenUniGetUI(apps.Values); };
            var retry = new Button { Content = "Check Again", Padding = new Thickness(16, 6, 16, 6) };
            retry.Click += delegate { check(); };
            left.Children.Add(open);
            left.Children.Add(retry);
            var later = new Button { Content = "Later", IsCancel = true };
            var window = Dlg.Shell(api, "Finish Winget Updates", "Update these in UniGetUI, then come back and choose Check Again.", body, left, later, finish);
            window.Width = 960;
            window.Height = Math.Min(600, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "app-finish");
            finish.Click += delegate { window.DialogResult = true; };
            check();
            if (window.ShowDialog() != true)
            {
                return;
            }

            var ticked2 = boxes.Where(b => b.Item2.IsChecked == true).Select(b => b.Item1).ToList();
            ticked2.ForEach(WriteVersion);
            Util.Log("Winget updates finished: " + string.Join(", ", ticked2.Select(f => f.Name + " " + f.NewVersion).ToArray()));
            ages.RunIfOn();
            var rest = Load().Finish.Count;
            Toast.Show(api, ticked2.Count + " app(s) finished." + (rest > 0 ? " " + rest + " still waiting." : string.Empty));
        }

        private void OpenUniGetUI(IEnumerable<App> apps)
        {
            // its own Playnite entry knows where it is; otherwise the usual places
            var entry = apps.FirstOrDefault(a => a.Source != null && a.Source.IndexOf("UniGetUI", StringComparison.OrdinalIgnoreCase) >= 0);
            var game = entry == null ? null : api.Database.Games.Get(entry.Id);
            var places = new List<string> { game == null ? null : DerivedFile(game) };
            places.AddRange(new[] { "ProgramW6432", "ProgramFiles", "LOCALAPPDATA" }.Select(Environment.GetEnvironmentVariable).Where(p => !string.IsNullOrEmpty(p))
                .SelectMany(p => new[] { Path.Combine(p, "UniGetUI", "UniGetUI.exe"), Path.Combine(p, "Programs", "UniGetUI", "UniGetUI.exe") }));
            var file = places.FirstOrDefault(p => p != null && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(p));
            try
            {
                if (file != null)
                {
                    Process.Start(new ProcessStartInfo(file) { WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = true });
                    return;
                }
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't open UniGetUI: " + ex.Message);
            }

            Dlg.Say(api, "UniGetUI Wasn't Found", "Open it yourself, then come back here.");
        }
    }
}
