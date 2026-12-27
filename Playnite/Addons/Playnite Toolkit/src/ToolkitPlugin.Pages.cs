using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>The Home dashboard and the Settings page.</summary>
    public partial class ToolkitPlugin
    {
        // ------------------------------------------------------------ Home

        private static CardAction Act(string label, ToolEntry tool, bool enabled)
        {
            return new CardAction { Label = label, Tool = tool, Enabled = enabled };
        }

        private HomeData HomePage(ToolEntry[] tools)
        {
            Func<string, ToolEntry> tool = name => tools.First(t => t.Name == name);
            var home = new HomeData();
            int found = 0, manual = 0, installers = 0, unfinished = 0, noGuides = 0;
            DateTime? lastCheck = null;
            try
            {
                updates.Summary(out found, out manual, out installers, out lastCheck);
                unfinished = claude.UnfinishedCount();
                noGuides = guides.MissingCount();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't fill the Home page");
            }

            home.Cards.Add(new HomeCard
            {
                Value = found.ToString(),
                Color = Ui.Good,
                Dim = found == 0,
                Title = "App Updates",
                Help = lastCheck.HasValue ? "Ready to install. Checked " + Ui.Ago(lastCheck) + "." : "Not checked yet.",
                Actions = new List<CardAction>
                {
                    Act("Show", tool("Show Updates..."), found > 0),
                    Act("Check Now", tool("Check for App Updates"), true)
                }
            });
            home.Cards.Add(new HomeCard
            {
                Value = installers.ToString(),
                Color = Ui.Warn,
                Dim = installers == 0,
                Title = "Installers to Download",
                Help = "Updated apps, or a saved copy older than the release",
                Actions = new List<CardAction> { Act("Download", tool("Download Installers..."), installers > 0) }
            });
            home.Cards.Add(new HomeCard
            {
                Value = manual.ToString(),
                Color = Ui.Warn,
                Dim = manual == 0,
                Title = "Manual Checks",
                Help = "Apps you check yourself",
                Actions = new List<CardAction> { Act("Open List", tool("Manual Checks..."), manual > 0) }
            });
            home.Cards.Add(new HomeCard
            {
                Value = noGuides.ToString(),
                Color = Ui.Warn,
                Dim = noGuides == 0,
                Title = "Guides to Recheck",
                Help = "Steam Guides links with no guides. Next automatic check: " + guides.NextCheck() + ".",
                Actions = new List<CardAction> { Act("Recheck", tool("Recheck Missing Guides"), noGuides > 0) }
            });
            home.Cards.Add(new HomeCard
            {
                Value = unfinished.ToString("N0"),
                Color = Ui.Accent,
                Dim = unfinished == 0,
                Title = "Games Not Finished",
                Help = "Games Claude hasn't completed yet",
                Actions = new List<CardAction>
                {
                    Act("Export", tool("Export Unfinished Games..."), true),
                    Act("Apply Edits", tool("Apply Edits from Claude..."), true)
                }
            });
            home.Cards.Add(OwnedCard(tool));

            try
            {
                var attention = updates.AttentionCount();
                home.Cards.Add(new HomeCard
                {
                    Value = attention.ToString("N0"),
                    Color = Ui.Warn,
                    Dim = attention == 0,
                    Title = "Games Needing Attention",
                    Help = "Installed games with a missing folder, nothing to check, or marked wrong",
                    Actions = new List<CardAction>
                    {
                        Act("Open Games", tool("Games Needing Attention..."), attention > 0),
                        Act("Check Installed", tool("Check Installed Games"), true)
                    }
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't count the games needing attention for the Home page");
            }

            try
            {
                var counts = artQueue.Counts();
                var left = Math.Max(0, 3 * counts[3] - counts[0] - counts[1] - counts[2]);
                home.Cards.Add(new HomeCard
                {
                    Value = left.ToString("N0"),
                    Color = Ui.Accent,
                    Dim = left == 0,
                    Title = "Images Left",
                    Help = "Headers, covers and backgrounds not marked done yet",
                    Actions = new List<CardAction> { Act("Open Image Queue", tool("Image Queue..."), true) }
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't count the images for the Home page");
            }

            try
            {
                var bytes = cleanup.TotalBytes();
                home.Cards.Add(new HomeCard
                {
                    Value = bytes > 0 ? Util.FormatSize(bytes) : "0 MB",
                    Color = Ui.Warn,
                    Dim = bytes < 50L * 1024 * 1024,
                    Title = "Can Be Cleared",
                    Help = "Backups older than you keep them",
                    Actions = new List<CardAction> { Act("Clean Up", tool("Clean Up Toolkit Backups..."), bytes > 0), Act("Open", tool("Open Cleanup Page"), true) }
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't size the backups for the Home page");
            }

            // Order: apps first (the daily checks), then the game library (install problems, images, Claude edits), then housekeeping.
            string[] order =
            {
                "App Updates", "Installers to Download", "Manual Checks",
                "Games Needing Attention", "Images Left", "Games Not Finished",
                "Guides to Recheck", "Owned Games Upload", "Can Be Cleared"
            };
            home.Cards.Sort((a, b) => Array.IndexOf(order, a.Title).CompareTo(Array.IndexOf(order, b.Title)));

            return home;
        }

        private HomeCard OwnedCard(Func<string, ToolEntry> tool)
        {
            var card = new HomeCard { Title = "Owned Games Upload" };
            OwnedGamesSync.OwnedStatus status = null;
            try
            {
                status = owned.Status();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't read the owned games status");
            }

            if (status == null || !status.SetUp)
            {
                card.Value = "Off";
                card.Dim = true;
                card.Color = Ui.Warn;
                card.Help = "Not set up yet. Needs a GitHub token.";
                card.Actions.Add(Act("Set Up", tool("Owned Games Upload..."), true));
            }
            else if (status.Error != null)
            {
                card.Value = "Failed";
                card.Color = Ui.Bad;
                card.Alert = true;
                card.Help = Shorten(status.Error, 90) + (status.LastOk.HasValue ? " Last good upload " + Ui.Ago(status.LastOk) + "." : string.Empty);
                card.Actions.Add(Act("Retry Now", tool("Update Owned Games List Now"), true));
                card.Actions.Add(Act("Fix Token", tool("Owned Games Upload..."), true));
            }
            else
            {
                card.Value = status.LastOk.HasValue ? status.Games.ToString("N0") : "New";
                card.Color = Ui.Good;
                card.Dim = !status.LastOk.HasValue;
                card.Help = status.LastOk.HasValue
                    ? "Games on the list. Uploaded " + Ui.Ago(status.LastOk) + (AutoTasks.IsOn(AutoTasks.Owned) ? "." : ". Automatic upload is off.")
                    : "Not uploaded yet.";
                if (status.ChangedAt.HasValue)
                {
                    card.Help += " +" + (status.Added == null ? 0 : status.Added.Count) + " added, -" + (status.Removed == null ? 0 : status.Removed.Count) + " removed.";
                }

                var warning = OwnedGamesSync.ExpiryWarning(status);
                if (warning != null)
                {
                    card.Help += " " + warning;
                    card.Color = Ui.Warn;
                }

                card.Actions.Add(Act("Update Now", tool("Update Owned Games List Now"), true));
                card.Actions.Add(Act("Open", tool("Open Owned Games Page"), true));
            }

            return card;
        }

        private static string Shorten(string text, int length)
        {
            text = (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= length ? text : text.Substring(0, length - 1) + "…";
        }

        // ------------------------------------------------------------ Settings

        private static UIElement TaskRow(string title, string note, string last, Color? lastColor, bool on, Func<bool, bool> changed)
        {
            var when = Ui.When(last);
            if (lastColor.HasValue)
            {
                when.Foreground = new SolidColorBrush(lastColor.Value);
                when.Opacity = 1;
            }

            return Ui.SettingRow(title, note, new UIElement[] { when, Ui.Switch(on, changed) });
        }

        private UIElement SettingsView(Action<ToolEntry> pick, ToolEntry[] tools)
        {
            Func<string, ToolEntry> tool = name => tools.First(t => t.Name == name);
            var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };

            // ---- automatic tasks
            var ownedStatus = owned.Status();
            string ownedLast;
            Color? ownedColor = null;
            if (!ownedStatus.SetUp)
            {
                ownedLast = "Not set up";
            }
            else if (ownedStatus.Error != null)
            {
                ownedLast = "Failed " + Ui.Ago(ownedStatus.LastTry);
                ownedColor = Ui.Bad;
            }
            else
            {
                ownedLast = Ui.Ago(ownedStatus.LastOk);
            }

            var tasks = new List<UIElement>
            {
                TaskRow("App Update Check", "Looks for new app versions once a day, in the background.",
                    Ui.Ago(updates.LastCheckTime()), null, AutoTasks.IsOn(AutoTasks.AppUpdates),
                    on => { AutoTasks.SetOn(AutoTasks.AppUpdates, on); return on; }),
                TaskRow("Steam Guides Recheck", "Rechecks links marked as having no guides, on the first start each month.",
                    Ui.Ago(AutoTasks.LastRan(AutoTasks.Guides)), null, AutoTasks.IsOn(AutoTasks.Guides),
                    on => { AutoTasks.SetOn(AutoTasks.Guides, on); return on; }),
                TaskRow("Installed Check", "Marks apps and games as installed or not, after Playnite starts and after library updates.",
                    Ui.Ago(AutoTasks.LastRan(AutoTasks.Installed)), null, AutoTasks.IsOn(AutoTasks.Installed),
                    on => { AutoTasks.SetOn(AutoTasks.Installed, on); return on; }),
                TaskRow("App Ages", "Sets each app's age region and platform status from its release date. Turning it on shows a preview first.",
                    Ui.Ago(AutoTasks.LastRan(AutoTasks.Ages)), null, ages.IsOn,
                    on =>
                    {
                        if (on)
                        {
                            Run(() => ages.UpdateNow()); // shows what would change; saying no leaves it off
                        }
                        else
                        {
                            ages.TurnOff();
                        }

                        return ages.IsOn;
                    }),
                TaskRow("LaunchBox Database", "Downloads LaunchBox's picture database once a month (about 190 MB).",
                    Ui.Ago(launchBox.LastUpdate()), null, launchBox.IsAuto,
                    on => { launchBox.SetAuto(on); return on; }),
                TaskRow("Owned Games Upload", "Uploads your owned games list to GitHub when it changes.",
                    ownedLast, ownedColor, AutoTasks.IsOn(AutoTasks.Owned),
                    on => { AutoTasks.SetOn(AutoTasks.Owned, on); return on; }),
                TaskRow("Toolkit Data Backup", "Once a day, saves the Toolkit's own settings, lists and marks. Restore them on the Cleanup page.",
                    Ui.Ago(AutoTasks.LastRan(AutoTasks.DataBackup)), null, AutoTasks.IsOn(AutoTasks.DataBackup),
                    on => { AutoTasks.SetOn(AutoTasks.DataBackup, on); return on; }),
                TaskRow("Backup Expiry", "Once a day, removes backups older than Keep For on the Cleanup page. Asks the first time.",
                    Ui.Ago(AutoTasks.LastRan(AutoTasks.Expiry)), null, AutoTasks.IsOn(AutoTasks.Expiry),
                    on => { AutoTasks.SetOn(AutoTasks.Expiry, on); return on; })
            };
            panel.Children.Add(Ui.Section("Automatic Tasks", tasks));

            // ---- keys and sources
            var keys = new List<UIElement>
            {
                KeyRow("SteamGridDB", "API key for pictures", sources.IsReady(ImageSite.SteamGridDb), pick, tool("Image Sources..."),
                    () => sources.Test(ImageSite.SteamGridDb)),
                KeyRow("IGDB (Twitch)", "Client ID and secret", sources.IsReady(ImageSite.Igdb), pick, tool("Image Sources..."),
                    () => sources.Test(ImageSite.Igdb)),
                KeyRow("RAWG", "API key for backgrounds and screenshots", sources.IsReady(ImageSite.Rawg), pick, tool("Image Sources..."),
                    () => sources.Test(ImageSite.Rawg)),
                KeyRow("GitHub Token", OwnedGamesSync.ExpiryWarning(ownedStatus) ?? "For the owned games upload", ownedStatus.SetUp, pick, tool("Owned Games Upload..."),
                    () => System.Threading.Tasks.Task.Run(() =>
                    {
                        var answer = owned.TestSaved();
                        return answer.Item1 ? "Works" : answer.Item2;
                    })),
                Ui.SettingRow("LaunchBox Database", "Download it now, or choose monthly updates.", new UIElement[]
                {
                    Ui.Button("Open", () => pick(tool("LaunchBox Database...")))
                })
            };
            panel.Children.Add(Ui.Section("Keys and Sources", keys));

            // ---- Claude export and window
            var folder = claude.CurrentFolder();
            var openFolder = Ui.Button("Open", () => OpenFolder(folder));
            openFolder.IsEnabled = folder != null;
            var window = new List<UIElement>
            {
                Ui.SettingRow("Exchange Folder", folder ?? "Not chosen yet. You are asked the first time you export.", new UIElement[]
                {
                    openFolder,
                    Ui.Button("Change", () => pick(tool("Change Export Folder for Claude...")))
                }),
                Ui.SettingRow("Window Icon and Name", "Tells this Playnite apart from another one.", new UIElement[]
                {
                    Ui.Button("Change", () => pick(tool("Window Icon & Name..."))),
                    Ui.Button("Reset", () => pick(tool("Reset Window Icon & Name")))
                })
            };
            panel.Children.Add(Ui.Section("Claude Export and Window", window));

            // ---- about
            var about = new List<UIElement>
            {
                Ui.SettingRow("Playnite Toolkit " + ToolkitVersion(), "by Kryzalin", new UIElement[]
                {
                    Ui.Button("Open Data Folder", () => OpenFolder(GetPluginUserDataPath())),
                    Ui.Button("Open Log", () => pick(tool("Open Toolkit Log"))),
                    Ui.Button("Copy Diagnostics", CopyDiagnostics)
                })
            };
            panel.Children.Add(Ui.Section("About and Support", about));

            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = panel
            };
        }

        private static UIElement KeyRow(string title, string note, bool isSet, Action<ToolEntry> pick, ToolEntry tool,
            Func<System.Threading.Tasks.Task<string>> test)
        {
            var status = Ui.Status(isSet ? "Set" : "Not Set", isSet ? Ui.Good : Ui.Warn);
            status.TextWrapping = TextWrapping.Wrap;
            status.MaxWidth = 260;
            Button button = null;
            button = Ui.Button("Test", null);
            button.IsEnabled = isSet;
            button.Click += async delegate
            {
                button.IsEnabled = false;
                status.Text = "Testing...";
                var answer = await test();
                status.Text = answer;
                status.Foreground = new SolidColorBrush(answer == "Works" ? Ui.Good : Ui.Bad);
                button.IsEnabled = true;
            };
            return Ui.SettingRow(title, note, new UIElement[]
            {
                status,
                button,
                Ui.Button(isSet ? "Change" : "Add Key", () => pick(tool))
            });
        }

        private void OpenFolder(string folder)
        {
            try
            {
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\"");
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't open a folder");
            }
        }

        private static string PlayniteVersion()
        {
            try
            {
                var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                return System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion;
            }
            catch (Exception)
            {
                return "unknown";
            }
        }

        private string ToolkitVersion()
        {
            try
            {
                var folder = Path.GetDirectoryName(typeof(ToolkitPlugin).Assembly.Location);
                var yaml = Path.Combine(folder, "extension.yaml");
                if (File.Exists(yaml))
                {
                    foreach (var line in File.ReadAllLines(yaml))
                    {
                        if (line.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
                        {
                            return line.Substring(8).Trim();
                        }
                    }
                }
            }
            catch (Exception)
            {
            }

            return typeof(ToolkitPlugin).Assembly.GetName().Version.ToString();
        }

        /// <summary>Puts a short report on the clipboard to paste into a chat when something goes wrong. No keys or tokens in it.</summary>
        private void CopyDiagnostics()
        {
            var text = new StringBuilder();
            text.AppendLine("Playnite Toolkit " + ToolkitVersion());
            text.AppendLine("Playnite " + PlayniteVersion());
            text.AppendLine("Windows " + Environment.OSVersion.Version);
            text.AppendLine("Games: " + PlayniteApi.Database.Games.Count);
            text.AppendLine();
            text.AppendLine("Automatic tasks:");
            text.AppendLine("  App update check: " + (AutoTasks.IsOn(AutoTasks.AppUpdates) ? "on" : "off"));
            text.AppendLine("  Steam Guides recheck: " + (AutoTasks.IsOn(AutoTasks.Guides) ? "on" : "off"));
            text.AppendLine("  Installed check: " + (AutoTasks.IsOn(AutoTasks.Installed) ? "on" : "off"));
            text.AppendLine("  App ages: " + (ages.IsOn ? "on" : "off"));
            text.AppendLine("  LaunchBox database: " + (launchBox.IsAuto ? "on" : "off"));
            text.AppendLine("  Owned games upload: " + (AutoTasks.IsOn(AutoTasks.Owned) ? "on" : "off"));
            text.AppendLine();
            text.AppendLine("Last lines of toolkit.log:");
            try
            {
                if (Util.LogFile != null && File.Exists(Util.LogFile))
                {
                    var lines = File.ReadAllLines(Util.LogFile);
                    foreach (var line in lines.Skip(Math.Max(0, lines.Length - 25)))
                    {
                        text.AppendLine(line);
                    }
                }
            }
            catch (Exception)
            {
            }

            try
            {
                Clipboard.SetText(text.ToString());
                Toast.Show(PlayniteApi, "Copied. Paste it into your chat.");
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Playnite Toolkit: couldn't copy the diagnostics");
                Dlg.Say(PlayniteApi, "Couldn't Reach the Clipboard", ex.Message);
            }
        }
    }
}
