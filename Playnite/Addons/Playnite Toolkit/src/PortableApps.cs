using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Updates portable apps: Portable Setup (once per app), the update preview, Undo, and automatic updates.
    /// The files come from the app's GitHub releases. <see cref="PortableFiles"/> does the file work.
    /// </summary>
    internal partial class AppUpdates
    {
        private static readonly object portableLock = new object();
        private Dictionary<Guid, PortableSetup> portableRead; // as last read or written: the file can be many megabytes (Cinebench alone has 27,000 files)
        private string portableStamp;
        private int portableBusy; // one update, setup or undo at a time, by hand or automatic

        // ------------------------------------------------------------ what is remembered

        private string PortableFilePath
        {
            get { return Path.Combine(Path.GetDirectoryName(stateFile), "portable-apps.json"); }
        }

        /// <summary>Where the replaced files go, zipped. Listed on the Cleanup page.</summary>
        public static string PortableBackups(string dataPath)
        {
            return Path.Combine(dataPath, "portable-backups");
        }

        private string BackupFolder
        {
            get { return PortableBackups(Path.GetDirectoryName(stateFile)); }
        }

        private Dictionary<Guid, PortableSetup> LoadPortable()
        {
            lock (portableLock)
            {
                if (!File.Exists(PortableFilePath))
                {
                    portableRead = null;
                    Handled(new Guid[0]);
                    return new Dictionary<Guid, PortableSetup>();
                }

                try
                {
                    var stamp = PortableStamp();
                    if (portableRead != null && portableStamp == stamp)
                    {
                        return portableRead.ToDictionary(p => p.Key, p => p.Value.Light());
                    }

                    var all = JsonConvert.DeserializeObject<Dictionary<Guid, PortableSetup>>(Util.ReadText(PortableFilePath))
                        ?? new Dictionary<Guid, PortableSetup>();
                    foreach (var setup in all.Values)
                    {
                        setup.Tidy();
                    }

                    Handled(all.Keys);
                    KeepPortable(all, stamp);
                    return all;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Playnite Toolkit: couldn't read portable-apps.json");
                    Util.Damaged(PortableFilePath, ex);
                    return new Dictionary<Guid, PortableSetup>();
                }
            }
        }

        private string PortableStamp()
        {
            var file = new FileInfo(PortableFilePath);
            return file.LastWriteTimeUtc.Ticks + " " + file.Length;
        }

        /// <summary>Copies, so a change that was never saved can't slip in later.</summary>
        private void KeepPortable(Dictionary<Guid, PortableSetup> all, string stamp)
        {
            portableRead = all.ToDictionary(p => p.Key, p => p.Value.Light());
            portableStamp = stamp;
        }

        private void SavePortable(Guid id, PortableSetup setup)
        {
            lock (portableLock)
            {
                var all = LoadPortable();
                all[id] = setup;
                WritePortable(all);
            }
        }

        private void WritePortable(Dictionary<Guid, PortableSetup> all)
        {
            lock (portableLock)
            {
                Util.WriteText(PortableFilePath, JsonConvert.SerializeObject(all, Formatting.Indented));
                Handled(all.Keys);
                KeepPortable(all, PortableStamp());
            }
        }

        // ------------------------------------------------------------ which apps, and where

        public static bool IsPortable(Game game)
        {
            return game != null && (InPortableCategory(game) || (HasSetup(game) && !InCategory(game, "Apps (Winget)")));
        }

        private static string GitHubRepo(string source)
        {
            if (source == null || !source.StartsWith("github:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var repo = source.Substring(7).Trim().Trim('/');
            return Regex.IsMatch(repo, @"^[\w.\-]+/[\w.\-]+$") ? repo : null;
        }

        /// <summary>What the Portable Updates column says; empty for apps that aren't portable.</summary>
        private string PortableState(Game game, string source, Dictionary<Guid, PortableSetup> setups)
        {
            if (!IsPortable(game))
            {
                return string.Empty;
            }

            PortableSetup setup;
            setups.TryGetValue(game.Id, out setup);
            if (!TellsVersion(source))
            {
                return "Manual";
            }

            if (!CanUpdate(setup, source))
            {
                return setup == null && RunsOnline(game) ? "Always Newest" : HasSteps(game, source) ? "By Installer" : "Not Set Up";
            }

            return setup.Auto ? "Automatic" : "Review First";
        }

        /// <summary>The app's own folder (the one holding the wrapper), or null with the reason.</summary>
        private string PortableRoot(Game game, out string problem)
        {
            problem = null;
            var link = game.Links == null ? null
                : game.Links.FirstOrDefault(l => string.Equals(l.Name, "Directory", StringComparison.OrdinalIgnoreCase));
            var root = link == null ? null : link.Url;
            if (string.IsNullOrEmpty(root))
            {
                var file = DerivedFile(game);
                root = file == null ? null : Directory.Exists(file) ? file : Path.GetDirectoryName(file);
            }

            if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root) || !Directory.Exists(root))
            {
                problem = "Its folder wasn't found. Add a link named Directory with the app's folder to its Playnite entry.";
                return null;
            }

            root = Path.GetFullPath(root).TrimEnd('\\');
            if (string.Equals(Path.GetFileName(root), "Data", StringComparison.OrdinalIgnoreCase) &&
                Directory.GetFiles(Path.GetDirectoryName(root), "*.exe").Length > 0)
            {
                root = Path.GetDirectoryName(root);
            }

            if (root.Length <= 3)
            {
                problem = "Its folder is a whole drive (" + root + "), so the Toolkit won't touch it.";
                return null;
            }

            if (PortableFiles.Inside(api.Paths.ApplicationPath, root))
            {
                problem = "Playnite can't replace its own files while it runs. Update it with its own updater.";
                return null;
            }

            return root;
        }

        /// <summary>The programs in the root that start the app: the wrappers. None when the app's files are in the root.</summary>
        private static List<string> Wrappers(string root, string folder)
        {
            return PortableFiles.Inside(root, folder) ? new List<string>() : Directory.GetFiles(root, "*.exe").ToList();
        }

        // ------------------------------------------------------------ GitHub

        private static HttpWebRequest GitHubRequest(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "PlayniteToolkit";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 60000;
            return request;
        }

        /// <summary>
        /// Saves what a site sends. Cancel works at once, and a site that nearly stops sending is given up on instead of
        /// waited for: a stream that drips never runs into a timeout.
        /// </summary>
        private static long Receive(WebRequest request, WebResponse response, string file, long size, CancellationToken cancel, Action<long, long> step)
        {
            const int Window = 30000; // milliseconds
            const long Least = 150000; // bytes in that time, about 5 KB a second
            long done = 0, mark = 0;
            var clock = Stopwatch.StartNew();
            using (cancel.Register(request.Abort))
            {
                try
                {
                    using (var from = response.GetResponseStream())
                    using (var to = new FileStream(file, FileMode.Create))
                    {
                        from.ReadTimeout = Window;
                        var buffer = new byte[1 << 17];
                        int read;
                        while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            to.Write(buffer, 0, read);
                            done += read;
                            step(done, size);
                            if (clock.ElapsedMilliseconds > Window)
                            {
                                if (done - mark < Least && done != size)
                                {
                                    request.Abort();
                                    throw new IOException("Its site sends the file too slowly right now (" + (done >> 10) + " KB so far). Try again later.");
                                }

                                mark = done;
                                clock.Restart();
                            }
                        }
                    }
                }
                catch (WebException ex)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (ex.Status == WebExceptionStatus.Timeout)
                    {
                        throw new IOException("Its site stopped sending the file. Try again later.", ex);
                    }

                    throw;
                }
                catch (IOException)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw;
                }
            }

            cancel.ThrowIfCancellationRequested();
            return done;
        }

        // GitHub allows 60 questions an hour, so its answers are used again for half an hour
        private static readonly Dictionary<string, KeyValuePair<DateTime, string>> hubAnswers = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Before a download: a project may have replaced its files since the last answer.</summary>
        private static void AskHubAgain(string repo)
        {
            lock (hubAnswers)
            {
                foreach (var path in hubAnswers.Keys.Where(k => k.StartsWith(repo.Trim('/') + "/", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    hubAnswers.Remove(path);
                }
            }
        }

        private static JToken GitHubJson(string path)
        {
            lock (hubAnswers)
            {
                KeyValuePair<DateTime, string> known;
                if (hubAnswers.TryGetValue(path, out known) && DateTime.UtcNow - known.Key < TimeSpan.FromMinutes(30))
                {
                    return ReadHub(known.Value);
                }
            }

            var request = GitHubRequest("https://api.github.com/repos/" + path);
            request.Accept = "application/vnd.github+json";
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                var text = reader.ReadToEnd();
                if (text.Length < 400000) // Playnite is a 32-bit program, so the long lists of releases aren't kept
                {
                    lock (hubAnswers)
                    {
                        hubAnswers[path] = new KeyValuePair<DateTime, string>(DateTime.UtcNow, text);
                    }
                }

                return ReadHub(text);
            }
        }

        private static JToken ReadHub(string text)
        {
            var json = JToken.Parse(text);
            foreach (var release in json is JArray ? json.ToList() : new List<JToken> { json })
            {
                NameByTitle(release);
            }

            return json;
        }

        /// <summary>A release tagged with only a commit (RPCS3: "build-ee50b804...") goes by the version in its title.</summary>
        internal static void NameByTitle(JToken release)
        {
            var tag = release is JObject ? (string)release["tag_name"] : null;
            var title = tag == null ? Match.Empty : Regex.Match((string)release["name"] ?? string.Empty, @"\d+(?:\.\d+)+(?:-\d+)?");
            if (title.Success && Regex.IsMatch(tag, "^(?:[a-z]+[-_])?[0-9a-f]{40}$", RegexOptions.IgnoreCase))
            {
                release["tag_name"] = title.Value;
            }
        }

        private static string Explain(Exception ex)
        {
            var web = ex as WebException;
            var response = web == null ? null : web.Response as HttpWebResponse;
            var code = response == null ? 0 : (int)response.StatusCode;
            if (code == 403 && response.ResponseUri.Host.EndsWith("portableapps.com", StringComparison.OrdinalIgnoreCase))
            {
                return "PortableApps.com refused the Toolkit (403). Nothing was changed.";
            }

            if (response != null && !response.ResponseUri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase))
            {
                return code == 404 ? "The download address doesn't exist any more. Pick another under Portable Files." : "The site answered with an error (" + code + "). Try again later.";
            }

            return code == 404 ? "GitHub has no such project, or it has no releases."
                : code == 403 || code == 429 ? "GitHub's hourly limit was reached. Try again in an hour."
                : ex.Message;
        }

        private static string Tag(JToken release)
        {
            var tag = (string)release["tag_name"] ?? string.Empty;
            var digit = Regex.Match(tag, @"\d.*$");
            return digit.Success ? digit.Value : tag;
        }

        private static string Digits(string version)
        {
            return Regex.Replace(Regex.Replace(version ?? string.Empty, @"\[[^\]]*\]", string.Empty), @"\D", string.Empty);
        }

        private static string SevenZip()
        {
            foreach (var place in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
            {
                var file = string.IsNullOrEmpty(place) ? null : Path.Combine(place, "7-Zip", "7z.exe");
                if (file != null && File.Exists(file))
                {
                    return file;
                }
            }

            return null;
        }

        private static List<JToken> UsableAssets(JToken release)
        {
            var seven = SevenZip() != null;
            var assets = release["assets"] as JArray;
            return assets == null ? new List<JToken>() : assets.Where(a =>
            {
                var name = ((string)a["name"] ?? string.Empty).ToLowerInvariant();
                return name.EndsWith(".zip") || name.EndsWith(".exe") || (seven && name.EndsWith(".7z"));
            }).ToList();
        }

        /// <summary>How likely a release file is the portable Windows one; the highest is preselected.</summary>
        private static int AssetScore(string name)
        {
            var n = name.ToLowerInvariant();
            var score = 0;
            Action<string, int> rate = (pattern, points) => score += Regex.IsMatch(n, pattern) ? points : 0;
            rate("portable", 6);
            rate("win", 3);
            rate("x64|amd64|x86_64|win64|64.?bit", 2);
            rate(@"\.(zip|7z)$", 2);
            rate("gui", 1);
            rate("cli|console|server", -2);
            rate("x86(?!_64)|i[3-6]86|win32|32.?bit|ia32", -1);
            rate("setup|install", -5);
            rate("arm", -6);
            rate("source|src|symbols|debug|pdb", -6);
            rate("linux|mac|osx|darwin|android", -12);
            return score;
        }

        /// <summary>Downloads a release file, checking its size and (when GitHub lists it) its fingerprint.</summary>
        private static string DownloadAsset(JToken asset, string folder, CancellationToken cancel, Action<long, long> step)
        {
            var name = Path.GetFileName((string)asset["name"]);
            var size = asset["size"] == null ? 0L : (long)asset["size"];
            var file = Path.Combine(folder, name);
            Directory.CreateDirectory(folder);
            NeedRoom(folder, size);
            long done = 0;
            var request = GitHubRequest((string)asset["browser_download_url"]);
            using (var response = request.GetResponse())
            {
                done = Receive(request, response, file, size, cancel, step);
            }

            if (size > 0 && done != size)
            {
                throw new IOException("The download of " + name + " stopped early. Try again.");
            }

            var digest = (string)asset["digest"];
            if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(file))
                {
                    var hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
                    if (!hash.Equals(digest.Substring(7), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException("The download of " + name + " is damaged (its fingerprint is wrong). Try again.");
                    }
                }
            }

            return file;
        }

        /// <summary>Unpacks an archive into its own folder; a single .exe is just moved there.</summary>
        private static string Unpack(string file, string temp, CancellationToken cancel)
        {
            var folder = Path.Combine(temp, "files");
            Directory.CreateDirectory(folder);
            var type = Path.GetExtension(file).ToLowerInvariant();
            if (type == ".zip")
            {
                PortableFiles.Unzip(file, folder, () => cancel.IsCancellationRequested);
            }
            else if (type == ".7z" || type == ".paf")
            {
                var info = new ProcessStartInfo(SevenZip(), "x \"" + file + "\" -o\"" + folder + "\" -y -bso0 -bsp0") { UseShellExecute = false, CreateNoWindow = true };
                using (var process = Process.Start(info))
                {
                    while (!process.WaitForExit(200))
                    {
                        if (cancel.IsCancellationRequested)
                        {
                            process.Kill();
                            throw new OperationCanceledException();
                        }
                    }

                    if (process.ExitCode != 0)
                    {
                        throw new IOException("7-Zip couldn't unpack " + Path.GetFileName(file) + " (code " + process.ExitCode + ").");
                    }
                }
            }
            else
            {
                File.Move(file, Path.Combine(folder, Path.GetFileName(file)));
            }

            return folder;
        }

        private static string Latin(byte[] bytes, int count)
        {
            return Encoding.GetEncoding(28591).GetString(bytes, 0, count);
        }

        /// <summary>True for an installer (Inno Setup, NSIS) or a self-extracting archive: not the app itself.</summary>
        private static bool LooksLikeInstaller(string exe)
        {
            var buffer = new byte[4 << 20];
            int read;
            using (var stream = File.OpenRead(exe))
            {
                read = stream.Read(buffer, 0, buffer.Length);
            }

            var text = Encoding.ASCII.GetString(buffer, 0, read);
            return text.Contains("Inno Setup") || text.Contains("Nullsoft") || text.Contains("NSIS Error") || text.Contains("7-Zip SFX") || text.Contains("7z SFX") ||
                   Latin(buffer, read).Contains("7z\u00BC\u00AF\u0027\u001C") || text.Contains("Rar!\u001A");
        }

        // ------------------------------------------------------------ is it running

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int id);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);

        /// <summary>A running program's file. Works for 64-bit programs too, although Playnite is 32-bit.</summary>
        private static string ProcessFile(int id)
        {
            var handle = OpenProcess(0x1000, false, id); // query limited information
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var name = new StringBuilder(2048);
                var size = (uint)name.Capacity;
                return QueryFullProcessImageNameW(handle, 0, name, ref size) ? name.ToString() : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        /// <summary>The files of all running programs, for checking many apps at once.</summary>
        private static List<string> RunningFiles()
        {
            var files = new List<string>();
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    var file = process.Id <= 4 ? null : ProcessFile(process.Id);
                    if (file != null)
                    {
                        files.Add(file);
                    }
                }
            }

            return files;
        }

        private static List<Process> RunningFrom(string root)
        {
            var found = new List<Process>();
            foreach (var process in Process.GetProcesses())
            {
                var file = process.Id <= 4 ? null : ProcessFile(process.Id);
                if (file != null && PortableFiles.Inside(file, root))
                {
                    found.Add(process);
                }
                else
                {
                    process.Dispose();
                }
            }

            return found;
        }

        private bool WaitUntilClosed(string root, string name, int seconds)
        {
            var closed = false;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                for (var i = 0; i < seconds * 4 && !closed; i++)
                {
                    closed = RunningFrom(root).Count == 0;
                    if (!closed)
                    {
                        Thread.Sleep(250);
                    }
                }
            }, new GlobalProgressOptions("Waiting for " + name + " to close...", false));
            return closed;
        }

        /// <summary>Asks to close the app if it runs. False if the user gave up. Says if it should be started again.</summary>
        private bool CloseApp(string root, string name, out bool restart)
        {
            restart = false;
            var asked = false;
            while (true)
            {
                var running = RunningFrom(root);
                if (running.Count == 0)
                {
                    return true;
                }

                if (!asked)
                {
                    var answer = Dlg.Ask(api, name + " Is Running", "It has to close first. The Toolkit can start it again afterwards.",
                        "Cancel", "I Closed It", "Close and Restart");
                    if (answer <= 0)
                    {
                        return false;
                    }

                    if (answer == 1)
                    {
                        continue;
                    }

                    asked = true;
                    restart = true;
                    RememberRunning(root, running);
                    var closing = 0;
                    foreach (var process in running)
                    {
                        try
                        {
                            closing += process.CloseMainWindow() ? 1 : 0;
                        }
                        catch (Exception)
                        {
                            // no window, or already gone
                        }
                    }

                    if (closing > 0 && WaitUntilClosed(root, name, 5))
                    {
                        return true;
                    }

                    // a tray app: closing its window only hides it
                    api.Dialogs.ActivateGlobalProgress(progress => AskToExit(RunningFrom(root)), new GlobalProgressOptions("Asking " + name + " to exit...", false));
                    if (WaitUntilClosed(root, name, 3))
                    {
                        return true;
                    }

                    continue;
                }

                var force = Dlg.Ask(api, name + " Didn't Close", "It is still running and may be asking you something.\nClosing it by force loses unsaved work.",
                    "Cancel", "Force Close", "Check Again");
                if (force <= 0)
                {
                    return false;
                }

                if (force == 1)
                {
                    foreach (var process in running)
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch (Exception ex)
                        {
                            Util.Log("Portable update: couldn't close " + name + ": " + ex.Message);
                        }
                    }

                    if (!WaitUntilClosed(root, name, 5))
                    {
                        Dlg.Say(api, name + " Is Still Running", "Windows didn't let the Toolkit close it, probably because it runs as administrator. Close it yourself, then choose Check Again.");
                    }
                }
            }
        }

        private void StartApp(Game game, string root, string folder)
        {
            try
            {
                var ran = WhatRan(game, root, folder);
                if (ran != null)
                {
                    // the program itself, with what it was started with: its wrapper may open a launcher instead
                    Process.Start(new ProcessStartInfo(ran.File) { Arguments = ran.Arguments, WorkingDirectory = Path.GetDirectoryName(ran.File), UseShellExecute = true });
                    Util.Log("Started again: " + ran.File + (ran.Arguments.Length == 0 ? string.Empty : " (with its options)"));
                    return;
                }

                // the wrapper if there is one, the way the app is normally started
                var file = DerivedFile(game);
                var wrappers = Wrappers(root, folder);
                if (file == null || !File.Exists(file) || !PortableFiles.Inside(file, root))
                {
                    file = wrappers.FirstOrDefault() ?? Directory.GetFiles(folder, "*.exe").FirstOrDefault();
                }

                if (file != null)
                {
                    Process.Start(new ProcessStartInfo(file) { WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                Util.Log("Portable update: couldn't start " + game.Name + " again: " + ex.Message);
                Toast.Show(api, game.Name + " couldn't be started again. Start it yourself.");
            }
        }

        // ------------------------------------------------------------ running work with a progress window

        /// <summary>Runs the work behind a progress window. True if it finished; shows the error if it didn't.</summary>
        private bool Work(string title, string failed, Action<GlobalProgressActionArgs> work)
        {
            Exception error = null;
            var cancelled = false;
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                try
                {
                    work(progress);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            }, new GlobalProgressOptions(title, true) { IsIndeterminate = true });
            if (error != null)
            {
                logger.Warn(error, "Playnite Toolkit: " + failed);
                Util.Log("Portable update: " + failed + ": " + error.Message);
                Dlg.Say(api, failed, Explain(error));
            }

            return error == null && !cancelled;
        }

        private static Action<long, long> Percent(GlobalProgressActionArgs progress, string text)
        {
            var last = -1L;
            return (done, size) =>
            {
                var now = size > 0 ? done * 100 / size : done >> 20;
                if (now != last)
                {
                    last = now;
                    progress.Text = text + (size > 0 ? "  " + now + "% of " + Util.FormatSize(size) : "  " + now + " MB");
                }
            };
        }

        private bool TakePortable()
        {
            if (Interlocked.CompareExchange(ref portableBusy, 1, 0) == 0)
            {
                return true;
            }

            Dlg.Say(api, "An Update Is Running", "The Toolkit is updating a portable app right now. Try again in a moment.");
            return false;
        }

        // ------------------------------------------------------------ Portable Setup

        public void SetUpPortable(List<Game> games)
        {
            var portable = games.Where(CanSetUp).OrderBy(g => g.Name).ToList();
            if (portable.Count == 0)
            {
                Dlg.Say(api, "Can't Be Set Up", "Only apps in an \"Apps (\" category can be, except Winget ones.");
                return;
            }

            foreach (var game in portable)
            {
                string source;
                Load().Sources.TryGetValue(game.Id, out source);
                if (StepsFor(game, source) != null && !LoadPortable().ContainsKey(game.Id) &&
                    Dlg.Ask(api, game.Name + " Updates with Its Installer", "It has update steps, so it needs no setup. Choose Update to follow them.\nSetting it up only works for apps with a .zip or a plain program to download.",
                        "Set It Up Anyway", "Close") != 0)
                {
                    continue;
                }

                if (!SetUpOne(game))
                {
                    break;
                }
            }
        }

        private string AskRepo(Game game, string repo)
        {
            while (true)
            {
                var answer = Dlg.Input(api, "GitHub Project of " + game.Name, "Its GitHub page or owner/name, like ShareX/ShareX.", repo, "OK");
                if (answer == null)
                {
                    return null;
                }

                var text = Regex.Replace(answer.Trim(), @"^(https?://)?(www\.)?github\.com/|^github:", string.Empty, RegexOptions.IgnoreCase);
                var match = Regex.Match(text, @"^([\w.\-]+/[\w.\-]+)");
                if (match.Success)
                {
                    return Regex.Replace(match.Groups[1].Value, @"\.git$", string.Empty);
                }

                repo = answer;
                Dlg.Say(api, "That Isn't a GitHub Project", "It should look like ShareX/ShareX or https://github.com/ShareX/ShareX.");
            }
        }

        private static FrameworkElement SetupRow(string label, FrameworkElement middle, FrameworkElement right)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var name = Ui.Muted(label);
            name.Width = 110;
            name.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            if (right != null)
            {
                right.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);
            }

            row.Children.Add(middle);
            return row;
        }

        private string SourceOf(Game game)
        {
            string source;
            Load().Sources.TryGetValue(game.Id, out source);
            return source;
        }

        private bool SetUpOne(Game game)
        {
            string problem;
            var root = PortableRoot(game, out problem);
            if (root == null)
            {
                Dlg.Say(api, game.Name + " Can't Be Set Up", problem);
                return false;
            }

            var installerFolder = PortableAppsFolder(game);
            var kit = KitOf(SourceOf(game));
            if (kit != null && (installerFolder != null || NeedsKit(kit, root)))
            {
                return FirstKit(game, root, SourceOf(game), kit);
            }

            var paf = installerFolder != null && !LoadPortable().ContainsKey(game.Id);
            if (paf && (SevenZip() == null || (PafPageOf(game, installerFolder) == null && PafPage(SourceOf(game)) == null)))
            {
                ShowPortableAppsHelp(game, installerFolder);
                return false;
            }

            AlreadyThere(game); // compared with the version that is really in the folder
            if (!VersionChecked(game) || !TakePortable())
            {
                return false;
            }

            var temp = Util.NewTempDir();
            try
            {
                string source;
                Load().Sources.TryGetValue(game.Id, out source);
                PortableSetup before;
                LoadPortable().TryGetValue(game.Id, out before);
                var moved = before != null && installerFolder == null && !FollowFolder(game, root, before);
                if (paf || kit != null || PartOf(source) != null || moved || !CanUpdate(before, source))
                {
                    // the first time without the window; it only opens when something isn't clear
                    string how = null;
                    var unclear = false;
                    var ok = Work("Setting up " + game.Name + "...", game.Name + " Couldn't Be Set Up", progress =>
                    {
                        try
                        {
                            how = SetUpAlone(game, temp, UpdateLog(), progress.CancelToken, Percent(progress, "Downloading for " + game.Name));
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            if (paf || kit != null || PartOf(source) != null)
                            {
                                throw;
                            }

                            unclear = true;
                            Util.Log("Portable Setup window needed for " + game.Name + ": " + Explain(ex));
                        }
                    });
                    if (unclear)
                    {
                        return SetupWindow(game, root, temp);
                    }

                    if (ok)
                    {
                        Toast.Show(api, game.Name + " is set up: " + how + ".");
                    }
                    else if (paf)
                    {
                        ShowPortableAppsHelp(game, installerFolder); // by hand it always works
                    }

                    return ok;
                }

                return SetupWindow(game, root, temp);
            }
            finally
            {
                Util.DeleteDir(temp);
                Interlocked.Exchange(ref portableBusy, 0);
            }
        }

        private bool SetupWindow(Game game, string root, string temp)
        {
            var state = Load();
            string source;
            state.Sources.TryGetValue(game.Id, out source);
            PortableSetup old;
            LoadPortable().TryGetValue(game.Id, out old);
            if (old != null && !FolderFits(root, old.Folder))
            {
                old = WithoutFolder(old); // the files are looked for again
            }

            string origin = null, repo = null; // where the files come from: the kind, and the project, package or address
            if (CanUpdate(old, source))
            {
                origin = Origin(old);
                repo = origin == FromHub ? GitHubRepo(source) : origin == FromPackage ? WingetId(source) : origin == FromPaf ? PafPage(source) : old.Address;
            }
            else
            {
                old = null; // it was made for another source

                // the entry's own GitHub link is a good first guess
                var guess = game.Links == null ? null : game.Links.Select(l => Regex.Match(l.Url ?? string.Empty, @"github\.com/([\w.\-]+/[\w.\-]+)", RegexOptions.IgnoreCase))
                    .Where(m => m.Success).Select(m => m.Groups[1].Value).FirstOrDefault();
                if (!FirstPlace(game, source, guess, out origin, out repo))
                {
                    return false;
                }
            }

            // what the window works on
            JToken release = null;
            var exact = false;
            List<JToken> assets = new List<JToken>();
            string chosenFolder = old == null ? null : old.Folder; // null = find it
            var folder = old == null ? null : old.Folder;
            var strip = old == null ? string.Empty : old.Strip;
            Dictionary<string, string> download = null; // set once compared
            string unpacked = null, unpackedName = null;
            string renameFrom = null, renameTo = null; // the program has another name in the download
            var rows = new List<Tuple<PortableFiles.Learned, CheckBox>>();
            var leaveOut = old == null ? new List<string>() : new List<string>(old.LeaveOut);
            var bringBack = old == null ? new List<string>() : new List<string>(old.Wanted);

            Func<string, string, bool> fetch = (kind, wanted) =>
            {
                JToken found = null;
                List<JToken> some = null;
                var same = false;
                if (!Work("Looking for the files of " + game.Name + "...", "Couldn't Find the Files", progress =>
                {
                    found = FindRelease(kind, wanted, source, game.Name, game.Version, out same, out some);
                }))
                {
                    return false;
                }

                release = found;
                exact = same;
                assets = some;
                return true;
            };
            while (!fetch(origin, repo))
            {
                if (origin == FromPackage)
                {
                    return false; // nothing to change here; the message said why
                }

                repo = AskPlace(origin, game, source, repo);
                if (repo == null)
                {
                    return false;
                }
            }

            // ---- the window
            var originBox = new ComboBox { Width = 170 };
            var fromBox = Dlg.Field(new TextBox { IsReadOnly = true });
            var fileBox = new ComboBox();
            var saveBox = new ComboBox();
            var folderBox = Dlg.Field(new TextBox { IsReadOnly = true });
            // the program's name in the folder; it can be another one than in the download
            var nameBox = Dlg.Field(new TextBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left });
            var nameNote = Ui.Muted(string.Empty);
            nameNote.MaxWidth = double.PositiveInfinity;
            nameNote.VerticalAlignment = VerticalAlignment.Center;
            nameNote.Margin = new Thickness(10, 0, 0, 0);
            string programRel = null, theirRel = null; // the program below "folder" now, and in the download
            var untouched = Ui.Text(string.Empty);
            untouched.VerticalAlignment = VerticalAlignment.Center;
            var note = Ui.Muted(string.Empty);
            note.MaxWidth = double.PositiveInfinity;
            note.Margin = new Thickness(0, 0, 0, 6);
            var filesPanel = new StackPanel();
            var compare = new Button { Content = "Compare Files", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            var addFile = new Button { Content = "Add File...", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            var addFolder = new Button { Content = "Add Folder...", Padding = new Thickness(14, 6, 14, 6) };
            var save = new Button { Content = "Save Setup" };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            var auto = Dlg.Switch(new CheckBox { IsChecked = old != null && old.Auto, IsEnabled = old != null && old.Reviewed, VerticalAlignment = VerticalAlignment.Center });
            var saveRow = SetupRow("Saved As", saveBox, null);

            Func<string> assetName = () => fileBox.SelectedIndex < 0 ? null : (string)assets[fileBox.SelectedIndex]["name"];
            Func<bool> single = () => assetName() != null && assetName().EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

            // the files of the download that are left out
            var leftPanel = new StackPanel();
            var chooseLeft = new Button { Content = "Choose Files...", Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), IsEnabled = false };
            ToolTipService.SetShowOnDisabled(chooseLeft, true);
            var deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Func<PortableSetup> soFar = () => new PortableSetup
            {
                Folder = folder,
                SaveAs = single() && saveBox.SelectedIndex >= 0 ? (string)((ComboBoxItem)saveBox.SelectedItem).Content : null,
                RenameTo = renameTo,
                LeaveOut = leaveOut,
                Wanted = bringBack,
                Files = old == null ? PortableSetup.NewMap() : old.Files,
                Shipped = old == null ? PortableSetup.NewMap() : old.Shipped
            };
            Action showLeft = null;
            showLeft = () =>
            {
                chooseLeft.ToolTip = download == null ? "Compare the files first" : null;
                chooseLeft.IsEnabled = download != null && !single();
                leftPanel.Children.Clear();
                if (leaveOut.Count == 0)
                {
                    leftPanel.Children.Add(Ui.Muted("Nothing is left out."));
                }

                foreach (var each in leaveOut.OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList())
                {
                    var rel = each;
                    var line = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                    var back = new Button { Content = "Add Back", Padding = new Thickness(12, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                    back.Click += delegate
                    {
                        leaveOut.Remove(rel);
                        bringBack.Add(rel); // it comes with the next update, though it is missing now
                        save.IsEnabled = true;
                        showLeft();
                    };
                    DockPanel.SetDock(back, Dock.Right);
                    line.Children.Add(back);
                    var words = new StackPanel();
                    words.Children.Add(Dlg.OneLine(rel));
                    words.Children.Add(Dlg.OneLine(deleted.Contains(rel) ? "You deleted it, so it starts here"
                        : File.Exists(PortableFiles.Full(folder, rel)) ? "Moves to the backup at the next update" : "Not in your folder", true));
                    line.Children.Add(words);
                    leftPanel.Children.Add(line);
                }
            };
            chooseLeft.Click += delegate
            {
                var chosen = ChooseLeftOut(game, soFar(), download, leaveOut, MainFile(game, folder));
                if (chosen == null)
                {
                    return;
                }

                bringBack.AddRange(leaveOut.Where(l => !chosen.Contains(l, StringComparer.OrdinalIgnoreCase)));
                bringBack.RemoveAll(w => PortableFiles.IsKept(chosen, w));
                leaveOut.Clear();
                leaveOut.AddRange(chosen);
                save.IsEnabled = true;
                showLeft();
            };


            Action<PortableFiles.Learned> addRow = item =>
            {
                var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                foreach (var width in new[] { new GridLength(30), new GridLength(1, GridUnitType.Star), new GridLength(255), new GridLength(75), new GridLength(95) })
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
                }

                var tick = new CheckBox { IsChecked = item.Ticked, VerticalAlignment = VerticalAlignment.Center };
                var name = Ui.Text(item.Rel + (item.Count > 1 ? "  (" + item.Count + " files)" : string.Empty));
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.ToolTip = item.Rel;
                var cells = new FrameworkElement[]
                {
                    tick, name, Ui.Muted(item.Why), Ui.Muted(item.Size > 0 ? Util.FormatSize(item.Size) : string.Empty),
                    Ui.Muted(item.Changed.Year > 1980 ? item.Changed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty)
                };
                for (var i = 0; i < cells.Length; i++)
                {
                    cells[i].VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(cells[i], i);
                    grid.Children.Add(cells[i]);
                }

                rows.Add(Tuple.Create(item, tick));
                filesPanel.Children.Add(grid);
            };

            Action showFolder = () =>
            {
                folderBox.Text = folder ?? "Found when the files are compared";
                var wrappers = PortableFiles.HasWrapper(root) ? Directory.GetFiles(root, "*.exe").ToList() : new List<string>();
                untouched.Text = wrappers.Count == 0 ? "No wrapper here; the app's own files are in its main folder"
                    : string.Join(", ", wrappers.Select(Path.GetFileName).ToArray()) + (Starters.All(wrappers) ? "  (starter)" : "  (wrapper)") + ", and everything else outside Data";
            };

            Action showName = () =>
            {
                programRel = theirRel = null;
                if (download != null && single())
                {
                    programRel = (string)((ComboBoxItem)saveBox.SelectedItem).Content;
                    theirRel = assetName();
                }
                else if (download != null && origin != FromPaf)
                {
                    var main = MainFile(game, folder);
                    var there = download.Keys.Where(k => k.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(PortableFiles.Full(folder, k))).ToList();
                    programRel = main != null && download.ContainsKey(main) ? main : renameTo ?? (there.Count == 1 ? there[0] : null);
                    programRel = programRel == null ? null : download.Keys.First(k => string.Equals(k, programRel, StringComparison.OrdinalIgnoreCase));
                    theirRel = programRel == null ? null : string.Equals(programRel, renameTo, StringComparison.OrdinalIgnoreCase) ? renameFrom : programRel;
                }

                var usable = programRel != null && File.Exists(PortableFiles.Full(folder, programRel));
                programRel = usable ? programRel : null;
                nameBox.IsEnabled = usable;
                nameBox.Text = usable ? PortableFiles.RealName(PortableFiles.Full(folder, programRel)) : string.Empty;
                nameNote.Text = usable ? Path.GetFileName(theirRel) + " in the download" : download == null ? "Compare the files first" :
                    origin == FromPaf ? "Apps from PortableApps.com keep their names" : "The entry's Play action doesn't open a program of the download";
            };

            Action needCompare = () =>
            {
                download = null;
                showName();
                rows.Clear();
                filesPanel.Children.Clear();
                note.Text = "Compares the folder with a fresh copy of " + Tag(release) + " to find your files. Nothing is changed.";
                note.Foreground = Tk.MutedBrush;
                compare.Content = "Compare Files";
                compare.Tag = Look.Primary;
                save.Tag = null;
                save.IsEnabled = false;
                addFile.IsEnabled = addFolder.IsEnabled = false;
                showLeft();
            };

            var filling = false;
            Action fill = () =>
            {
                filling = true;
                originBox.SelectedIndex = Array.IndexOf(Origins, origin);
                fromBox.Text = (origin == FromAddress ? PortableFiles.ShowAddress(repo) : repo) + "   (" + (exact ? "your version, " : "newest, yours isn't offered: ") + Tag(release) + ")";
                fileBox.Items.Clear();
                foreach (var asset in assets)
                {
                    fileBox.Items.Add(new ComboBoxItem { Content = (string)asset["name"] + ((long)asset["size"] > 0 ? "   " + Util.FormatSize((double)asset["size"]) : string.Empty) });
                }

                var before = old == null || old.Asset == null ? new List<string>() : PortableFiles.SameAsset(old.Asset, assets.Select(a => (string)a["name"]));
                fileBox.SelectedIndex = before.Count == 1 ? assets.FindIndex(a => (string)a["name"] == before[0]) : 0;
                filling = false;
            };

            Action fillSaveAs = () =>
            {
                saveRow.Visibility = single() ? Visibility.Visible : Visibility.Collapsed;
                saveBox.Items.Clear();
                if (!single())
                {
                    return;
                }

                // a single program replaces the one already there, under the name it has there
                var from = string.Empty;
                var start = DerivedFile(game);
                var real = start != null && File.Exists(start) && PortableFiles.Inside(start, root) ? RealProgram(start, ref from) : null;
                var place = PortableFiles.HasWrapper(root) ? Path.Combine(root, "Data") : root;
                if (real != null && PortableFiles.Inside(real, place))
                {
                    place = Path.GetDirectoryName(real);
                }

                folder = chosenFolder ?? place;
                strip = string.Empty;
                foreach (var exe in Directory.GetFiles(folder, "*.exe").OrderByDescending(f => new FileInfo(f).Length))
                {
                    saveBox.Items.Add(new ComboBoxItem { Content = Path.GetFileName(exe) });
                }

                var wanted = old != null && old.SaveAs != null ? old.SaveAs : real != null ? Path.GetFileName(real) : null;
                var index = saveBox.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => string.Equals((string)i.Content, wanted, StringComparison.OrdinalIgnoreCase));
                saveBox.SelectedIndex = saveBox.Items.Count == 0 ? -1 : Math.Max(0, index);
                showFolder();
            };

            fileBox.SelectionChanged += delegate
            {
                if (!filling)
                {
                    folder = chosenFolder;
                    fillSaveAs();
                    showFolder();
                    needCompare();
                }
            };
            saveBox.SelectionChanged += delegate
            {
                if (!filling && download != null)
                {
                    needCompare();
                }
            };

            var changeRepo = new Button { Content = "Change...", Padding = new Thickness(14, 5, 14, 5) };
            changeRepo.Click += delegate
            {
                var other = AskPlace(origin, game, source, repo);
                if (other != null && fetch(origin, other))
                {
                    repo = other;
                    fill();
                    folder = chosenFolder;
                    fillSaveAs();
                    showFolder();
                    needCompare();
                }
            };

            foreach (var name in OriginNames)
            {
                originBox.Items.Add(new ComboBoxItem { Content = name });
            }

            originBox.SelectionChanged += delegate
            {
                var kind = originBox.SelectedIndex < 0 ? origin : Origins[originBox.SelectedIndex];
                if (filling || kind == origin)
                {
                    return;
                }

                var other = AskPlace(kind, game, source, null);
                if (other != null && fetch(kind, other))
                {
                    origin = kind;
                    repo = other;
                    folder = chosenFolder;
                }

                fill(); // also puts the old choice back if this one didn't work out
                fillSaveAs();
                showFolder();
                needCompare();
            };

            var changeFolder = new Button { Content = "Change...", Padding = new Thickness(14, 5, 14, 5) };
            changeFolder.Click += delegate
            {
                var picked = api.Dialogs.SelectFolder();
                if (string.IsNullOrEmpty(picked))
                {
                    return;
                }

                picked = Path.GetFullPath(picked).TrimEnd('\\');
                if (!PortableFiles.Inside(picked, root))
                {
                    Dlg.Say(api, "Not This App's Folder", "Pick " + root + " or a folder inside it.");
                    return;
                }

                if (PortableFiles.Inside(root, picked) && PortableFiles.HasWrapper(root))
                {
                    Dlg.Say(api, "That Folder Has the Wrapper", "The wrapper must never be replaced, so the files have to go in a folder below it, such as Data.");
                    return;
                }

                chosenFolder = folder = picked;
                fillSaveAs();
                showFolder();
                needCompare();
            };

            compare.Click += delegate
            {
                var asset = assets[fileBox.SelectedIndex];
                var name = (string)asset["name"];
                var key = origin + "|" + name + "|" + Tag(release) + "|" + repo;
                if (single() && saveBox.SelectedIndex < 0)
                {
                    Dlg.Say(api, "No Program to Replace", "There is no .exe in " + folder + ". Pick the folder that has the app's program.");
                    return;
                }

                var saveAs = single() ? (string)((ComboBoxItem)saveBox.SelectedItem).Content : null;
                List<PortableFiles.Learned> learned = null;
                Dictionary<string, string> map = null;
                var equal = 0;
                if (!Work("Getting " + name + "...", "Couldn't Compare the Files", progress =>
                {
                    if (unpackedName != key)
                    {
                        unpackedName = null;
                        var dir = Path.Combine(temp, Guid.NewGuid().ToString("N"));
                        var file = GetFile(origin, repo, asset, Tag(release), dir, progress.CancelToken, Percent(progress, "Getting " + name + "..."));
                        progress.Text = "Unpacking " + name + "...";
                        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) != (saveAs != null))
                        {
                            throw new InvalidOperationException(saveAs == null ? "The download is a single program, not an archive. Use the link of a .zip, or one that ends in .exe." : "The download isn't a plain program.");
                        }

                        unpacked = UnpackFor(game, file, dir, progress.CancelToken);
                        unpackedName = key;
                    }

                    progress.Text = "Comparing with your files...";
                    if (saveAs == null)
                    {
                        PortableFiles.Match(root, origin == FromPaf ? PortableAppsFolder(game) : chosenFolder, PortableFiles.List(unpacked), out folder, out strip);
                    }

                    renameFrom = renameTo = null;
                    map = PortableFiles.Map(unpacked, new PortableSetup { Folder = folder, Strip = strip, SaveAs = saveAs });
                    learned = PortableFiles.Learn(folder, map, exact, Tag(release), out equal);
                    NotYours(origin, learned);
                }))
                {
                    return;
                }

                string theirs = null, mine = null;
                if (saveAs == null)
                {
                    var under = string.Empty;
                    var starts = DerivedFile(game);
                    var program = starts != null && File.Exists(starts) && PortableFiles.Inside(starts, root) ? RealProgram(starts, ref under) : null;
                    var renamed = false;
                    if (PortableFiles.OtherName(folder, map, program == null ? null : Path.GetFileName(program), out theirs, out mine))
                    {
                        renamed = (old != null && old.RenameFrom == theirs && old.RenameTo == mine) || PortableFiles.SameContent(map[theirs], Path.Combine(folder, mine));
                        var answer = renamed ? 0 : Dlg.Ask(api, "Is This the Right Download?", name + " has " + theirs + ", but your folder has " + mine + ".\nIf the app was renamed, the Toolkit can save it under your name at every update.",
                            "It Was Renamed", "Keep Both", "Pick Another File");
                        if (answer != 0 && answer != 1)
                        {
                            fileBox.Focus();
                            fileBox.IsDropDownOpen = fileBox.Items.Count > 1;
                            return;
                        }

                        renamed = answer == 0;
                    }

                    if (renamed)
                    {
                        if (!Work("Comparing with your files...", "Couldn't Compare the Files", progress =>
                        {
                            map = PortableFiles.Map(unpacked, new PortableSetup { Folder = folder, Strip = strip, RenameFrom = theirs, RenameTo = mine });
                            learned = PortableFiles.Learn(folder, map, exact, Tag(release), out equal);
                        }))
                        {
                            return;
                        }

                        renameFrom = theirs;
                        renameTo = mine;
                    }
                }

                // an installer can also hide in a zip, alone or with a text file
                var suspect = saveAs != null ? map[saveAs] : map.Count <= 3 ? map.Values.FirstOrDefault(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) : null;
                if (suspect != null && LooksLikeInstaller(suspect) &&
                    Dlg.Ask(api, "This Isn't the App Itself", name + " looks like an installer or a self-extracting archive. Using it would break the portable copy.",
                        "Use It Anyway", "Pick Another File") != 0)
                {
                    return;
                }

                download = map;
                rows.Clear();
                filesPanel.Children.Clear();
                foreach (var item in learned)
                {
                    // choices made before stay as they were
                    if (old != null)
                    {
                        item.Ticked = PortableFiles.IsKept(old.Keep, item.Rel) || (item.Ticked && !old.Files.ContainsKey(item.Rel));
                    }

                    addRow(item);
                }

                if (old != null)
                {
                    foreach (var keep in old.Keep.Where(k => learned.All(l => !string.Equals(l.Rel, k, StringComparison.OrdinalIgnoreCase))))
                    {
                        addRow(new PortableFiles.Learned { Rel = keep, Why = "Kept earlier", Ticked = true });
                    }
                }

                showFolder();
                var known = map.Keys.Count(k => File.Exists(PortableFiles.Full(folder, k)));
                var few = known * 2 < map.Count;
                note.Text = few ? "Only " + known + " of the download's " + map.Count + " files are in this folder. Check that the file and the folder are the right ones."
                    : (rows.Count == 0 ? "No files of yours were found. " : "Ticked files are always kept. Untick old program files (.exe, .dll) that are left over; they go in the backup at the next update. Settings and data stay either way. ") +
                      (exact ? string.Empty : "Your version isn't offered any more, so this is compared with " + Tag(release) + ". ") +
                      (renameFrom == null ? string.Empty : renameFrom + " is saved as " + renameTo + ".");
                // your own version's program must be the same file; if not, the version is probably wrong
                var odd = exact && !few ? learned.FirstOrDefault(l => l.Rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && map.ContainsKey(l.Rel)) : null;
                if (odd != null)
                {
                    note.Text = odd.Rel + " isn't the one from " + Tag(release) + ", so you probably have another version. Change it under You Have, then compare again.";
                }

                if (!few && odd == null && saveAs == null)
                {
                    var gone = PortableFiles.Deleted(soFar(), map.Keys, exact, MainFile(game, folder));
                    leaveOut.AddRange(gone);
                    deleted.UnionWith(gone);
                }

                showLeft();
                showName();
                note.Foreground = few || odd != null ? new SolidColorBrush(Ui.Warn) : Tk.MutedBrush;
                compare.Content = "Compare Again";
                compare.Tag = null;
                save.Tag = Look.Primary;
                save.IsEnabled = true;
                addFile.IsEnabled = addFolder.IsEnabled = true;
            };

            Action<string, bool> addKeep = (path, isFolder) =>
            {
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                path = Path.GetFullPath(path).TrimEnd('\\');
                if (!PortableFiles.Inside(path, folder) || PortableFiles.Inside(folder, path))
                {
                    Dlg.Say(api, "Not in the App's Files", "Pick something inside " + folder + ". Everything outside it is never touched anyway.");
                    return;
                }

                var rel = path.Substring(folder.TrimEnd('\\').Length + 1) + (isFolder ? "\\" : string.Empty);
                var there = rows.FirstOrDefault(r => string.Equals(r.Item1.Rel, rel, StringComparison.OrdinalIgnoreCase));
                if (there != null)
                {
                    there.Item2.IsChecked = true;
                    return;
                }

                addRow(new PortableFiles.Learned { Rel = rel, Why = "Added by you", Ticked = true });
            };
            addFile.Click += delegate { addKeep(api.Dialogs.SelectFile("All files|*.*"), false); };
            addFolder.Click += delegate { addKeep(api.Dialogs.SelectFolder(), true); };

            var versionText = Ui.Text(string.Empty);
            versionText.VerticalAlignment = VerticalAlignment.Center;
            var changeVersion = new Button { Content = "Change...", Padding = new Thickness(14, 5, 14, 5) };
            changeVersion.Click += delegate
            {
                var answer = Dlg.Input(api, "Version of " + game.Name, "The one that is really in its folder.", game.Version);
                var version = (answer ?? string.Empty).Trim();
                if (version.Length > 0 && version != game.Version)
                {
                    SetVersion(game, version, null);
                    versionText.Text = version;
                    if (fetch(origin, repo))
                    {
                        fill();
                        folder = chosenFolder;
                        fillSaveAs();
                        showFolder();
                        needCompare();
                    }
                }
            };
            versionText.Text = string.IsNullOrEmpty(game.Version) ? "None" : game.Version;

            var body = new StackPanel();
            var part = new StackPanel();
            part.Children.Add(SetupRow("You Have", versionText, changeVersion));
            var fromLine = new DockPanel();
            originBox.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(originBox, Dock.Left);
            fromLine.Children.Add(originBox);
            fromLine.Children.Add(fromBox);
            part.Children.Add(SetupRow("Files From", fromLine, changeRepo));
            part.Children.Add(SetupRow("File", fileBox, null));
            part.Children.Add(saveRow);
            body.Children.Add(PageParts.Card("Download", "The same file is picked at every update.", part));
            part = new StackPanel();
            part.Children.Add(SetupRow("Files Go In", folderBox, changeFolder));
            var nameLine = new DockPanel();
            DockPanel.SetDock(nameBox, Dock.Left);
            nameLine.Children.Add(nameBox);
            nameLine.Children.Add(nameNote);
            part.Children.Add(SetupRow("Program Name", nameLine, null));
            part.Children.Add(SetupRow("Never Touched", untouched, null));
            body.Children.Add(PageParts.Card("Folder", root, part));
            part = new StackPanel();
            part.Children.Add(note);
            part.Children.Add(filesPanel);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            tools.Children.Add(compare);
            tools.Children.Add(addFile);
            tools.Children.Add(addFolder);
            part.Children.Add(tools);
            body.Children.Add(PageParts.Card("Your Files", "Settings and anything else that isn't the app's own.", part));
            part = new StackPanel();
            part.Children.Add(leftPanel);
            part.Children.Add(chooseLeft);
            body.Children.Add(PageParts.Card("Left Out", "Files in the download you don't want. Updates skip them.", part));

            fill();
            fillSaveAs();
            showFolder();
            needCompare();

            var autoLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            autoLine.Children.Add(auto);
            var autoText = Ui.Text("Update Automatically");
            autoText.Margin = new Thickness(8, 0, 10, 0);
            autoText.VerticalAlignment = VerticalAlignment.Center;
            autoLine.Children.Add(autoText);
            if (!auto.IsEnabled)
            {
                var why = Ui.Muted("After the first reviewed update");
                why.VerticalAlignment = VerticalAlignment.Center;
                autoLine.Children.Add(why);
            }
            else
            {
                // the switch works without comparing again
                auto.Click += delegate { save.IsEnabled = true; };
            }

            var window = Dlg.Shell(api, "Set Up Updates: " + game.Name, "Done once. Only renaming the program changes anything in the app's folder.", PageParts.Scroll(body), autoLine, cancel, save);
            window.Width = 900;
            window.Height = Math.Min(760, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "portable-setup");
            var done = false;
            save.Click += delegate
            {
                PortableSetup setup;
                string file = null, newName = null; // the program and its new name, when it gets one
                var restart = false;
                if (download == null)
                {
                    setup = old; // only the switch or what is left out was changed
                    setup.Auto = auto.IsChecked == true;
                    setup.LeaveOut = leaveOut;
                    setup.Wanted = bringBack;
                }
                else
                {
                    var finalRel = programRel;
                    if (programRel != null)
                    {
                        file = PortableFiles.Full(folder, programRel);
                        var now = PortableFiles.RealName(file);
                        file = Path.Combine(Path.GetDirectoryName(file), now);
                        var below = programRel.Substring(0, programRel.LastIndexOf('\\') + 1);
                        string problem;
                        var others = Directory.GetFiles(Path.GetDirectoryName(file)).Select(Path.GetFileName)
                            .Concat(download.Keys.Where(k => k.LastIndexOf('\\') + 1 == below.Length && k.StartsWith(below, StringComparison.OrdinalIgnoreCase)).Select(k => k.Substring(below.Length)))
                            .Where(f => !string.Equals(f, now, StringComparison.OrdinalIgnoreCase));
                        newName = CheckName(nameBox.Text, others, out problem);
                        if (newName == null)
                        {
                            Dlg.Say(api, "That Name Can't Be Used", problem);
                            nameBox.Focus();
                            return;
                        }

                        finalRel = below + newName;
                        if (newName == now)
                        {
                            newName = null; // it is called that already
                        }
                        else if (!string.Equals(newName, now, StringComparison.OrdinalIgnoreCase) &&
                            (!AskRename(game, root, folder, file, newName, File.Exists(file + ".config")) || !CloseApp(root, game.Name, out restart)))
                        {
                            return;
                        }
                    }

                    var renames = old == null ? new List<string[]>() : new List<string[]>(old.Renames);
                    if (newName != null)
                    {
                        try
                        {
                            PortableFiles.Rename(folder, programRel, finalRel);
                        }
                        catch (Exception ex)
                        {
                            Util.Log("Program not renamed: " + file + ": " + ex.Message);
                            if (restart)
                            {
                                StartApp(game, root, folder);
                            }

                            Dlg.Say(api, "The Program Wasn't Renamed", ex.Message + "\nNothing was changed.");
                            return;
                        }

                        renames.Add(new[] { programRel, finalRel });
                    }

                    var other = !single() && programRel != null; // under another name than in the download, if only in its capitals
                    setup = new PortableSetup
                    {
                        Renames = renames,
                        From = origin,
                        Address = origin == FromAddress ? repo : null,
                        ForceClose = old != null && old.ForceClose,
                        CloseIdle = old != null && old.CloseIdle,
                        Asset = assetName(),
                        Folder = folder,
                        Strip = strip,
                        SaveAs = single() ? finalRel ?? (string)((ComboBoxItem)saveBox.SelectedItem).Content : null,
                        RenameFrom = !other ? renameFrom : finalRel == theirRel ? null : theirRel,
                        RenameTo = !other ? renameTo : finalRel == theirRel ? null : finalRel,
                        Version = game.Version,
                        Built = old == null ? null : old.Built,
                        Reviewed = old != null && old.Reviewed,
                        Auto = auto.IsChecked == true,
                        LeaveOut = leaveOut,
                        Wanted = bringBack
                    };
                    var keep = rows.Where(r => r.Item2.IsChecked == true).Select(r => newName != null && string.Equals(r.Item1.Rel, programRel, StringComparison.OrdinalIgnoreCase) ? finalRel : r.Item1.Rel).ToList();
                    var files = programRel == null ? download : PortableFiles.Renamed(download, programRel, finalRel);
                    if (!Work("Saving...", "Couldn't Save the Setup", progress => PortableFiles.Remember(setup, files, keep)))
                    {
                        if (newName != null)
                        {
                            PortableFiles.Rename(folder, finalRel, programRel);
                        }

                        if (restart)
                        {
                            StartApp(game, root, folder);
                        }

                        return;
                    }
                }

                SavePortable(game.Id, setup);
                if (newName != null)
                {
                    FollowRename(game, root, file, newName);
                }

                if (restart)
                {
                    StartApp(game, root, folder);
                }

                if (download != null && origin == FromHub)
                {
                    var latest = Load();
                    latest.Sources[game.Id] = "github:" + repo;
                    Save(latest);
                }

                Util.Log("Portable setup saved (" + Origin(setup) + "): " + game.Name + ", " + setup.Asset + " into " + setup.Folder + ", keeps " + setup.Keep.Count);
                done = true;
                window.DialogResult = true;
            };
            window.ShowDialog();
            if (done)
            {
                Toast.Show(api, game.Name + " is set up.");
            }

            return done;
        }

        // ------------------------------------------------------------ updating

        private class Prepared
        {
            public string Root;
            public PortableSetup Setup;
            public Release Release;
            public Found Found;
            public Dictionary<string, string> Download;
            public List<PortableFiles.Item> Plan;
        }

        /// <summary>Gets the newest release and works out what would change. Null when there is nothing newer.</summary>
        private Prepared Prepare(Game game, string root, PortableSetup setup, string temp, CancellationToken cancel, Action<string> say, Action<long, long> step)
        {
            var app = Apps(Load()).First(a => a.Id == game.Id);
            say("Looking for the newest version...");
            if (GitHubRepo(app.Source) != null)
            {
                AskHubAgain(GitHubRepo(app.Source));
            }

            var release = NewestRelease(app.Source, app.Name);
            var found = Compare(app, release);
            if (found == null)
            {
                return null;
            }

            var origin = Origin(setup);
            var place = origin == FromHub ? GitHubRepo(app.Source) : origin == FromPackage ? WingetId(app.Source) : origin == FromPaf ? PafPage(app.Source) : setup.Address;
            JToken rolling = null;
            var latest = origin == FromHub ? LatestHub(place, out rolling) : null;
            var assets = origin == FromHub ? UsableAssets(found.Rolling && rolling != null ? rolling : latest) : new List<JToken> { origin == FromPaf ? PafAsset(PafOffer(place)) : OneFile(setup.Asset) };
            var part = setup.Pick == null ? null : PartOf(app.Source);
            var kit = origin == FromHub ? KitOf(app.Source) : null;
            var same = part != null ? assets.Select(a => (string)a["name"]).Where(n => Regex.IsMatch(n, part.File, RegexOptions.IgnoreCase)).ToList()
                : kit != null ? assets.Select(a => (string)a["name"]).Where(n => Regex.IsMatch(n, kit.File, RegexOptions.IgnoreCase)).ToList()
                : PortableFiles.SameAsset(setup.Asset, assets.Select(a => (string)a["name"]));
            if (same.Count != 1)
            {
                throw new PortableFiles.LayoutException((same.Count == 0 ? "The new release has no file like " : "The new release has more than one file like ") + setup.Asset + ".");
            }

            var asset = assets.First(a => (string)a["name"] == same[0]);
            setup.Asset = same[0]; // names change over time; saved when the update is done
            say("Downloading...");
            var file = GetFile(origin, place, asset, release.Version, temp, cancel, step);
            if (setup.Pick != null)
            {
                say("Taking " + setup.Pick + " out of it...");
                file = TakeOut(file, setup.Pick, temp, cancel);
            }
            else if (kit != null)
            {
                file = AsKit(file);
            }

            if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) != (setup.SaveAs != null))
            {
                throw new PortableFiles.LayoutException("The download is another kind of file than before.");
            }

            say("Unpacking...");
            var folder = UnpackFor(game, file, temp, cancel);
            say("Comparing with your files...");
            var map = PortableFiles.Map(folder, setup);
            if (ChocoId(app.Source) != null)
            {
                TrustProgram(found, release, map);
            }
            else if (origin == FromPaf)
            {
                var made = PafFiles.Made(folder);
                found.Date = made ?? found.Date;
                found.DateGuessed &= !made.HasValue;
            }
            else if (PageAddress(app.Source) != null)
            {
                DateFromProgram(found, map, !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            }

            if (found.Rolling)
            {
                VersionFromProgram(found, release, map);
            }

            var plan = PortableFiles.Plan(setup, map, MainFile(game, setup.Folder));
            if (found.Rolling && plan.All(PortableFiles.Idle))
            {
                // this very build is already there; only remember that
                setup.Built = release.Built;
                setup.Version = found.NewVersion;
                SavePortable(game.Id, setup);
                WriteVersion(found);
                return null;
            }

            if (origin == FromPackage && plan.All(i => i.Act == PortableFiles.Act.Same || i.Act == PortableFiles.Act.LeaveOut || (i.Act == PortableFiles.Act.Keep && (!map.ContainsKey(i.Rel) || !PortableFiles.IsProgram(i.Rel)))))
            {
                // Winget checked that this is the new version, so the user has it already and only the entry was behind
                setup.Version = found.NewVersion;
                SavePortable(game.Id, setup);
                WriteVersion(found, "Already updated");
                Util.Log("Portable update: " + game.Name + " already had " + found.NewVersion + "; its version is corrected");
                return null;
            }

            if (origin != FromHub && plan.All(PortableFiles.Idle))
            {
                throw new PortableFiles.LayoutException("The download still has the version you already have, so the site may be behind. Try again in a few days.");
            }

            return new Prepared { Root = root, Setup = setup, Release = release, Found = found, Download = map, Plan = plan };
        }

        /// <summary>The app's own program as a path below "folder", or null when it isn't known or isn't in there.</summary>
        private string MainFile(Game game, string folder)
        {
            var program = ProgramOf(game);
            return program != null && folder != null && PortableFiles.Inside(program, folder)
                ? Path.GetFullPath(program).Substring(Path.GetFullPath(folder).TrimEnd('\\').Length + 1) : null;
        }

        /// <summary>Replaces the files, then writes the new version to the entry. The caller has made sure the app isn't running.</summary>
        private void Install(Game game, Prepared ready)
        {
            Directory.CreateDirectory(BackupFolder);
            foreach (var half in Directory.GetFiles(BackupFolder, "*.tmp"))
            {
                File.Delete(half); // from a backup that was cut off
            }

            var zip = Util.FreePath(BackupFolder, Util.SafeFileName(game.Name + " " + ready.Found.OldVersion) + " " +
                DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture), ".zip");
            var info = new PortableFiles.UndoInfo
            {
                Id = game.Id,
                Name = game.Name,
                OldVersion = game.Version,
                NewVersion = ready.Found.NewVersion,
                OldDate = game.ReleaseDate.HasValue ? game.ReleaseDate.Value.Serialize() : null
            };
            PortableFiles.Apply(ready.Setup, ready.Download, ready.Plan, info, zip);
            ready.Setup.Version = ready.Found.NewVersion;
            ready.Setup.Built = ready.Found.Rolling ? ready.Release.Built : null;
            SavePortable(game.Id, ready.Setup);
            TrimBackups(game.Id);
            var from = game.Version;
            OnUi(() =>
            {
                var entry = api.Database.Games.Get(game.Id);
                if (entry != null)
                {
                    entry.Version = ready.Found.NewVersion;
                    entry.ReleaseDate = new ReleaseDate(ready.Found.Date);
                    api.Database.Games.Update(entry);
                }
            });
            var state = Load();
            state.Pending.RemoveAll(p => p.Id == game.Id);
            Save(state);
            Util.Log("Portable update: " + game.Name + " " + from + " -> " + ready.Found.NewVersion + ", " + Count(ready.Plan, PortableFiles.Act.Replace) + " replaced, backup " + Path.GetFileName(zip));
            ActivityLog.Add(new ActivityLog.Entry
            {
                Kind = ActivityLog.Apps,
                Topic = "update",
                Game = game.Id,
                Name = game.Name,
                Did = "Updated",
                From = info.OldVersion,
                To = ready.Found.NewVersion,
                Undo = ActivityLog.UndoPortable,
                Key = Path.GetFileName(zip)
            });
        }

        private static int Count(List<PortableFiles.Item> plan, PortableFiles.Act act)
        {
            return plan.Count(i => i.Act == act);
        }

        // folders of emulators and the like, so their many files aren't a riddle; false = left behind, not needed
        private static readonly Dictionary<string, KeyValuePair<bool, string>> KnownFolders = new Dictionary<string, KeyValuePair<bool, string>>(StringComparer.OrdinalIgnoreCase)
        {
            { "dev_flash", new KeyValuePair<bool, string>(true, "PS3 system software. RPCS3 needs it") },
            { "dev_flash2", new KeyValuePair<bool, string>(true, "PS3 system settings") },
            { "dev_flash3", new KeyValuePair<bool, string>(true, "PS3 system settings") },
            { "dev_hdd0", new KeyValuePair<bool, string>(true, "Your PS3 saves, trophies and installed games") },
            { "rpcs3_old", new KeyValuePair<bool, string>(false, "The version before the last update inside RPCS3. Not needed") },
            { "ux0", new KeyValuePair<bool, string>(true, "Your PS Vita games, saves and trophies") },
            { "vs0", new KeyValuePair<bool, string>(true, "PS Vita system software. Vita3K needs it") },
            { "os0", new KeyValuePair<bool, string>(true, "PS Vita system software. Vita3K needs it") },
            { "sa0", new KeyValuePair<bool, string>(true, "PS Vita system fonts and dictionaries. Vita3K needs it") },
            { "pd0", new KeyValuePair<bool, string>(true, "PS Vita system software") },
            { "vd0", new KeyValuePair<bool, string>(true, "PS Vita system settings") },
            { "shaderlog", new KeyValuePair<bool, string>(false, "Shader logs for finding errors. Not needed") },
            { "memstick", new KeyValuePair<bool, string>(true, "Your PSP saves and settings") }
        };

        private static string TopFolder(string rel)
        {
            var slash = rel.IndexOf('\\');
            return slash < 0 ? string.Empty : rel.Substring(0, slash);
        }

        /// <summary>What the update would do, before it does it.</summary>
        private bool Preview(Game game, Prepared ready)
        {
            var plan = ready.Plan;
            var acts = new[] { PortableFiles.Act.Look, PortableFiles.Act.Replace, PortableFiles.Act.Add, PortableFiles.Act.Keep, PortableFiles.Act.Retire };
            var labels = new[] { "Needs a Look", "Replaced", "New Files", "Yours, Kept", "Removed" };
            var fresh = plan.Where(i => i.Act == PortableFiles.Act.Add || i.Act == PortableFiles.Act.LeaveOut).ToList(); // each can be added or left out
            var main = MainFile(game, ready.Setup.Folder);
            var yours = plan.Where(i => i.Act == PortableFiles.Act.Keep).ToDictionary(i => i, i => i.SaveNew); // each can still be given up

            if (!ready.Setup.Reviewed)
            {
                // what an old version left behind starts on Remove; it can be changed, and it is in the backup
                foreach (var item in yours.Keys.Where(i => !ready.Download.ContainsKey(i.Rel)))
                {
                    var newer = PortableFiles.NewerCopy(item.Rel, ready.Download.Keys);
                    KeyValuePair<bool, string> folder;
                    if (newer != null || (KnownFolders.TryGetValue(TopFolder(item.Rel), out folder) && !folder.Key))
                    {
                        item.Act = PortableFiles.Act.Retire;
                        item.Note = newer == null ? "Not needed" : "Left behind by an older version; the new one has " + newer;
                    }
                }
            }

            // one choice for some kept files: the new version's own copy, or away with them; both end up in the backup
            Action count = null;
            var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // folders whose files are shown
            Func<List<PortableFiles.Item>, ComboBox> decide = items =>
            {
                var choice = new ComboBox { Width = 160, VerticalAlignment = VerticalAlignment.Center };
                choice.Items.Add(new ComboBoxItem { Content = "Keep" });
                choice.Items.Add(new ComboBoxItem { Content = items.All(i => ready.Download.ContainsKey(i.Rel)) ? "Use the New One" : "Remove" });
                choice.SelectedIndex = items.All(i => i.Act == PortableFiles.Act.Keep) ? 0 : items.All(i => i.Act != PortableFiles.Act.Keep) ? 1 : -1;
                choice.SelectionChanged += delegate
                {
                    foreach (var item in items.Where(i => choice.SelectedIndex >= 0))
                    {
                        item.Act = choice.SelectedIndex == 0 ? PortableFiles.Act.Keep : ready.Download.ContainsKey(item.Rel) ? PortableFiles.Act.Replace : PortableFiles.Act.Retire;
                        item.SaveNew = item.Act == PortableFiles.Act.Keep && yours[item];
                    }

                    count();
                };
                DockPanel.SetDock(choice, Dock.Right);
                return choice;
            };

            // the same for new files: put them in the folder, or leave them out from now on
            Func<List<PortableFiles.Item>, FrameworkElement> choose = items =>
            {
                items = items.Where(i => PortableFiles.CanLeaveOut(ready.Setup, i.Rel, main)).ToList();
                if (items.Count == 0)
                {
                    var always = Ui.Muted("The app itself");
                    always.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(always, Dock.Right);
                    return always;
                }

                var choice = new ComboBox { Width = 160, VerticalAlignment = VerticalAlignment.Center };
                choice.Items.Add(new ComboBoxItem { Content = "Add" });
                choice.Items.Add(new ComboBoxItem { Content = "Leave Out" });
                choice.SelectedIndex = items.All(i => i.Act == PortableFiles.Act.Add) ? 0 : items.All(i => i.Act == PortableFiles.Act.LeaveOut) ? 1 : -1;
                choice.SelectionChanged += delegate
                {
                    foreach (var item in items.Where(i => choice.SelectedIndex >= 0))
                    {
                        item.Act = choice.SelectedIndex == 0 ? PortableFiles.Act.Add : PortableFiles.Act.LeaveOut;
                    }

                    count();
                };
                DockPanel.SetDock(choice, Dock.Right);
                return choice;
            };

            Func<int, int> listed = index => acts[index] == PortableFiles.Act.Keep ? yours.Count : acts[index] == PortableFiles.Act.Add ? fresh.Count : Count(plan, acts[index]);
            var stats = new ContentControl { Focusable = false };
            var buttons = new List<Button>();
            count = () =>
            {
                var saved = PortableFiles.Touched(ready.Setup, plan);
                var size = saved.Sum(r => new FileInfo(PortableFiles.Full(ready.Setup.Folder, r)).Length);
                var line = PageParts.Stats(
                PageParts.Stat(Count(plan, PortableFiles.Act.Replace).ToString("N0"), "Replaced", null),
                PageParts.Stat(Count(plan, PortableFiles.Act.Add).ToString("N0"), "Added", null),
                PageParts.Stat(Count(plan, PortableFiles.Act.LeaveOut).ToString("N0"), "Left Out", null),
                PageParts.Stat(Count(plan, PortableFiles.Act.Keep).ToString("N0"), "Yours, Kept", Ui.Good),
                PageParts.Stat(Count(plan, PortableFiles.Act.Retire).ToString("N0"), "Removed", null),
                PageParts.Stat(Count(plan, PortableFiles.Act.Look).ToString("N0"), "Needs a Look", Count(plan, PortableFiles.Act.Look) > 0 ? Ui.Warn : (Color?)null),
                PageParts.Stat(saved.Count.ToString("N0"), "Files in the Backup (" + Util.FormatSize(size) + ")", null));
                line.Margin = new Thickness(0);
                stats.Content = line;
                for (var i = 0; i < buttons.Count; i++)
                {
                    buttons[i].Content = labels[i] + "  " + (acts[i] == PortableFiles.Act.Add ? fresh.Count : Count(plan, acts[i])).ToString("N0");
                    buttons[i].IsEnabled = listed(i) > 0;
                }
            };
            count();

            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var list = Dlg.Rows(new ListBox());
            list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            list.SelectionChanged += delegate { list.SelectedIndex = -1; }; // a list to read, not to pick from
            Action<int> show = null;
            show = index =>
            {
                for (var i = 0; i < buttons.Count; i++)
                {
                    buttons[i].Tag = i == index ? Look.Selected : null;
                }

                list.Items.Clear();
                var isNew = acts[index] == PortableFiles.Act.Add;
                var some = isNew ? fresh.ToList() : plan.Where(i => acts[index] == PortableFiles.Act.Keep ? yours.ContainsKey(i) : i.Act == acts[index]).ToList();
                if (isNew || acts[index] == PortableFiles.Act.Keep)
                {
                    foreach (var group in some.GroupBy(i => TopFolder(i.Rel), StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0 && g.Count() > 1).ToList())
                    {
                        var folder = group.Key;
                        var inside = group.ToList();
                        var row = new DockPanel();
                        row.Children.Add(isNew ? choose(inside) : decide(inside));
                        var look = new Button { Content = open.Contains(folder) ? "Hide Files" : "Show Files", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                        look.Click += delegate
                        {
                            if (!open.Remove(folder))
                            {
                                open.Add(folder);
                            }

                            show(index);
                        };
                        DockPanel.SetDock(look, Dock.Right);
                        row.Children.Add(look);
                        KeyValuePair<bool, string> known;
                        var bytes = inside.Sum(f => new FileInfo(isNew ? ready.Download[f.Rel] : PortableFiles.Full(ready.Setup.Folder, f.Rel)).Length);
                        var words = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                        words.Children.Add(Ui.Text(folder + "\\"));
                        words.Children.Add(Ui.Muted(inside.Count.ToString("N0") + " files, " + Util.FormatSize(bytes) + (KnownFolders.TryGetValue(folder, out known) ? "  \u00B7  " + known.Value : string.Empty)));
                        row.Children.Add(words);
                        list.Items.Add(new ListBoxItem { Content = row, Focusable = false });
                        if (!open.Contains(folder))
                        {
                            some = some.Except(inside).ToList();
                        }
                    }
                }

                foreach (var each in some.Take(500))
                {
                    var item = each;
                    var line = new DockPanel();
                    if (item.Act == PortableFiles.Act.Look)
                    {
                        var choice = new ComboBox { Width = 250 };
                        choice.Items.Add(new ComboBoxItem { Content = "Keep Mine, Save New as .new" });
                        choice.Items.Add(new ComboBoxItem { Content = "Use the New One" });
                        choice.SelectedIndex = item.UseNew ? 1 : 0;
                        choice.SelectionChanged += delegate
                        {
                            item.UseNew = choice.SelectedIndex == 1;
                            item.SaveNew = !item.UseNew;
                        };
                        DockPanel.SetDock(choice, Dock.Right);
                        line.Children.Add(choice);
                    }

                    if (yours.ContainsKey(item))
                    {
                        line.Children.Add(decide(new List<PortableFiles.Item> { item }));
                    }
                    else if (isNew)
                    {
                        line.Children.Add(choose(new List<PortableFiles.Item> { item }));
                    }

                    var name = Ui.Text(item.Rel);
                    var why = Ui.Muted(item.Note);
                    var text = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                    text.Children.Add(name);
                    if (item.Act == PortableFiles.Act.Look || isNew || yours.ContainsKey(item) || item.Note == "Left out")
                    {
                        text.Children.Add(why);
                    }

                    line.Children.Add(text);
                    list.Items.Add(new ListBoxItem { Content = line, Focusable = false });
                }

                if (some.Count > 500)
                {
                    list.Items.Add(new ListBoxItem { Content = Ui.Muted("and " + (some.Count - 500).ToString("N0") + " more"), Focusable = false });
                }
            };
            for (var i = 0; i < acts.Length; i++)
            {
                var index = i;
                var chip = new Button { Content = labels[i] + "  " + listed(i).ToString("N0"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 6), IsEnabled = listed(i) > 0 };
                chip.Click += delegate { show(index); };
                buttons.Add(chip);
                chips.Children.Add(chip);
            }

            var first = Enumerable.Range(0, acts.Length).Where(i => listed(i) > 0).DefaultIfEmpty(-1).First();
            show(first < 0 ? 1 : first);

            var checks = new WrapPanel();
            Action<string, bool> check = (text, good) =>
            {
                var block = Ui.Text((good ? "\u2713  " : "!  ") + text);
                block.Margin = new Thickness(0, 0, 22, 0);
                block.Foreground = good ? block.Foreground : new SolidColorBrush(Ui.Warn);
                checks.Children.Add(block);
            };
            var running = RunningFrom(ready.Root).Count > 0;
            check(running ? game.Name + " is running; it will be closed and started again" : game.Name + " isn't running", !running);
            var wrappers = Wrappers(ready.Root, ready.Setup.Folder);
            if (wrappers.Count > 0)
            {
                check(Starters.All(wrappers) ? "Starter not touched" : "Wrapper not touched", true);
            }

            check("Can be undone", true);

            var body = new DockPanel();
            var topTile = Dlg.Tile(stats, new Thickness(16, 12, 16, 12));
            topTile.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(topTile, Dock.Top);
            var bottomTile = Dlg.Tile(checks, new Thickness(16, 10, 16, 10));
            bottomTile.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(bottomTile, Dock.Bottom);
            var files = new DockPanel();
            DockPanel.SetDock(chips, Dock.Top);
            files.Children.Add(chips);
            files.Children.Add(list);
            body.Children.Add(topTile);
            body.Children.Add(bottomTile);
            body.Children.Add(Dlg.Tile(files, new Thickness(12, 12, 12, 8)));

            var auto = Dlg.Switch(new CheckBox { IsChecked = ready.Setup.Auto || !ready.Setup.Reviewed, VerticalAlignment = VerticalAlignment.Center });
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(auto);
            var autoText = Ui.Text("Update Automatically From Now On");
            autoText.Margin = new Thickness(8, 0, 16, 0);
            autoText.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(autoText);

            var cancel = new Button { Content = "Cancel", IsCancel = true };
            var go = new Button { Content = "Update", Tag = Look.Primary };
            var window = Dlg.Shell(api, "Update " + game.Name, (game.Version ?? "?") + "  \u2192  " + ready.Found.NewVersion + "   \u00B7   released " +
                ready.Found.Date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture), body, left, cancel, go);
            if (Util.IsUrl(ready.Release.Page))
            {
                var notes = new Hyperlink(new Run("Release Notes")) { Foreground = Tk.AccentBrush };
                notes.Click += delegate { Process.Start(ready.Release.Page); };
                left.Children.Add(new TextBlock(notes) { VerticalAlignment = VerticalAlignment.Center });
            }

            window.Width = 860;
            window.Height = Math.Min(660, SystemParameters.WorkArea.Height * 0.95);
            WindowSize.Keep(window, "portable-update");
            go.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true)
            {
                return false;
            }

            foreach (var item in yours.Keys.Where(i => i.Act != PortableFiles.Act.Keep))
            {
                PortableFiles.Unkeep(ready.Setup, item.Rel);
            }

            ready.Setup.Reviewed = true;
            ready.Setup.Auto = auto.IsChecked == true;
            return true;
        }

        // ------------------------------------------------------------ undo

        private PortableFiles.UndoInfo LastBackup(Guid id)
        {
            if (!Directory.Exists(BackupFolder))
            {
                return null;
            }

            PortableFiles.UndoInfo last = null;
            foreach (var zip in Directory.GetFiles(BackupFolder, "*.zip"))
            {
                try
                {
                    var info = PortableFiles.ReadBackup(zip);
                    if (info != null && info.Id == id && (last == null || info.Made > last.Made))
                    {
                        last = info;
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Portable update: couldn't read the backup " + Path.GetFileName(zip) + ": " + ex.Message);
                }
            }

            return last;
        }

        private const int BackupsPerApp = 2;

        /// <summary>
        /// Keeps the newest two undo backups of an app, or of every app; older ones go to the Recycle Bin. A zip that can't
        /// be read is left alone.
        /// </summary>
        public void TrimBackups(Guid? only)
        {
            try
            {
                if (!Directory.Exists(BackupFolder))
                {
                    return;
                }

                var found = new List<KeyValuePair<string, PortableFiles.UndoInfo>>();
                foreach (var zip in Directory.GetFiles(BackupFolder, "*.zip"))
                {
                    try
                    {
                        var info = PortableFiles.ReadBackup(zip);
                        if (info != null && info.Id != Guid.Empty && (only == null || info.Id == only))
                        {
                            found.Add(new KeyValuePair<string, PortableFiles.UndoInfo>(zip, info));
                        }
                    }
                    catch (Exception ex)
                    {
                        Util.Log("Portable update: couldn't read the backup " + Path.GetFileName(zip) + ": " + ex.Message);
                    }
                }

                foreach (var zip in found.GroupBy(f => f.Value.Id).SelectMany(g => g.OrderByDescending(f => f.Value.Made).Skip(BackupsPerApp)).Select(f => f.Key))
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(zip, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    Util.Log("Portable update: older backup to the Recycle Bin: " + Path.GetFileName(zip));
                }
            }
            catch (Exception ex)
            {
                Util.Log("Portable update: couldn't trim the backups: " + ex.Message); // never stops an update
            }
        }

        public void UndoPortable(List<Game> games)
        {
            foreach (var game in games.Where(IsPortable).OrderBy(g => g.Name).ToList())
            {
                if (!TakePortable())
                {
                    return;
                }

                try
                {
                    UndoOne(game);
                }
                finally
                {
                    Interlocked.Exchange(ref portableBusy, 0);
                }
            }
        }

        private void UndoOne(Game game)
        {
            var info = LastBackup(game.Id);
            if (info == null)
            {
                Dlg.Say(api, "Nothing to Undo", "There is no backup of an update for " + game.Name + ".");
                return;
            }

            string problem;
            var root = PortableRoot(game, out problem);
            if (root == null || !PortableFiles.Inside(info.Folder, root) || !FolderFits(root, info.Folder))
            {
                Dlg.Say(api, "Can't Undo", problem ?? game.Name + "'s folder has moved since the update. The old files are in " + info.Zip + ".");
                return;
            }

            if (Dlg.Ask(api, "Undo " + game.Name + " " + info.NewVersion + "?", "Puts " + info.OldVersion + " back. Settings changed since the update stay, and automatic updates are switched off for it.",
                    "Cancel", "Undo Update") != 1)
            {
                return;
            }

            bool restart;
            if (!CloseApp(root, game.Name, out restart))
            {
                return;
            }

            var stayed = new List<string>();
            var ok = Work("Putting " + info.OldVersion + " back...", "The Undo Didn't Finish", progress =>
            {
                PortableSetup today;
                LoadPortable().TryGetValue(game.Id, out today);
                stayed = PortableFiles.Undo(info, today);
                var setup = info.Before;
                setup.Auto = false; // or the same update would come straight back
                SavePortable(game.Id, setup);
                OnUi(() =>
                {
                    var entry = api.Database.Games.Get(game.Id);
                    if (entry != null)
                    {
                        info.NewDate = entry.ReleaseDate.HasValue ? entry.ReleaseDate.Value.Date : DateTime.Today;
                        entry.Version = info.OldVersion;
                        entry.ReleaseDate = string.IsNullOrEmpty(info.OldDate) ? (ReleaseDate?)null : ReleaseDate.Deserialize(info.OldDate);
                        api.Database.Games.Update(entry);
                    }
                });
                File.Delete(info.Zip);

                // the update that was taken back is waiting again, as the next check would find too
                var state = Load();
                state.Pending.RemoveAll(p => p.Id == game.Id);
                state.Pending.Add(new Found { Id = game.Id, Name = game.Name, OldVersion = info.OldVersion, NewVersion = info.NewVersion, Date = info.NewDate, Sure = true });
                Save(state);
            });
            if (restart)
            {
                StartApp(game, root, info.Folder);
            }

            if (ok)
            {
                ActivityLog.MarkUndone(ActivityLog.UndoPortable, Path.GetFileName(info.Zip));
                Util.Log("Portable update undone: " + game.Name + " back to " + info.OldVersion + ", " + stayed.Count + " changed file(s) stayed");
                ages.RunIfOn();
                Toast.Show(api, game.Name + " is back to " + info.OldVersion + ".");
            }
        }

        // ------------------------------------------------------------ automatic updates, after the daily check

        /// <summary>
        /// Runs in the background. Anything unusual is left for the user, with a notice. Only: this one app, which has nothing
        /// to do right now and may be closed.
        /// </summary>
        private void AutoUpdatePortable(Guid? only = null)
        {
            using (ActivityLog.Auto())
            {
                AutoUpdatePortableCore(only);
            }
        }

        /// <summary>For Recent Activity: an automatic update that has to wait, or one that stopped.</summary>
        private static void NoteStopped(Game game, string text, bool waiting = false)
        {
            ActivityLog.Problem(ActivityLog.Apps, "update", game.Id, game.Name, text, waiting);
        }

        private void AutoUpdatePortableCore(Guid? only)
        {
            var setups = LoadPortable();
            var state = Load();
            var updated = new List<string>();
            var stopped = new List<string>();
            foreach (var found in state.Pending.ToList())
            {
                PortableSetup setup;
                string source, problem;
                var game = api.Database.Games.Get(found.Id);
                state.Sources.TryGetValue(found.Id, out source);
                if ((only.HasValue && found.Id != only.Value) || game == null || !IsPortable(game) || !setups.TryGetValue(found.Id, out setup) || !setup.Auto || !setup.Reviewed || !CanUpdate(setup, source))
                {
                    continue;
                }

                if (Interlocked.CompareExchange(ref portableBusy, 1, 0) != 0)
                {
                    Util.Log("Portable update (automatic): " + game.Name + " waits: another app is being set up or updated");
                    return; // tomorrow is fine, and always-running apps are tried again soon
                }

                string temp = null;
                string closed = null; // the folder of the app that was closed for this
                var before = stopped.Count;
                try
                {
                    var root = PortableRoot(game, out problem);
                    if (AlreadyThere(game))
                    {
                        continue;
                    }

                    if (!FollowFolder(game, root, setup))
                    {
                        stopped.Add(game.Name);
                        Util.Log("Portable update (automatic): " + game.Name + ": the folder isn't the one from Setup");
                        NoteStopped(game, "Update stopped: its files were moved. Set it up again");
                        continue;
                    }

                    if (!only.HasValue && RunningFrom(root).Count > 0)
                    {
                        Util.Log("Portable update (automatic): " + game.Name + (ClosesByItself(setup, game.Id) ? " is running; waiting until it isn't busy" : " is running; trying again tomorrow"));
                        NoteStopped(game, "Update waiting: the app is running", true);
                        continue;
                    }

                    temp = Util.NewTempDir();
                    var ready = Prepare(game, root, setup, temp, CancellationToken.None, text => { }, (done, size) => { });
                    if (ready == null)
                    {
                        continue;
                    }

                    if (!ready.Found.Sure || Count(ready.Plan, PortableFiles.Act.Look) > 0 || (!only.HasValue && RunningFrom(root).Count > 0))
                    {
                        stopped.Add(game.Name);
                        NoteStopped(game, "Update needs a look first");
                        continue;
                    }

                    if (RunningFrom(root).Count > 0)
                    {
                        var why = WhyBusy(root, 5); // the download took a while
                        if (why != null)
                        {
                            Util.Log("Portable update (automatic): " + game.Name + " waits: " + why);
                            NoteStopped(game, "Update waiting: the app is busy", true);
                            continue;
                        }

                        if (!CloseQuietly(root, game, setup, false))
                        {
                            stopped.Add(game.Name);
                            Util.Log("Portable update (automatic): " + game.Name + " didn't close, and forcing it was never allowed. Update it once from the Updates list");
                            NoteStopped(game, "Update stopped: the app didn't close. Update it once yourself");
                            continue;
                        }

                        closed = root;
                    }

                    Install(game, ready);
                    Util.Log("Portable update (automatic): " + game.Name + " is done");
                    updated.Add(game.Name + " " + found.OldVersion + " \u2192 " + ready.Found.NewVersion);
                }
                catch (Exception ex)
                {
                    stopped.Add(game.Name);
                    logger.Warn(ex, "Playnite Toolkit: automatic update of " + game.Name + " stopped");
                    Util.Log("Portable update (automatic): " + game.Name + " stopped: " + ex.Message);
                    NoteStopped(game, "Update failed: " + Explain(ex));
                }
                finally
                {
                    if (closed != null)
                    {
                        StartApp(game, closed, setup.Folder);
                    }

                    if (stopped.Count > before)
                    {
                        IdleFailed(game.Id); // not again every half hour
                    }

                    Util.DeleteDir(temp);
                    Interlocked.Exchange(ref portableBusy, 0);
                }
            }

            if (updated.Count > 0)
            {
                api.Notifications.Add(new NotificationMessage("toolkit-portable-updated", "Playnite Toolkit updated " + string.Join(", ", updated.ToArray()) +
                    ". To go back: Apps, More, Undo Last Update.", NotificationType.Info, () => OpenPortable()));
                OnUi(() => ages.RunIfOn());
            }

            if (stopped.Count > 0)
            {
                api.Notifications.Add(new NotificationMessage("toolkit-portable-stopped", "Playnite Toolkit: these updates need a look first: " +
                    string.Join(", ", stopped.ToArray()) + ". Nothing was changed.", NotificationType.Info, () => OpenPortable()));
            }
        }

        private void OpenPortable()
        {
            StartFilter = PortableFilter;
            if (OpenAppsPage != null)
            {
                OpenAppsPage();
            }
        }

        /// <summary>Opens the Apps page on whatever filter is set; set by the plugin.</summary>
        public Action OpenAppsPage;
    }
}
