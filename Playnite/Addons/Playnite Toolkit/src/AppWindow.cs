using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// One window per app, opened by clicking its name on the Apps page: version, source, portable files, update steps,
    /// installed file. The highlighted button is always the next thing to do.
    /// </summary>
    internal partial class AppUpdates
    {
        /// <summary>Looks up the newest release at the app's source. Throws with the reason when that doesn't work.</summary>
        private Release NewestAt(App app, CancellationToken cancel)
        {
            var colon = app.Source.IndexOf(':');
            var kind = colon < 0 ? string.Empty : app.Source.Substring(0, colon).Trim().ToLowerInvariant();
            var value = app.Source.Substring(colon + 1).Trim();
            switch (kind)
            {
                case "winget": return FromWinget(value, app.Version);
                case "github": return FromGitHub(value);
                case "choco": return FromChoco(value);
                case "paf": return FromPortableApps(app.Source);
                case "page": return FromPage(app.Source, app.Name);
                case "file": return FromFile(app.Source, cancel);
                case "steam": return FromSteam(value);
                default: throw new InvalidOperationException("its source isn't one the Toolkit knows. Click its name to pick one");
            }
        }

        /// <summary>Set when a web page gives an older version than the entry has.</summary>
        private static string OlderPage(App app, Release release)
        {
            var mine = Regex.Replace(app.Version ?? string.Empty, @"\s*\[[^\]]*\]", string.Empty).Trim();
            return PageAddress(app.Source) != null && mine.Length > 0 && !IsCommit(mine) && CompareNumbers(release.Version, mine) < 0
                ? "its page says " + release.Version + ", older than your " + mine + ". The page may be behind, or the wrong number was read" : null;
        }

        private static string WebProblem(string source, WebException ex)
        {
            var response = ex.Response as HttpWebResponse;
            var code = response == null ? 0 : (int)response.StatusCode;
            return GitHubRepo(source) == null ? ex.Message
                : code == 404 ? "no release found on GitHub"
                : code == 403 || code == 429 ? "GitHub's hourly limit was reached; check again in an hour" : ex.Message;
        }

        private static string Sentence(string text)
        {
            text = (text ?? string.Empty).Trim();
            return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1) + (".!?".IndexOf(text[text.Length - 1]) >= 0 ? string.Empty : ".");
        }

        /// <summary>Checks one app at its source and puts what it finds on the Updates list. Returns the sentence for the window.</summary>
        private string TestSource(Guid id, out bool good)
        {
            var app = Apps(Load()).FirstOrDefault(a => a.Id == id);
            string line = null;
            var works = false;
            Found update = null;
            good = false;
            if (app == null || app.Source == null)
            {
                return "Pick a source first.";
            }

            Work("Checking " + app.Name + "...", "Couldn't Check for Updates", progress =>
            {
                try
                {
                    if (UpdatesItself(app.Source))
                    {
                        FollowInstalled(app);
                        var game = api.Database.Games.Get(id);
                        line = "Its program is at " + (game == null ? app.Version : game.Version) + ".";
                        works = true;
                        return;
                    }

                    var release = NewestAt(app, progress.CancelToken);
                    var older = OlderPage(app, release);
                    if (older != null)
                    {
                        line = Sentence(older);
                        return;
                    }

                    update = Compare(app, release);
                    works = true;
                    line = "Found " + (string.IsNullOrEmpty(release.Version) ? "a build without a number" : release.Version) +
                        (release.Date.HasValue || release.Built.HasValue ? ", released " + Day(release.Date ?? release.Built) : string.Empty) +
                        (update == null ? ". You are up to date." : ".");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (WebException ex)
                {
                    line = Sentence(WebProblem(app.Source, ex));
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: couldn't check " + app.Name);
                    line = Sentence(ex.Message);
                }
            });
            if (works)
            {
                var state = Load();
                var fresh = Fresh(state, update == null ? new List<Found>() : new List<Found> { update });
                state.Pending.RemoveAll(p => p.Id == id);
                state.Pending.AddRange(fresh);
                Save(state);
            }

            good = works;
            return line;
        }

        /// <summary>Takes a changed source over. What the old source found no longer counts.</summary>
        private void SetSource(Guid id, string source)
        {
            var state = Load();
            string before;
            state.Sources.TryGetValue(id, out before);
            if ((before ?? string.Empty) == source)
            {
                return;
            }

            if (source.Length == 0)
            {
                state.Sources.Remove(id);
            }
            else
            {
                state.Sources[id] = source;
            }

            state.Pending.RemoveAll(p => p.Id == id);
            Save(state);
            Util.Log("Source changed: " + (before ?? "none") + " -> " + source);
        }

        private static Button SmallButton(string text, Action click)
        {
            var button = new Button { Content = text, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            button.Click += delegate { click(); };
            return button;
        }

        private static StackPanel SwitchLine(CheckBox box, string text, string note)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 2) };
            box.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(box);
            var label = Ui.Text(text);
            label.Margin = new Thickness(8, 0, 10, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(label);
            var about = Ui.Muted(note);
            about.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(about);
            return line;
        }

        private static StackPanel BigVersion(string version, string note, Brush color)
        {
            var part = new StackPanel { MaxWidth = 230 };
            var big = Ui.Text(version);
            big.FontSize = 19;
            big.FontWeight = FontWeights.SemiBold;
            big.TextWrapping = TextWrapping.NoWrap;
            big.TextTrimming = TextTrimming.CharacterEllipsis;
            big.ToolTip = version;
            if (color != null)
            {
                big.Foreground = color;
            }

            part.Children.Add(big);
            part.Children.Add(Ui.Muted(note));
            return part;
        }

        /// <summary>A title on the left of a tile with its buttons on the right.</summary>
        private static DockPanel TileHead(string title, string note, params Button[] buttons)
        {
            var line = new DockPanel { LastChildFill = true, MinHeight = 28 };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var button in buttons.Where(b => b != null))
            {
                right.Children.Add(button);
            }

            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
            var name = Ui.Bold(title);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(name, Dock.Left);
            line.Children.Add(name);
            var about = Ui.Muted(note);
            about.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(about);
            return line;
        }

        /// <summary>Opens the app's window.</summary>
        public void OpenApp(Game opened)
        {
            var id = opened.Id;
            if (Apps(Load()).All(a => a.Id != id))
            {
                Dlg.Say(api, "Not an App", "Only entries in a category containing \"Apps (\" are checked for updates.");
                return;
            }

            var body = new StackPanel();
            var main = new Button { Tag = Look.Primary };
            var close = new Button { Content = "Close", IsCancel = true };
            Action mainWork = null;
            Window window = null;
            Action draw = null;

            // the source as it stands in the picker; saved when something else is done or the window closes
            var touched = false;
            var kind = SourceText.None;
            string value = null;
            string words = null;
            string result = null;   // what the last test said
            var resultGood = false;
            var canUndo = LastBackup(id) != null;

            // for going back when a new source turns out not to work
            var changed = false;
            var atOpen = Load();
            string working;
            atOpen.Sources.TryGetValue(id, out working);
            working = working ?? string.Empty;
            var workingFound = atOpen.Pending.FirstOrDefault(p => p.Id == id);

            Func<bool> save = () =>
            {
                if (!touched)
                {
                    return true;
                }

                var problem = SourceText.Problem(kind, value);
                if (problem != null)
                {
                    if (Dlg.Ask(api, "This Source Won't Work", problem, "Discard It", "Keep Editing") != 0)
                    {
                        return false;
                    }

                    touched = false; // the saved one stays
                    return true;
                }

                var source = SourceText.Join(kind, value, words);
                SetSource(id, source);
                touched = false;
                changed = source != working;
                return true;
            };
            Action<Action> act = work =>
            {
                if (!save())
                {
                    return;
                }

                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: the app window failed");
                    Util.Log("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                    Dlg.Say(api, "Something Went Wrong", ex.Message);
                }

                draw();
            };
            Action test = () =>
            {
                bool ok;
                result = TestSource(id, out ok);
                resultGood = ok;
                if (ok && changed)
                {
                    // from here on this is the one to go back to
                    var state = Load();
                    state.Sources.TryGetValue(id, out working);
                    workingFound = state.Pending.FirstOrDefault(p => p.Id == id);
                    changed = false;
                }
            };

            draw = () =>
            {
                var game = api.Database.Games.Get(id);
                var state = Load();
                var app = Apps(state).FirstOrDefault(a => a.Id == id);
                if (game == null || app == null)
                {
                    touched = false;
                    window.Close();
                    return;
                }

                var one = new List<Game> { game };
                var row = UpdateRows(state).FirstOrDefault(r => r.Found.Id == id);
                var finish = state.Finish.FirstOrDefault(f => f.Id == id);
                var found = row != null ? row.Found : finish;
                PortableSetup setup;
                LoadPortable().TryGetValue(id, out setup);
                var portable = IsPortable(game);
                body.Children.Clear();
                Action<UIElement> tile = child =>
                {
                    var frame = Dlg.Tile(child, new Thickness(16, 10, 16, 12));
                    frame.Margin = new Thickness(0, 0, 0, 12);
                    body.Children.Add(frame);
                };

                // ---- the next thing to do
                Action mark = () =>
                {
                    if (Dlg.Ask(api, "Mark " + game.Name + " as Updated?", "Do this after you updated it yourself. It only changes the version in Playnite.", "Cancel", "Mark as Updated") == 1)
                    {
                        MarkByProgram(row);
                        ages.RunIfOn();
                    }
                };
                var marks = false;
                if (finish != null && row == null)
                {
                    main.Content = "Finish Winget Updates...";
                    mainWork = FinishWinget;
                }
                else if (row == null)
                {
                    var checks = Checkable(app);
                    main.Content = checks ? "Check for Updates" : "Manual Check...";
                    mainWork = checks ? test : (Action)(() => ManualChecks(new List<App> { app }));
                }
                else if (row.Button != null)
                {
                    main.Content = row.Button;
                    mainWork = row.Section == 2 ? (Action)(() => ShowSteps(row)) : () => SetUpOne(game);
                }
                else if (row.Section == 2)
                {
                    main.Content = "Mark as Updated...";
                    mainWork = mark;
                    marks = true;
                }
                else
                {
                    main.Content = row.Found.Rolling ? "Update to Newest Build" : "Update to " + row.Found.NewVersion;
                    mainWork = () =>
                    {
                        InstallUpdates(new List<UpdateRow> { row });
                        canUndo = LastBackup(id) != null;
                    };
                }

                main.IsEnabled = !app.Ignored;

                // ---- version
                var numbers = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                numbers.Children.Add(BigVersion(string.IsNullOrEmpty(game.Version) ? "None" : game.Version, "You have" + (app.Date.HasValue ? " \u00B7 " + Day(app.Date) : string.Empty), null));
                if (found != null)
                {
                    var arrow = Ui.Muted("\u2192");
                    arrow.FontSize = 17;
                    arrow.Margin = new Thickness(26, 3, 26, 0);
                    numbers.Children.Add(arrow);
                    numbers.Children.Add(BigVersion(found.Rolling ? "Newer Build" : found.NewVersion, "Newest" + (found.DateGuessed ? string.Empty : " \u00B7 " + Day(found.Date)), new SolidColorBrush(Ui.Good)));
                }

                var marker = row != null && !marks ? SmallButton("Mark as Updated...", () => act(mark)) : null;
                var version = new StackPanel();
                version.Children.Add(TileHead("Version", app.Ignored ? "Updates are ignored." : finish != null && row == null ? "Waiting for you to update it in UniGetUI." : string.Empty,
                    canUndo ? SmallButton("Undo Last Update...", () => act(() =>
                    {
                        UndoPortable(one);
                        canUndo = LastBackup(id) != null;
                    })) : null,
                    marker));
                version.Children.Add(numbers);
                tile(version);

                // ---- source
                if (!touched)
                {
                    SourceText.Split(app.Source, out kind, out value, out words);
                }

                var source = new StackPanel();
                source.Children.Add(TileHead("Source", "Where the Toolkit looks for a new version."));
                var picker = new ComboBox { Width = 180, Margin = new Thickness(0, 0, 8, 0) };
                for (var i = 0; i < SourceText.Labels.Length; i++)
                {
                    picker.Items.Add(new ComboBoxItem { Content = SourceText.Labels[i], ToolTip = SourceText.Hints[i] });
                }

                picker.SelectedIndex = kind; // -1 shows nothing chosen
                NoWheel(picker);
                var valueBox = Dlg.Field(new TextBox { Text = value });
                var wordsBox = Dlg.Field(new TextBox { Text = words });
                var tester = SmallButton("Test", () => act(test));
                var sourceLine = new DockPanel();
                DockPanel.SetDock(picker, Dock.Left);
                sourceLine.Children.Add(picker);
                sourceLine.Children.Add(valueBox);
                source.Children.Add(SetupRow("Check With", sourceLine, tester));
                var wordsLine = SetupRow("Words Before It", wordsBox, null);
                wordsBox.ToolTip = "Only if the wrong number is found: the words right before the version on the page";
                source.Children.Add(wordsLine);
                var said = Ui.Muted(string.Empty);
                said.MaxWidth = double.PositiveInfinity;
                said.Margin = new Thickness(110, 2, 0, 0);
                source.Children.Add(said);
                Action fields = () =>
                {
                    valueBox.Visibility = SourceText.HasValue(kind) ? Visibility.Visible : Visibility.Hidden;
                    wordsLine.Visibility = kind == SourceText.Page ? Visibility.Visible : Visibility.Collapsed;
                    tester.IsEnabled = kind != SourceText.None && kind != SourceText.Manual;
                    said.Text = result ?? (kind != SourceText.None ? SourceText.Hints[kind]
                        : string.IsNullOrEmpty(app.Source) ? "Not set. Pick where to look." : "The Toolkit doesn't know \"" + app.Source + "\". Pick another.");
                    said.Foreground = result == null ? Tk.MutedBrush : new SolidColorBrush(resultGood ? Ui.Good : Ui.Warn);
                };
                Action edited = () =>
                {
                    touched = true;
                    result = null;
                    fields();
                    // what was found belongs to the source from before, so the next step is looking again
                    var byHand = kind == SourceText.Manual;
                    main.Content = byHand ? "Manual Check..." : "Check for Updates";
                    mainWork = byHand ? (Action)(() => ManualChecks(new List<App> { app })) : test;
                    if (marker != null)
                    {
                        marker.IsEnabled = false;
                    }
                };
                picker.SelectionChanged += delegate
                {
                    if (picker.SelectedIndex < 0 || picker.SelectedIndex == kind)
                    {
                        return;
                    }

                    kind = picker.SelectedIndex;
                    int savedKind;
                    string savedValue;
                    string savedWords;
                    SourceText.Split(app.Source, out savedKind, out savedValue, out savedWords);
                    value = kind == savedKind ? savedValue : string.Empty; // back to the saved kind brings its text back
                    words = kind == savedKind ? savedWords : string.Empty;
                    if (value.Length == 0)
                    {
                        value = LinkFor(app, kind);
                    }

                    var typed = value;
                    valueBox.Text = typed;
                    wordsBox.Text = words;
                    edited();
                };
                valueBox.TextChanged += delegate
                {
                    if (valueBox.Text != value)
                    {
                        value = valueBox.Text;
                        edited();
                    }
                };
                wordsBox.TextChanged += delegate
                {
                    if (wordsBox.Text != words)
                    {
                        words = wordsBox.Text;
                        edited();
                    }
                };
                fields();
                tile(source);

                // ---- portable files
                if (CanSetUp(game))
                {
                    var files = new StackPanel();
                    if (CanUpdate(setup, app.Source))
                    {
                        files.Children.Add(TileHead("Portable Files", string.Empty,
                            InPortableCategory(game) ? null : SmallButton("Stop Updating Its Files...", () => act(() =>
                            {
                                if (Dlg.Ask(api, "Stop Updating " + game.Name + "'s Files?", "You update it yourself from then on. Nothing in its folder changes.", "Cancel", "Stop Updating") == 1)
                                {
                                    ForgetSetup(game);
                                }
                            })),
                            SmallButton("Change...", () => act(() => SetUpOne(game)))));
                        var from = Cell(Ui.Text(OriginNames[Array.IndexOf(Origins, Origin(setup))] + "  \u00B7  " + (setup.Asset ?? setup.Address) + (Origin(setup) == FromPaf ? ".exe" : string.Empty)), setup.Address);
                        from.Margin = new Thickness(0);
                        var place = Cell(Ui.Text(setup.Folder), null);
                        place.Margin = new Thickness(0);
                        files.Children.Add(SetupRow("Files From", from, null));
                        files.Children.Add(SetupRow("Folder", place, null));
                        var kept = Ui.Text(setup.Keep.Count == 0 ? "None" : setup.Keep.Count + (setup.Keep.Count == 1 ? " item is" : " items are") + " never replaced");
                        kept.ToolTip = setup.Keep.Count == 0 ? null : string.Join("\n", setup.Keep.Take(25).ToArray()) + (setup.Keep.Count > 25 ? "\n..." : string.Empty);
                        files.Children.Add(SetupRow("Your Files", kept, null));
                        var auto = Dlg.Switch(new CheckBox { IsChecked = setup.Auto, IsEnabled = setup.Reviewed });
                        auto.Click += delegate
                        {
                            act(() =>
                            {
                                PortableSetup latest;
                                if (LoadPortable().TryGetValue(id, out latest))
                                {
                                    var copy = latest.Light();
                                    copy.Auto = auto.IsChecked == true;
                                    SavePortable(id, copy);
                                    UpdateIdleApps();
                                }
                            });
                        };
                        files.Children.Add(SwitchLine(auto, "Update Automatically", setup.Reviewed ? "Backed up first, so you can undo it." : "After the first update you looked at."));
                        var idle = Dlg.Switch(new CheckBox { IsChecked = setup.CloseIdle, IsEnabled = setup.Reviewed && setup.Auto });
                        idle.Click += delegate
                        {
                            act(() =>
                            {
                                PortableSetup latest;
                                if (LoadPortable().TryGetValue(id, out latest))
                                {
                                    var copy = latest.Light();
                                    copy.CloseIdle = idle.IsChecked == true;
                                    SavePortable(id, copy);
                                    UpdateIdleApps();
                                }
                            });
                        };
                        var idleLine = SwitchLine(idle, "Close It When It Isn't Busy", "Then it is updated and started again.");
                        idleLine.Margin = new Thickness(40, 4, 0, 2);
                        files.Children.Add(idleLine);
                    }
                    else
                    {
                        var how = portable ? PortableState(game, app.Source, new Dictionary<Guid, PortableSetup>()) : string.Empty;
                        var ready = TellsVersion(app.Source);
                        var button = how == "Always Newest" ? null : SmallButton("Set Up Updates...", () => act(() => SetUpPortable(one)));
                        if (button != null)
                        {
                            button.IsEnabled = ready;
                        }

                        files.Children.Add(TileHead("Portable Files", how == "Always Newest" ? "It always runs the newest version."
                            : !ready ? "Pick a source first."
                            : how == "By Installer" ? "Updated with its installer; see Update Steps."
                            : portable ? "Set it up once, and the Toolkit updates it." : "For apps that come as a .zip or a single program.", button));
                    }

                    tile(files);
                }

                // ---- installer backup
                var installer = touched ? null : InstallerTile(game, app, act);
                if (installer != null)
                {
                    tile(installer);
                }

                // ---- update steps
                var steps = StepsFor(game, app.Source, found == null ? null : found.Download);
                var stepsTile = new StackPanel();
                stepsTile.Children.Add(TileHead("Update Steps", steps != null ? string.Empty
                        : PortableAppsFolder(game) != null && !CanUpdate(setup, app.Source) ? "Set Up Updates does it for you."
                        : row != null && row.Section == 2 ? "Write down how you update it." : "None needed.",
                    SmallButton(steps == null ? "Add..." : "Edit...", () => act(() => EditSteps(one)))));
                if (steps != null)
                {
                    var text = Ui.Text(steps.Replace("{folder}", ProgramFolder(game) ?? "its folder"));
                    text.Margin = new Thickness(0, 4, 0, 0);
                    stepsTile.Children.Add(text);
                }

                tile(stepsTile);

                // ---- images
                var images = new StackPanel();
                images.Children.Add(TileHead("Images", "Header, cover and background from its logo.",
                    SmallButton("Restore Previous", () => act(() => RestoreArt(one))),
                    SmallButton("Create...", () => act(() => CreateArt(one)))));
                tile(images);

                // ---- installed file and ignoring
                string file;
                var chosenFile = LoadInstalled().Files.TryGetValue(id, out file);
                file = chosenFile ? file : DerivedFile(game);
                var last = new StackPanel();
                var fileText = Cell(Ui.Text(file ?? "Not set"), file == null ? null : file + (chosenFile ? string.Empty : "\nFound by the Toolkit"));
                fileText.Margin = new Thickness(0);
                last.Children.Add(SetupRow("Installed File", fileText, SmallButton("Change...", () => act(() => SetInstalledFiles(one)))));
                var ignore = Dlg.Switch(new CheckBox { IsChecked = app.Ignored });
                ignore.Click += delegate { act(() => ToggleIgnored(one)); };
                last.Children.Add(SwitchLine(ignore, "Ignore Updates", string.Empty));
                tile(last);
            };

            main.Click += delegate { act(mainWork); };
            var footer = Ui.Muted("Changes are saved when you close.");
            footer.VerticalAlignment = VerticalAlignment.Center;
            var first = Load();
            DateTime checkedOn;
            var at = first.Checked.TryGetValue(id, out checkedOn) ? checkedOn : first.LastCheck;
            var about = Apps(first).First(a => a.Id == id).Category + "  \u00B7  " + (opened.IsInstalled ? "Installed" : "Not Installed") + (at.HasValue ? "  \u00B7  Checked: " + (at.Value.TimeOfDay == TimeSpan.Zero && at.Value.Date == DateTime.Today ? "Today" : Ui.Ago(at)) : string.Empty);
            window = Dlg.Shell(api, opened.Name, about, PageParts.Scroll(body), footer, close, main);
            window.Width = 880;
            window.Height = Math.Min(790, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "app-window");

            // Run App and Links sit at the right of the heading
            var root = (DockPanel)window.Content;
            var heading = root.Children[0];
            root.Children.RemoveAt(0);
            var headLine = new DockPanel();
            var headButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            if (CanRun(opened))
            {
                headButtons.Children.Add(SmallButton("Run App", () => RunApp(opened)));
            }

            var waiting = first.Pending.FirstOrDefault(p => p.Id == id);
            var links = LinksButton(opened, waiting == null ? null : waiting.Page);
            links.Padding = new Thickness(14, 5, 14, 5);
            links.Margin = new Thickness(8, 0, 0, 0);
            headButtons.Children.Add(links);
            DockPanel.SetDock(headButtons, Dock.Right);
            headLine.Children.Add(headButtons);
            headLine.Children.Add(heading);
            DockPanel.SetDock(headLine, Dock.Top);
            root.Children.Insert(0, headLine);

            // a new source has to prove itself before the window closes. False = the user wants to go on editing
            Func<bool> finished = () =>
            {
                if (!save())
                {
                    return false;
                }

                if (!changed || kind == SourceText.Manual)
                {
                    return true;
                }

                if (result == null)
                {
                    test();
                }

                if (result == null || resultGood)
                {
                    return true; // it works, or the user stopped the check
                }

                var choice = Dlg.Ask(api, "This Source Didn't Work", result, "Keep It Anyway", "Keep Editing", working.Length == 0 ? "Remove It" : "Use the Old Source");
                if (choice == 2)
                {
                    SetSource(id, working);
                    if (workingFound != null)
                    {
                        var state = Load();
                        state.Pending.RemoveAll(p => p.Id == id);
                        state.Pending.Add(workingFound);
                        Save(state);
                    }
                }

                return choice == 0 || choice == 2;
            };
            var leaving = false;
            var asking = false;
            window.Closing += (s, e) =>
            {
                if (leaving || (!touched && !changed))
                {
                    return;
                }

                // questions and checks can't run while a window is closing, so it stays open for them
                e.Cancel = true;
                if (asking)
                {
                    return;
                }

                asking = true;
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        leaving = finished();
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Playnite Toolkit: couldn't check the new source");
                        leaving = true;
                    }

                    asking = false;
                    if (leaving)
                    {
                        window.Close();
                    }
                    else
                    {
                        draw();
                    }
                }));
            };
            draw();
            window.ShowDialog();
        }

        /// <summary>A first guess for the picker's box, from the entry's own links.</summary>
        private static string LinkFor(App app, int kind)
        {
            var pattern = kind == SourceText.Hub ? @"^https?://(?:www\.)?github\.com/[^/?#]+/[^/?#]+"
                : kind == SourceText.Paf ? @"^https?://(?:www\.)?portableapps\.com/apps/[^/?#]+/[^/?#]+"
                : kind == SourceText.Steam ? @"^https?://store\.steampowered\.com/app/\d+" : null;
            return pattern == null ? string.Empty : app.Urls.Select(u => Regex.Match(u, pattern, RegexOptions.IgnoreCase).Value).FirstOrDefault(u => u.Length > 0) ?? string.Empty;
        }
    }
}
