using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Automatic updates of apps that are always running: once such an app has nothing to do, it is closed, updated and
    /// started again. Only for apps where the user turned that on. Nothing is asked here.
    /// </summary>
    internal partial class AppUpdates
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Box
        {
            public int Left, Top, Right, Bottom;
        }

        private delegate bool WindowSeen(IntPtr window, IntPtr data);

        [DllImport("kernel32.dll")]
        private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowSeen seen, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Box box);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder text, int size);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        private static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint how);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

        private const long QuietBytes = 256 * 1024;                           // in the whole minute; an upload is far above it
        private static readonly TimeSpan QuietWork = TimeSpan.FromSeconds(3); // processor time in that minute

        private int waitingForIdle;
        private readonly Dictionary<Guid, DateTime> idleFailed = new Dictionary<Guid, DateTime>(); // tried today without success
        private readonly Dictionary<Guid, string> idleSaid = new Dictionary<Guid, string>();       // so the log doesn't repeat itself

        /// <summary>True when the app is updated by itself even though it is always running.</summary>
        private bool ClosesByItself(PortableSetup setup, Guid id)
        {
            DateTime day;
            lock (idleFailed)
            {
                return setup.Auto && setup.Reviewed && setup.CloseIdle && !(idleFailed.TryGetValue(id, out day) && day == DateTime.Today);
            }
        }

        private void IdleFailed(Guid id)
        {
            lock (idleFailed)
            {
                idleFailed[id] = DateTime.Today;
            }
        }

        /// <summary>
        /// The window of these processes the user can see or switch to, as "title (class)", or null. Tray apps keep windows
        /// that count as visible for Windows but aren't: see-through, off the screen, or hidden by the desktop.
        /// </summary>
        private static string OpenWindow(ICollection<int> processes)
        {
            string found = null;
            var front = GetForegroundWindow();
            var screen = new Box
            {
                Left = GetSystemMetrics(76), Top = GetSystemMetrics(77),
                Right = GetSystemMetrics(76) + GetSystemMetrics(78), Bottom = GetSystemMetrics(77) + GetSystemMetrics(79)
            }; // all screens together
            EnumWindows((window, data) =>
            {
                int owner;
                Box box;
                int hidden;
                byte alpha;
                uint key, how;
                GetWindowThreadProcessId(window, out owner);
                if (!processes.Contains(owner) || !IsWindowVisible(window))
                {
                    return true;
                }

                var text = new StringBuilder(200);
                GetWindowText(window, text, text.Capacity);
                var kind = new StringBuilder(200);
                GetClassName(window, kind, kind.Capacity);
                var style = GetWindowLong(window, -20);
                var small = IsIconic(window);
                var seen = small || (GetWindowRect(window, out box) && box.Right - box.Left > 1 && box.Bottom - box.Top > 1 &&
                    box.Right > screen.Left && box.Left < screen.Right && box.Bottom > screen.Top && box.Top < screen.Bottom);
                seen &= DwmGetWindowAttribute(window, 14, out hidden, 4) != 0 || hidden == 0;
                seen &= (style & 0x80000) == 0 || !GetLayeredWindowAttributes(window, out key, out alpha, out how) || (how & 2) == 0 || alpha > 0;
                // a tool window or one without a title isn't in the taskbar; it only counts while it is being used
                if (seen && (window == front || (text.Length > 0 && (style & 0x80) == 0)))
                {
                    found = "\"" + text + "\" (" + kind + ")";
                }

                return found == null;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>What each process has read, written, sent and worked so far. Null when Windows doesn't tell.</summary>
        private static Dictionary<int, long[]> Activity(IEnumerable<int> processes)
        {
            var all = new Dictionary<int, long[]>();
            foreach (var id in processes)
            {
                var numbers = AskProcess(id, handle =>
                {
                    IoCounters io;
                    System.Runtime.InteropServices.ComTypes.FILETIME created, ended, kernel, user;
                    return !GetProcessIoCounters(handle, out io) || !GetProcessTimes(handle, out created, out ended, out kernel, out user) ? null
                        : new[] { (long)(io.ReadBytes + io.WriteBytes + io.OtherBytes), Ticks(kernel) + Ticks(user) };
                });
                if (numbers == null)
                {
                    return null;
                }

                all[id] = numbers;
            }

            return all;
        }

        private static long Ticks(System.Runtime.InteropServices.ComTypes.FILETIME time)
        {
            return ((long)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;
        }

        private static List<int> IdsFrom(string root)
        {
            var ids = new List<int>();
            foreach (var process in RunningFrom(root))
            {
                using (process)
                {
                    ids.Add(process.Id);
                }
            }

            ids.Sort();
            return ids;
        }

        /// <summary>Watches a running app for some seconds. Null = it has nothing to do, otherwise what it is doing.</summary>
        private static string WhyBusy(string root, int seconds)
        {
            var before = IdsFrom(root);
            var start = Activity(before);
            if (start == null)
            {
                return "Windows doesn't say what it is doing";
            }

            for (var i = 0; i <= seconds; i++)
            {
                var window = OpenWindow(before);
                if (window != null)
                {
                    return "it has a window open: " + window;
                }

                // what ShareX and others record with; it can be in another folder, so any one counts
                var recording = Process.GetProcessesByName("ffmpeg");
                foreach (var process in recording)
                {
                    process.Dispose();
                }

                if (recording.Length > 0)
                {
                    return "something is being recorded or converted";
                }

                if (i < seconds)
                {
                    Thread.Sleep(1000);
                }
            }

            var now = IdsFrom(root);
            if (now.Count == 0)
            {
                return null; // closed meanwhile
            }

            var end = now.SequenceEqual(before) ? Activity(now) : null;
            if (end == null)
            {
                return "it is starting or stopping something";
            }

            // a shorter look allows less
            var part = Math.Max(seconds, 1) / 60.0;
            return end.Sum(e => e.Value[0] - start[e.Key][0]) > QuietBytes * Math.Max(part, 0.25) ? "it is using the disk or the network"
                : end.Sum(e => e.Value[1] - start[e.Key][1]) > QuietWork.Ticks * Math.Max(part, 0.25) ? "it is working" : null;
        }

        /// <summary>At the start, and every five minutes while one waits: updates always-running apps that wait and have nothing to do now.</summary>
        public void UpdateIdleApps()
        {
            if (!AutoTasks.IsOn(AutoTasks.AppUpdates) || busy != 0 || Interlocked.CompareExchange(ref waitingForIdle, 1, 0) != 0)
            {
                return; // the daily check calls this again when it is done
            }

            Task.Factory.StartNew(() =>
            {
                try
                {
                    // as long as one waits, it is looked at every five minutes
                    while (IdlePass() && AutoTasks.IsOn(AutoTasks.AppUpdates))
                    {
                        Thread.Sleep(TimeSpan.FromMinutes(5));
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Playnite Toolkit: updating the always-running apps failed");
                }
                finally
                {
                    Interlocked.Exchange(ref waitingForIdle, 0);
                }
            }, TaskCreationOptions.LongRunning);
        }

        private bool IsWaiting(Guid id)
        {
            PortableSetup setup;
            return Load().Pending.Any(p => p.Id == id) && LoadPortable().TryGetValue(id, out setup) && ClosesByItself(setup, id);
        }

        /// <summary>Looks at every waiting app once. True when one still waits.</summary>
        private bool IdlePass()
        {
            var waits = false;
            foreach (var found in Load().Pending.ToList())
            {
                PortableSetup setup;
                string problem;
                var game = api.Database.Games.Get(found.Id);
                if (game == null || !IsPortable(game) || !LoadPortable().TryGetValue(found.Id, out setup) || !ClosesByItself(setup, found.Id) || Apps(Load()).Any(a => a.Id == found.Id && a.Ignored))
                {
                    continue;
                }

                var root = PortableRoot(game, out problem);
                if (root == null)
                {
                    continue;
                }

                // one update at a time: first let the user finish what is open
                for (var i = 0; portableBusy != 0 && i < 60; i++)
                {
                    Thread.Sleep(5000);
                }

                var why = IdsFrom(root).Count == 0 ? null : WhyBusy(root, 60);
                if (why == null)
                {
                    idleSaid.Remove(found.Id);
                    Util.Log("Portable update (automatic): " + game.Name + " isn't busy; updating it now");
                    AutoUpdatePortable(found.Id);
                    waits |= IsWaiting(found.Id);
                    continue;
                }

                waits = true;
                string said;
                if (!idleSaid.TryGetValue(found.Id, out said) || said != why)
                {
                    idleSaid[found.Id] = why;
                    Util.Log("Portable update (automatic): " + game.Name + " waits: " + why);
                    using (ActivityLog.Auto())
                    {
                        NoteStopped(game, "Update waiting: the app is busy", true);
                    }
                }
            }

            return waits;
        }
    }
}
