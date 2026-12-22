using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>The Owned Games page and its windows: setup, and dealing with games that have no Steam match.</summary>
    internal partial class OwnedGamesSync
    {
        private const string ViewUrl = "https://github.com/Kyzoku/Zokutech/blob/main/Userscripts/SteamGifts/Owned%20Games.csv";

        /// <summary>A Steam match the user chose. AppId 0 means the game is not on Steam.</summary>
        private class Choice
        {
            public string Name;
            public string SteamName;
            public int AppId;
        }

        private string ChoicesFile { get { return Path.Combine(dataDir, "choices.json"); } }

        private Dictionary<string, Choice> Choices()
        {
            return Load<Dictionary<string, Choice>>(ChoicesFile) ?? new Dictionary<string, Choice>();
        }

        private void SetChoice(string name, Choice choice)
        {
            var choices = Choices();
            if (choice == null)
            {
                choices.Remove(Key(name));
            }
            else
            {
                choices[Key(name)] = choice;
            }

            Save(ChoicesFile, choices);
        }

        private List<string> Unmatched()
        {
            if (!File.Exists(UnmatchedFile))
            {
                return new List<string>();
            }

            var choices = Choices();
            return File.ReadAllLines(UnmatchedFile).Select(l => l.Trim()).Where(l => l.Length > 0 && !choices.ContainsKey(Key(l))).ToList();
        }

        /// <summary>"Token expires in N days.", or null while it has more than two weeks left (or no date).</summary>
        public static string ExpiryWarning(OwnedStatus status)
        {
            if (status == null || !status.TokenExpires.HasValue)
            {
                return null;
            }

            var days = (int)Math.Ceiling((status.TokenExpires.Value - DateTime.Now).TotalDays);
            return days > 14 ? null : days <= 0 ? "Token has expired." : "Token expires in " + days + (days == 1 ? " day." : " days.");
        }

        private static void Browse(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't open the browser");
            }
        }

        private static string Names(List<string> names)
        {
            return names.Count == 0 ? "None" : string.Join(", ", names.Take(20).ToArray()) + (names.Count > 20 ? " and " + (names.Count - 20) + " more" : string.Empty);
        }

        // ================================================================ page

        public UIElement View(Action<ToolEntry> pick, ToolEntry update, ToolEntry setup)
        {
            var status = Status();
            var page = new StackPanel();

            var card = new StackPanel();
            if (status.SetUp)
            {
                var failed = status.Error != null;
                var expires = status.TokenExpires.HasValue ? Math.Max(0, (int)Math.Ceiling((status.TokenExpires.Value - DateTime.Now).TotalDays)) + " Days" : "Unknown";
                card.Children.Add(PageParts.Stats(
                    PageParts.Stat(status.Games.ToString("N0"), "Games on the List", null),
                    PageParts.Stat(Ui.Ago(status.LastOk), "Last Upload", null),
                    PageParts.Stat(failed ? "Failed" : status.LastOk.HasValue ? "Up to Date" : "Not Yet", "Last Try", failed ? Ui.Bad : Ui.Good),
                    PageParts.Stat(expires, "Until Token Expires", ExpiryWarning(status) == null ? (System.Windows.Media.Color?)null : Ui.Warn)));

                var warning = failed ? status.Error : ExpiryWarning(status);
                if (warning != null)
                {
                    var text = Ui.Status(warning + (failed ? string.Empty : " Make a new one on GitHub, then paste it in Set Up."), failed ? Ui.Bad : Ui.Warn);
                    text.TextWrapping = TextWrapping.Wrap;
                    text.Margin = new Thickness(0, 0, 0, 10);
                    card.Children.Add(text);
                }
            }
            else
            {
                var text = Ui.Text("Not set up on this Playnite yet. It needs a GitHub token.");
                text.Margin = new Thickness(0, 0, 0, 10);
                card.Children.Add(text);
            }

            var buttons = new WrapPanel();
            var now = Ui.Button(status.Error != null ? "Retry Now" : "Update Now", () => pick(update));
            now.Tag = Look.Primary;
            now.IsEnabled = status.SetUp;
            buttons.Children.Add(now);
            buttons.Children.Add(Ui.Button("View List on GitHub", () => Browse(ViewUrl)));
            buttons.Children.Add(Ui.Button("Set Up...", () => pick(setup)));
            card.Children.Add(buttons);
            var undo = Ui.Muted("Changes only the list on GitHub. Undo: restore an earlier version from the file's history there.");
            undo.Margin = new Thickness(0, 8, 0, 0);
            card.Children.Add(undo);
            page.Children.Add(PageParts.Card("Upload Status", "Your owned games list on GitHub.", card));

            var added = status.Added ?? new List<string>();
            var removed = status.Removed ?? new List<string>();
            var change = new StackPanel();
            if (status.ChangedAt.HasValue)
            {
                change.Children.Add(Ui.Text("Added: " + Names(added)));
                change.Children.Add(Ui.Text("Removed: " + Names(removed)));
            }
            else
            {
                change.Children.Add(Ui.Muted("Shows here after the list next changes."));
            }

            page.Children.Add(PageParts.Card("Last Change",
                status.ChangedAt.HasValue ? "+" + added.Count + " added, -" + removed.Count + " removed, " + Ui.Ago(status.ChangedAt) : "", change));

            page.Children.Add(UnmatchedCard());
            Dlg.Dress(page);
            return PageParts.Scroll(page);
        }

        private Border UnmatchedCard()
        {
            var host = new Border();
            Action draw = null;
            var all = false;
            draw = () =>
            {
                var names = Unmatched();
                var rows = new StackPanel();
                var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var game in api.Database.Games.ToList())
                {
                    if (!string.IsNullOrWhiteSpace(game.Name))
                    {
                        sources[game.Name.Trim()] = game.Source == null ? NoSource : game.Source.Name;
                    }
                }

                foreach (var each in all ? names : names.Take(4).ToList())
                {
                    var name = each;
                    var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var side = new StackPanel { Orientation = Orientation.Horizontal };
                    side.Children.Add(Ui.Button("Pick Steam App...", () =>
                    {
                        PickApp(name);
                        draw();
                    }));
                    side.Children.Add(Ui.Button("Not on Steam", () =>
                    {
                        SetChoice(name, new Choice { Name = name });
                        draw();
                    }));
                    DockPanel.SetDock(side, Dock.Right);
                    line.Children.Add(side);
                    string source;
                    var text = Ui.Text(name + (sources.TryGetValue(name, out source) ? "   (" + source + ")" : string.Empty));
                    text.VerticalAlignment = VerticalAlignment.Center;
                    line.Children.Add(text);
                    rows.Children.Add(line);
                }

                var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                if (names.Count > 4)
                {
                    bar.Children.Add(Ui.Button(all ? "Show Fewer" : "Show All " + names.Count, () =>
                    {
                        all = !all;
                        draw();
                    }));
                }

                var marked = Choices().Values.ToList();
                if (marked.Count > 0)
                {
                    bar.Children.Add(Ui.Button("Your Choices (" + marked.Count + ")...", () =>
                    {
                        ShowChoices();
                        draw();
                    }));
                }

                rows.Children.Add(bar);
                var note = Ui.Muted("A pick or Not on Steam goes up with the next upload. Undo it under Your Choices.");
                note.Margin = new Thickness(0, 8, 0, 0);
                rows.Children.Add(note);
                host.Child = PageParts.Card("Games With No Steam Match",
                    names.Count == 0 ? "None waiting." : names.Count + (names.Count == 1 ? " game." : " games.") + " Their names are still on the list.", rows);
            };
            draw();
            return host;
        }

        /// <summary>The same list in its own window, for the tool search and Settings.</summary>
        public void ShowUnmatched()
        {
            if (!File.Exists(UnmatchedFile))
            {
                Dlg.Say(api, "No Report Yet", "Run \"Update Owned Games List Now\" first.");
                return;
            }

            var window = Dlg.Shell(api, "Games With No Steam Match", "Pick the Steam app, or mark the game as not on Steam.",
                new ScrollViewer { Content = UnmatchedCard(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, null,
                new Button { Content = "Close", IsCancel = true });
            window.Width = 640;
            window.Height = 600;
            window.ShowDialog();
        }

        private void ShowChoices()
        {
            var rows = new StackPanel();
            foreach (var each in Choices().Values.OrderBy(c => c.Name).ToList())
            {
                var choice = each;
                var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                Button undo = null;
                undo = Ui.Button("Undo", () =>
                {
                    SetChoice(choice.Name, null);
                    var names = File.Exists(UnmatchedFile) ? File.ReadAllLines(UnmatchedFile).ToList() : new List<string>();
                    if (!names.Contains(choice.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        names.Add(choice.Name);
                        Util.WriteText(UnmatchedFile, string.Join(Environment.NewLine, names.ToArray()));
                    }

                    line.IsEnabled = false;
                });
                DockPanel.SetDock(undo, Dock.Right);
                line.Children.Add(undo);
                line.Children.Add(Ui.Text(choice.Name + "  -  " + (choice.AppId > 0 ? choice.SteamName + " (" + choice.AppId + ")" : "Not on Steam")));
                rows.Children.Add(line);
            }

            var window = Dlg.Shell(api, "Your Choices", "Undo one to have it looked at again.",
                new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, null,
                new Button { Content = "Close", IsCancel = true, IsDefault = true });
            window.Width = 600;
            window.Height = 480;
            window.ShowDialog();
        }

        private void PickApp(string name)
        {
            var box = Dlg.Field(new TextBox { Text = name });
            var find = Ui.Button("Search", null);
            var list = Dlg.Rows(new ListBox());
            var note = Ui.Muted(string.Empty);

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            find.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(find, Dock.Right);
            top.Children.Add(find);
            top.Children.Add(box);
            var body = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(note, Dock.Bottom);
            body.Children.Add(top);
            body.Children.Add(note);
            body.Children.Add(Dlg.Tile(list, new Thickness(4)));

            var not = new Button { Content = "Not on Steam" };
            var use = new Button { Content = "Use This App", Tag = Look.Primary, IsEnabled = false };
            var window = Dlg.Shell(api, "Pick the Steam App", name, body, null, not, new Button { Content = "Cancel", IsCancel = true }, use);
            window.Width = 560;
            window.Height = 480;

            Action search = () =>
            {
                var term = box.Text.Trim();
                if (term.Length == 0)
                {
                    return;
                }

                list.Items.Clear();
                use.IsEnabled = false;
                note.Text = "Searching...";
                Task.Run(() =>
                {
                    var found = new List<Choice>();
                    string error = null;
                    try
                    {
                        var url = "https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(term);
                        using (var response = http.GetAsync(url).Result)
                        {
                            response.EnsureSuccessStatusCode();
                            var json = JObject.Parse(response.Content.ReadAsStringAsync().Result);
                            foreach (var item in Util.Items(json["items"]))
                            {
                                int id;
                                if (Util.Str(item, "type") == "app" && int.TryParse(Util.Str(item, "id"), out id))
                                {
                                    found.Add(new Choice { Name = name, SteamName = Util.Str(item, "name"), AppId = id });
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ex.GetBaseException().Message;
                    }

                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        list.Items.Clear();
                        foreach (var choice in found)
                        {
                            list.Items.Add(new ListBoxItem { Content = choice.SteamName + "   " + choice.AppId, Tag = choice, Style = list.ItemContainerStyle });
                        }

                        note.Text = error != null ? "Couldn't search: " + error : found.Count == 0 ? "Nothing found. Try a shorter name." : string.Empty;
                    }));
                });
            };

            list.SelectionChanged += delegate { use.IsEnabled = list.SelectedItem != null; };
            find.Click += delegate { search(); };
            box.KeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter)
                {
                    search();
                    e.Handled = true;
                }
            };
            not.Click += delegate
            {
                SetChoice(name, new Choice { Name = name });
                window.DialogResult = true;
            };
            use.Click += delegate
            {
                var item = list.SelectedItem as ListBoxItem;
                if (item != null)
                {
                    SetChoice(name, (Choice)item.Tag);
                    window.DialogResult = true;
                }
            };
            search();
            window.ShowDialog();
        }

        // ================================================================ setup

        public void Setup()
        {
            var settings = Load<Settings>(SettingsFile) ?? new Settings();
            var sources = api.Database.Sources.Select(s => s.Name).OrderBy(n => n).ToList();
            sources.Add(NoSource);
            var saved = !string.IsNullOrEmpty(settings.Token) && IsThisPlaynite(settings);

            var box = new PasswordBox();
            SavedHint.Add(box, saved ? SavedHint.Saved : SavedHint.NotSet);
            var result = Ui.Muted(string.Empty);
            result.VerticalAlignment = VerticalAlignment.Center;
            var test = Ui.Button("Test Connection", null);
            test.Click += delegate
            {
                var token = box.Password.Trim();
                if (token.Length == 0 && saved)
                {
                    token = Decrypt(settings.Token);
                }

                test.IsEnabled = false;
                result.Text = "Testing...";
                Task.Run(() =>
                {
                    var answer = TestConnection(token);
                    box.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        result.Text = answer.Item2;
                        result.Foreground = new System.Windows.Media.SolidColorBrush(answer.Item1 ? Ui.Good : Ui.Bad);
                        test.IsEnabled = true;
                    }));
                });
            };

            var testRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 12) };
            testRow.Children.Add(test);
            testRow.Children.Add(result);

            var list = new StackPanel();
            foreach (var name in sources)
            {
                list.Children.Add(new CheckBox { Content = name.Replace("_", "__"), Tag = name, Margin = new Thickness(0, 2, 0, 2), IsChecked = !Contains(settings.SkipSources, name) });
            }

            var inside = new StackPanel();
            inside.Children.Add(Ui.Bold("Include Games From"));
            inside.Children.Add(new ScrollViewer { Content = list, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) });

            var body = new StackPanel();
            body.Children.Add(box);
            body.Children.Add(testRow);
            body.Children.Add(Dlg.Tile(inside, new Thickness(12, 8, 12, 8)));

            var ok = new Button { Content = "Save and Update Now", IsDefault = true, Tag = Look.Primary };
            var window = Dlg.Shell(api, "Owned Games Upload", "Fine-grained token: Zokutech repository only, Contents: Read and write.",
                body, null, new Button { Content = "Cancel", IsCancel = true }, ok);
            window.Width = 470;
            window.SizeToContent = SizeToContent.Height;
            ok.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true)
            {
                return;
            }

            var entered = box.Password.Trim();
            if (entered.Length > 0)
            {
                settings.Token = Protect(entered);
            }
            else if (!IsThisPlaynite(settings))
            {
                Dlg.Say(api, "No Token", "Paste a GitHub token to turn the upload on for this Playnite.");
                return;
            }

            settings.PlaynitePath = api.Paths.ConfigurationPath;
            settings.SkipSources = list.Children.Cast<CheckBox>().Where(c => c.IsChecked != true).Select(c => (string)c.Tag).ToList();
            Save(SettingsFile, settings);
            UpdateNow();
        }

        /// <summary>Tests the saved token (for Settings).</summary>
        public Tuple<bool, string> TestSaved()
        {
            var settings = Ready();
            return settings == null ? Tuple.Create(false, "Not Set") : TestConnection(Decrypt(settings.Token));
        }

        private Tuple<bool, string> TestConnection(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return Tuple.Create(false, "Paste a token first.");
            }

            try
            {
                DateTime? expires;
                using (var response = Send(HttpMethod.Get, ListUrl + "?ref=" + Branch, token, null))
                {
                    if (response.StatusCode != System.Net.HttpStatusCode.NotFound)
                    {
                        Check(response);
                    }

                    expires = Expiry(response);
                }

                // the repository is public, so only an upload proves the token can write
                return Tuple.Create(true, "Token accepted." + (expires.HasValue ? " Expires " + expires.Value.ToString("MMM d, yyyy") + "." : string.Empty));
            }
            catch (Exception ex)
            {
                return Tuple.Create(false, Friendly(ex));
            }
        }
    }
}
