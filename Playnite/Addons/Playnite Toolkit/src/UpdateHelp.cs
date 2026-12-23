using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Update steps for apps the user updates with an installer: shown by How To... in App Updates. The user writes them
    /// once per app; a few apps have them built in.
    /// </summary>
    internal partial class AppUpdates
    {
        // by Winget package; {folder} becomes the folder of the app's program
        private static readonly Dictionary<string, string> KnownSteps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {
                "FlorianHeidenreich.Mp3tag",
                "1. Choose Download and Run Installer below.\n" +
                "2. When it asks for the type of installation, choose Portable.\n" +
                "3. Make sure the destination folder is exactly {folder} (it is copied, so you can paste it) and finish. Your settings are kept."
            }
        };

        private volatile Dictionary<Guid, string> savedSteps = new Dictionary<Guid, string>(); // follows app-updates.json

        /// <summary>The app's update steps, or null. An app whose steps were emptied has none, also when some are built in.</summary>
        private string StepsFor(Game game, string source, string download = null)
        {
            string text;
            if (savedSteps.TryGetValue(game.Id, out text))
            {
                return text.Length == 0 ? null : text;
            }

            if ((FileAddress(source) != null || download != null) && !InPortableCategory(game))
            {
                return "1. Choose Download and Run Installer below.\n2. Follow the installer.";
            }

            var id = WingetId(source);
            return id != null && InPortableCategory(game) && KnownSteps.TryGetValue(id, out text) ? text : null;
        }

        /// <summary>True for an app the user updates with an installer, following steps the Toolkit can show.</summary>
        private bool HasSteps(Game game, string source)
        {
            return StepsFor(game, source) != null || PortableAppsFolder(game) != null;
        }

        private string ProgramFolder(Game game)
        {
            var program = ProgramOf(game);
            if (program != null)
            {
                return Path.GetDirectoryName(program);
            }

            string problem;
            return PortableRoot(game, out problem);
        }

        /// <summary>Shows the steps. True when the app was updated and marked from here.</summary>
        private bool ShowSteps(UpdateRow row)
        {
            var game = row.Game;
            while (true)
            {
                string source;
                Load().Sources.TryGetValue(game.Id, out source);
                var get = FileAddress(source) ?? (PageAddress(source) == null && GitHubRepo(source) == null ? null : row.Found.Download); // the installer's address
                var steps = StepsFor(game, source, get);
                if (steps == null)
                {
                    var installer = PortableAppsFolder(game);
                    if (installer != null)
                    {
                        ShowPortableAppsHelp(game, installer);
                    }

                    return false;
                }

                var folder = ProgramFolder(game);
                var links = WebLinks(game, null);
                var page = links.OrderBy(l => l.Key.StartsWith("Official Website", StringComparison.OrdinalIgnoreCase) ? 0 : 1).Select(l => l.Value).FirstOrDefault();
                var buttons = new List<string> { "Close", "Edit Steps..." };
                if (page != null || folder != null)
                {
                    buttons.Add(page == null ? "Copy Folder" : folder == null ? "Open Page" : "Open Page and Copy Folder");
                }

                // Winget checks the installer against its own fingerprint. Its Firefox isn't the PortableApps one, so not for those
                const string runIt = "Download and Run Installer";
                if ((WingetId(source) != null || get != null) && folder != null && PortableAppsFolder(game) == null)
                {
                    buttons.Add(runIt);
                }

                var answer = Dlg.Ask(api, "How to Update " + game.Name, steps.Replace("{folder}", folder ?? "its folder") +
                    (buttons.Contains(runIt) ? "\n\nAfter that installer the new version is marked by itself. If you install it another way, tick " + game.Name + " in App Updates and choose Mark as Updated."
                        : "\n\nThen come back to App Updates, tick " + game.Name + " and choose Mark as Updated."), buttons.ToArray());
                if (answer >= 0 && buttons[answer] == runIt)
                {
                    return RunInstaller(row, source, get, folder, steps.Contains("{folder}"));
                }

                if (answer == 1)
                {
                    EditSteps(new List<Game> { game });
                    continue;
                }

                if (answer == 2)
                {
                    if (folder != null && CopyText(folder))
                    {
                        Toast.Show(api, "The folder is copied. Paste it as the installer's destination.");
                    }

                    if (page != null)
                    {
                        Process.Start(page);
                    }
                }

                return false;
            }
        }

        private static bool IsInstallerFile(string file)
        {
            return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        }

        private static bool CopyText(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception)
            {
                return false; // another program holds the clipboard
            }
        }

        /// <summary>
        /// Gets the installer through Winget, starts it with the app's folder filled in where its kind allows that, waits
        /// for it, and marks the app when its program really has the new version.
        /// </summary>
        private bool RunInstaller(UpdateRow row, string source, string address, string folder, bool useFolder)
        {
            var id = WingetId(source);
            var game = row.Game;
            string problem;
            var root = PortableRoot(game, out problem);
            var restart = false;
            if (root != null && !CloseApp(root, game.Name, out restart))
            {
                return false;
            }

            var temp = Util.NewTempDir();
            try
            {
                string installer = null;
                var arguments = string.Empty;
                if (!Work("Downloading the installer of " + game.Name + "...", "Couldn't Get the Installer", progress =>
                {
                    if (id == null)
                    {
                        installer = DownloadAddress(address, temp, progress.CancelToken, Percent(progress, "Downloading the installer of " + game.Name + "..."));
                        if (!IsInstallerFile(installer))
                        {
                            // a zip with the installer in it
                            var inside = Directory.GetFiles(Unpack(installer, temp, progress.CancelToken), "*.exe", SearchOption.AllDirectories);
                            installer = inside.Length == 1 ? inside[0]
                                : inside.Where(f => Regex.IsMatch(Path.GetFileName(f), "setup|install", RegexOptions.IgnoreCase) && !Regex.IsMatch(Path.GetFileName(f), "uninst", RegexOptions.IgnoreCase))
                                    .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() ?? installer;
                        }

                        return;
                    }

                    var file = RunDownload(temp, id, null, progress.CancelToken);
                    var manifest = Directory.GetFiles(temp, "*.yaml").Select(File.ReadAllText).FirstOrDefault() ?? string.Empty;
                    installer = OutOfZip(file) ?? file;
                    arguments = FolderArgument(manifest, folder);
                }))
                {
                    return false;
                }

                if (id == null)
                {
                    // Winget checks what it downloads; here only the maker's signature can vouch for the file
                    if (!IsInstallerFile(installer))
                    {
                        Dlg.Say(api, "That Isn't an Installer", "The download is a " + Path.GetExtension(installer) + " file without an installer in it. Update " + game.Name + " from its page instead.");
                        return false;
                    }

                    var maker = IsSigned(installer) ? SignedBy(installer) : null;
                    if (Dlg.Ask(api, maker == null ? "This Installer Isn't Signed" : "Run This Installer?", (maker == null ? "Windows can't tell who made it, so only run it if you trust " : "It is signed by " + maker + " and comes from ") +
                            new Uri(address).Host + ".", maker == null ? new[] { "Run It Anyway", "Cancel" } : new[] { "Cancel", "Run Installer" }) != (maker == null ? 0 : 1))
                    {
                        return false;
                    }
                }

                if (useFolder)
                {
                    CopyText(folder);
                }

                var finished = false;
                if (!Work("Waiting for the installer of " + game.Name + " to finish." + (useFolder ? " Its folder is copied: " + folder : string.Empty), "Couldn't Run the Installer", progress =>
                {
                    var start = installer.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
                        ? new ProcessStartInfo("msiexec.exe", "/i \"" + installer + "\"") // so there is a process to wait for
                        : new ProcessStartInfo(installer) { Arguments = arguments };
                    start.UseShellExecute = true;
                    start.WorkingDirectory = temp;
                    using (var process = Process.Start(start))
                    {
                        while (process != null && !process.WaitForExit(500))
                        {
                            if (progress.CancelToken.IsCancellationRequested)
                            {
                                return; // only stops waiting; the installer stays open
                            }
                        }
                    }

                    finished = true;
                }) || !finished)
                {
                    return false;
                }

                Util.Log("Installer finished: " + game.Name + " (" + source + ")");
                var program = ReadProgram(game, row.Found.OldVersion, row.Found.NewVersion);
                if (program != null && CompareNumbers(Bare(WriteLike(program.Raw, row.Found.OldVersion, row.Found.NewVersion)), Bare(row.Found.NewVersion)) < 0)
                {
                    if (Dlg.Ask(api, "Did " + game.Name + " Update?", "Its installer is done, but this program still says " + program.Raw + ":\n" + program.File +
                            "\nThat is normal if you cancelled the installer, or if this program has its own number.", "Not Updated", "Mark as " + row.Found.NewVersion) != 1)
                    {
                        return false;
                    }

                    WriteVersion(row.Found);
                    ages.RunIfOn();
                    return true;
                }

                var written = MarkByProgram(row);
                if (written != null)
                {
                    ages.RunIfOn();
                    Toast.Show(api, game.Name + " is now " + written + ".");
                }

                return written != null;
            }
            finally
            {
                Util.DeleteDir(temp);
                if (restart)
                {
                    StartApp(game, root, folder);
                }
            }
        }

        /// <summary>The option that fills in the destination folder, for the kinds of installer that have one.</summary>
        internal static string FolderArgument(string manifest, string folder)
        {
            var kind = Regex.Match(manifest, @"(?m)^[ \t-]*(?:Nested)?InstallerType:\s*[""']?(nullsoft|inno)\b", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
            return kind == "nullsoft" ? "/D=" + folder // has to be last, and without quotes even with spaces
                : kind == "inno" ? "/DIR=\"" + folder + "\""
                : string.Empty;
        }

        /// <summary>The box where the user writes an app's steps.</summary>
        public void EditSteps(List<Game> games)
        {
            foreach (var game in games.Where(IsApp).OrderBy(g => g.Name))
            {
                string source;
                Load().Sources.TryGetValue(game.Id, out source);
                var box = new TextBox
                {
                    Text = (StepsFor(game, source) ?? string.Empty).Replace("\n", Environment.NewLine),
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Height = 190,
                    Width = 560
                };
                if (!Window("Update Steps - " + game.Name, "What you do when it has an update, for example which option to pick in its installer. How To... in App Updates shows this. " +
                    "{folder} becomes the app's folder. Empty means no steps.", box, "Save", null, null))
                {
                    return;
                }

                var state = Load();
                state.Steps[game.Id] = box.Text.Replace("\r\n", "\n").Trim();
                Save(state);
            }
        }
    }
}
