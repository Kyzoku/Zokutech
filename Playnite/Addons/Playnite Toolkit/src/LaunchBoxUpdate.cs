using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>Downloads LaunchBox's database (Metadata.zip) and turns it into the file the LaunchBox image source reads, now or once a month.</summary>
    internal class LaunchBoxUpdate
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private const string Address = "https://gamesdb.launchbox-app.com/Metadata.zip";
        private const string Title = "Playnite Toolkit - LaunchBox Database";

        private class State
        {
            public bool Auto { get; set; }
            public DateTime? Last { get; set; }
            public DateTime? LastTry { get; set; }
            public int Games { get; set; }
            public int Images { get; set; }
        }

        private readonly IPlayniteAPI api;
        private readonly string folder;
        private readonly string stateFile;
        private int busy;

        public LaunchBoxUpdate(IPlayniteAPI api, string dataPath)
        {
            this.api = api;
            folder = dataPath;
            stateFile = Path.Combine(dataPath, "launchbox-update.json");
        }

        private string DbPath
        {
            get { return Path.Combine(folder, LaunchBox.FileName); }
        }

        private State Load()
        {
            try
            {
                return File.Exists(stateFile) ? JsonConvert.DeserializeObject<State>(Util.ReadText(stateFile)) ?? new State() : new State();
            }
            catch (Exception)
            {
                return new State();
            }
        }

        private void Save(State state)
        {
            Util.WriteText(stateFile, JsonConvert.SerializeObject(state, Formatting.Indented));
        }

        private void Download(string path, Action<string, double> report, CancellationToken cancel)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(Address);
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) PlayniteToolkit";
            request.Timeout = 60000;
            request.ReadWriteTimeout = 60000;
            using (var response = request.GetResponse())
            using (var input = response.GetResponseStream())
            using (var output = File.Create(path))
            {
                var total = response.ContentLength;
                var buffer = new byte[81920];
                long done = 0;
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, count);
                    done += count;
                    report("Downloading... " + (done / 1048576) + " MB", total > 0 ? 15.0 * done / total : 0);
                }
            }
        }

        /// <summary>Downloads, reads and swaps in the new database. The old one stays if anything fails.</summary>
        private int[] Update(Action<string, double> report, CancellationToken cancel)
        {
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, "launchbox-temp");
            try
            {
                if (Directory.Exists(temp))
                {
                    Directory.Delete(temp, true);
                }

                Directory.CreateDirectory(temp);
                var zipPath = Path.Combine(temp, "Metadata.zip");
                var fresh = Path.Combine(temp, "new.sqlite");
                report("Downloading...", 0);
                Download(zipPath, report, cancel);
                int[] counts;
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    ZipArchiveEntry entry = null;
                    foreach (var one in zip.Entries)
                    {
                        if (string.Equals(one.Name, "Metadata.xml", StringComparison.OrdinalIgnoreCase))
                        {
                            entry = one;
                        }
                    }

                    if (entry == null)
                    {
                        throw new Exception("The download has no Metadata.xml inside.");
                    }

                    using (var xml = entry.Open())
                    {
                        counts = LaunchBoxImport.Build(xml, entry.Length, fresh, report, cancel);
                    }
                }

                report("Saving...", 99);
                if (File.Exists(DbPath))
                {
                    File.Delete(DbPath);
                }

                File.Move(fresh, DbPath);
                var state = Load();
                state.Last = DateTime.Now;
                state.Games = counts[0];
                state.Images = counts[1];
                Save(state);
                ActivityLog.Add(ActivityLog.Images, "launchbox", null, "LaunchBox Database", "Updated, " + counts[0].ToString("N0") + " games");
                return counts;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(temp))
                    {
                        Directory.Delete(temp, true);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>True when the monthly update is switched on.</summary>
        public bool IsAuto
        {
            get { return Load().Auto; }
        }

        public void SetAuto(bool on)
        {
            var state = Load();
            state.Auto = on;
            Save(state);
        }

        /// <summary>When the database was last downloaded.</summary>
        public DateTime? LastUpdate()
        {
            return Load().Last;
        }

        /// <summary>At start-up: if monthly updates are on and the database is a month old (or missing), updates it in the background.</summary>
        public void RunIfDue()
        {
            var state = Load();
            if (!state.Auto)
            {
                return;
            }

            var old = !File.Exists(DbPath) || !state.Last.HasValue || (DateTime.Now - state.Last.Value).TotalDays >= 30;
            var tried = state.LastTry.HasValue && (DateTime.Now - state.LastTry.Value).TotalHours < 24; // after a failure, not at every start
            if (!old || tried || Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                return;
            }

            state.LastTry = DateTime.Now;
            Save(state);
            Task.Run(() =>
            {
                try
                {
                    int[] counts;
                    using (ActivityLog.Auto())
                    {
                        counts = Update((text, percent) => { }, CancellationToken.None);
                    }

                    api.Notifications.Add(new NotificationMessage("toolkit-launchbox",
                        "Playnite Toolkit: the LaunchBox database was updated (" + counts[0].ToString("N0") + " games).", NotificationType.Info));
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: the monthly LaunchBox database update failed");
                    using (ActivityLog.Auto())
                    {
                        ActivityLog.Problem(ActivityLog.Images, "launchbox", null, "LaunchBox Database", "Update failed: " + ex.Message);
                    }

                    api.Notifications.Add(new NotificationMessage("toolkit-launchbox",
                        "Playnite Toolkit: the LaunchBox database couldn't be updated (" + ex.Message + "). It will try again tomorrow.", NotificationType.Error));
                }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                }
            });
        }

        public void UpdateNow()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                Dlg.Say(api, "Already Updating", "The LaunchBox database is already being updated.");
                return;
            }

            int[] counts = null;
            string problem = null;
            var cancelled = false;
            try
            {
                api.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.ProgressMaxValue = 100;
                    try
                    {
                        counts = Update((text, percent) =>
                        {
                            progress.Text = text;
                            progress.CurrentProgressValue = percent;
                        }, progress.CancelToken);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Playnite Toolkit: LaunchBox database update failed");
                        problem = ex.Message;
                    }
                }, new GlobalProgressOptions("Updating the LaunchBox database...", true) { IsIndeterminate = false });
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }

            if (cancelled)
            {
                Toast.Show(api, "Cancelled. The database you had is unchanged.");
            }
            else if (problem != null)
            {
                Dlg.Say(api, "Couldn't Update the Database", "The one you had is unchanged.\n\n" + problem);
            }
            else if (counts != null)
            {
                Toast.Show(api, "Updated: " + counts[0].ToString("N0") + " games and " + counts[1].ToString("N0") + " pictures.");
            }
        }

        private string Describe(State state)
        {
            var mine = File.Exists(DbPath);
            var used = LaunchBox.Find(folder, api.Paths.ExtensionsDataPath);
            var text = used == null
                ? "No LaunchBox database found yet."
                : "In use: " + (mine ? "the Toolkit's own copy" : "an older copy found on this PC") + ", from " + File.GetLastWriteTime(used).ToString("d MMM yyyy") + ".";
            if (mine && state.Games > 0)
            {
                text += "\nToolkit copy: " + state.Games.ToString("N0") + " games, " + state.Images.ToString("N0") + " pictures.";
            }

            return text;
        }

        public void Setup()
        {
            var state = Load();
            var auto = state.Auto;
            var now = false;
            var info = new StackPanel();
            info.Children.Add(Ui.Bold("Database"));
            var text = Ui.Muted(Describe(state));
            text.Margin = new Thickness(0, 8, 0, 0);
            info.Children.Add(text);
            var row = Ui.SettingRow("Update Monthly", "The download is about 190 MB and takes a few minutes.",
                new UIElement[] { Ui.Switch(auto, on => auto = on) });
            var body = new StackPanel();
            body.Children.Add(Dlg.Tile(info, new Thickness(14, 12, 14, 12)));
            var second = Dlg.Tile(row, new Thickness(14, 12, 14, 12));
            second.Margin = new Thickness(0, 14, 0, 0);
            body.Children.Add(second);

            var update = new Button { Content = "Update Now", Padding = new Thickness(16, 6, 16, 6) };
            var ok = new Button { Content = "Save", IsDefault = true, Tag = Look.Primary };
            var window = Dlg.Shell(api, Title, "Extra pictures from LaunchBox's public games database (gamesdb.launchbox-app.com).", body, update,
                ok, new Button { Content = "Cancel", IsCancel = true });
            window.Width = 480;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            ok.Click += delegate { window.DialogResult = true; };
            update.Click += delegate
            {
                now = true;
                window.DialogResult = true;
            };
            if (window.ShowDialog() != true)
            {
                return;
            }

            var saved = Load();
            saved.Auto = auto;
            Save(saved);
            if (now)
            {
                UpdateNow();
            }
        }
    }
}
