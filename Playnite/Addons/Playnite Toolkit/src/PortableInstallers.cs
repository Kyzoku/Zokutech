using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Apps whose portable version only comes out of their own installer (OpenShot). It is run without windows into a
    /// temporary folder, where it leaves nothing but files; from there on they are like any other download, with a
    /// preview, a backup and Undo. The app's own folder is never given to the installer.
    /// </summary>
    internal partial class AppUpdates
    {
        private class Kit
        {
            public string File;      // which release file, as a pattern
            public string Program;   // what is in the folder when it worked
            public string Arguments; // without the folder
        }

        private const string KitEnding = ".kit";

        // only installers known to write nothing outside their folder with these options
        private static readonly Dictionary<string, Kit> Kits = new Dictionary<string, Kit>(StringComparer.OrdinalIgnoreCase)
        {
            { "github:OpenShot/openshot-qt", new Kit { File = @"^OpenShot-v[\d.]+-x86_64\.exe$", Program = "openshot-qt.exe",
                Arguments = "/portable=1 /currentuser /noicons /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-" } }
        };

        private static Kit KitOf(string source)
        {
            Kit kit;
            return source != null && Kits.TryGetValue(source.Trim().TrimEnd('/'), out kit) ? kit : null;
        }

        /// <summary>Marks a downloaded installer as one to take the files out of.</summary>
        private static string AsKit(string file)
        {
            var marked = file + KitEnding;
            File.Move(file, marked);
            return marked;
        }

        private static void RunKit(string file, string folder, Kit kit, CancellationToken cancel)
        {
            var installer = file.Substring(0, file.Length - KitEnding.Length); // Windows only runs it under its own name
            File.Move(file, installer);
            var maker = IsSigned(installer) ? SignedBy(installer) : null;
            if (maker == null)
            {
                throw new InvalidOperationException("Its installer isn't signed, so it wasn't run.");
            }

            Util.Log("Portable installer: " + Path.GetFileName(installer) + ", signed by " + maker);
            var start = new ProcessStartInfo(installer, kit.Arguments + " /DIR=\"" + folder + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(installer) };
            using (var process = Process.Start(start))
            {
                var clock = Stopwatch.StartNew();
                while (!process.WaitForExit(250))
                {
                    if (cancel.IsCancellationRequested || clock.Elapsed.TotalMinutes > 15)
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                        cancel.ThrowIfCancellationRequested();
                        throw new TimeoutException("Its installer took more than 15 minutes.");
                    }
                }

                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException("Its installer stopped with code " + process.ExitCode + ". Nothing in the app's folder was changed.");
                }
            }

            if (!File.Exists(Path.Combine(folder, kit.Program)))
            {
                throw new PortableFiles.LayoutException("Its installer didn't put " + kit.Program + " where it was told to.");
            }
        }

        /// <summary>True when the app's folder doesn't have this kind of portable copy yet.</summary>
        private static bool NeedsKit(Kit kit, string root)
        {
            return !new[] { root, Path.Combine(root, "Data") }.Any(f => File.Exists(Path.Combine(f, kit.Program)));
        }

        private static void CopyAll(string from, string to, CancellationToken cancel)
        {
            foreach (var rel in PortableFiles.List(from))
            {
                cancel.ThrowIfCancellationRequested();
                var target = PortableFiles.Full(to, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(PortableFiles.Full(from, rel), target);
            }
        }

        /// <summary>Puts the first copy in Data. What was there moves aside as a whole and stays until the user deletes it.</summary>
        private bool FirstKit(Game game, string root, string source, Kit kit)
        {
            var data = Path.Combine(root, "Data");
            var old = Path.Combine(root, "Data old");
            for (var i = 2; Directory.Exists(old); i++)
            {
                old = Path.Combine(root, "Data old " + i);
            }

            var had = Directory.Exists(data);
            if (Dlg.Ask(api, "Install the Portable " + game.Name + "?", "The Toolkit gets it from " + game.Name + "'s own installer and puts it in:\n     " + data +
                    (had ? "\n\nThe copy that is there now moves to \"" + Path.GetFileName(old) + "\" and stays until you delete it. The new copy starts with fresh settings." : string.Empty),
                    "Cancel", "Install It") != 1 || !TakePortable())
            {
                return false;
            }

            var temp = Util.NewTempDir();
            try
            {
                string version = null;
                string unpacked = null;
                JToken asset = null;
                DateTime? date = null;
                if (!Work("Getting " + game.Name + "...", "Couldn't Get " + game.Name, progress =>
                {
                    var repo = GitHubRepo(source);
                    AskHubAgain(repo);
                    var release = LatestHub(repo);
                    asset = UsableAssets(release).Where(a => Regex.IsMatch((string)a["name"], kit.File, RegexOptions.IgnoreCase)).ToList().SingleOrDefault();
                    if (asset == null)
                    {
                        throw new InvalidOperationException("The newest release has no installer the Toolkit knows.");
                    }

                    version = Tag(release);
                    date = FromGitHub(repo).Date;
                    var file = AsKit(DownloadAsset(asset, temp, progress.CancelToken, Percent(progress, "Downloading " + game.Name + "...")));
                    progress.Text = "Taking the files out of its installer...";
                    unpacked = UnpackFor(game, file, temp, progress.CancelToken);
                }))
                {
                    return false;
                }

                bool restart;
                if (!CloseApp(root, game.Name, out restart))
                {
                    return false;
                }

                var setup = new PortableSetup { From = FromHub, Asset = (string)asset["name"], Folder = data, Version = version };
                if (!Work("Putting " + game.Name + " in its folder...", "Couldn't Put It in Its Folder", progress =>
                {
                    if (had)
                    {
                        Directory.Move(data, old);
                    }

                    try
                    {
                        CopyAll(unpacked, data, progress.CancelToken);
                        PortableFiles.Remember(setup, PortableFiles.Map(unpacked, setup), new string[0]);
                    }
                    catch
                    {
                        Util.DeleteDir(data); // only what was just copied
                        if (had && !Directory.Exists(data))
                        {
                            Directory.Move(old, data);
                        }

                        throw;
                    }
                }))
                {
                    return false;
                }

                // backups of earlier updates belong to the copy that moved aside; Undo must not mix them into this one
                for (var backup = had ? LastBackup(game.Id) : null; backup != null; backup = LastBackup(game.Id))
                {
                    try
                    {
                        File.Move(backup.Zip, Path.Combine(old, Path.GetFileName(backup.Zip)));
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Portable installer: couldn't move " + backup.Zip + ": " + ex.Message);
                        break;
                    }
                }

                SavePortable(game.Id, setup);
                WriteVersion(new Found { Id = game.Id, Name = game.Name, OldVersion = game.Version, NewVersion = version, Date = date ?? DateTime.Today }, "Installed as portable app");
                Util.Log("Portable installer: " + game.Name + " " + version + " is in " + data + (had ? ", the old copy in " + old : string.Empty));
                ages.RunIfOn();
                var wrappers = Directory.GetFiles(root, "*.exe").Where(w => !Starters.Is(w)).Select(Path.GetFileName).ToArray();
                Dlg.Say(api, game.Name + " " + version + " Is Installed", "From now on it updates like your other portable apps." +
                    (wrappers.Length > 0 ? "\n\nThe Toolkit never changes your wrapper (" + string.Join(", ", wrappers) + "). If it started the old copy, make it start:\n     Data\\" + kit.Program : string.Empty) +
                    (had ? "\n\nWhen everything works, you can delete \"" + Path.GetFileName(old) + "\"." : string.Empty));
                return true;
            }
            finally
            {
                Util.DeleteDir(temp);
                Interlocked.Exchange(ref portableBusy, 0);
            }
        }
    }
}
