using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PlayniteToolkit
{
    /// <summary>
    /// Remembers a resizable window's size exactly. WPF's Width/ActualWidth drift a few pixels between closing and
    /// opening again, so this reads and sets the real window size in screen pixels instead.
    /// Kept in window-sizes.txt in the Toolkit's data folder, one "name=width,height,left,top" line per window (and ",max" if maximized).
    /// </summary>
    internal static class WindowSize
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect32
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorDetails
        {
            public int Size;
            public Rect32 Whole;
            public Rect32 Work; // without the taskbar
            public uint Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorDetails details);

        [StructLayout(LayoutKind.Sequential)]
        private struct Point32
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point32 point, uint flags);

        private const uint NoSize = 0x0001;
        private const uint NoZOrder = 0x0004;
        private const uint NoActivate = 0x0010;

        private static string File()
        {
            return Util.LogFile == null ? null : Path.Combine(Path.GetDirectoryName(Util.LogFile), "window-sizes.txt");
        }

        private static Dictionary<string, string> Read()
        {
            var all = new Dictionary<string, string>();
            try
            {
                var file = File();
                if (file != null && System.IO.File.Exists(file))
                {
                    foreach (var line in System.IO.File.ReadAllLines(file))
                    {
                        var at = line.IndexOf('=');
                        if (at > 0)
                        {
                            all[line.Substring(0, at)] = line.Substring(at + 1);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // start fresh
            }

            return all;
        }

        /// <summary>The usable area of the screen the window is on, in the window's own units; the main screen's if unknown.</summary>
        public static Rect WorkArea(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var details = new MonitorDetails { Size = Marshal.SizeOf(typeof(MonitorDetails)) };
            var source = PresentationSource.FromVisual(window);
            if (handle == IntPtr.Zero || source == null || !GetMonitorInfo(MonitorFromWindow(handle, 2), ref details)) // 2 = nearest
            {
                return SystemParameters.WorkArea;
            }

            var scaleX = source.CompositionTarget.TransformToDevice.M11;
            var scaleY = source.CompositionTarget.TransformToDevice.M22;
            return new Rect(details.Work.Left / scaleX, details.Work.Top / scaleY,
                (details.Work.Right - details.Work.Left) / scaleX, (details.Work.Bottom - details.Work.Top) / scaleY);
        }

        /// <summary>Where the window is now, in screen pixels.</summary>
        public static Point Position(Window window)
        {
            Rect32 now;
            return GetWindowRect(new WindowInteropHelper(window).Handle, out now) ? new Point(now.Left, now.Top) : new Point();
        }

        public static void MoveTo(Window window, Point pixels)
        {
            SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, (int)pixels.X, (int)pixels.Y, 0, 0, NoSize | NoZOrder | NoActivate);
        }

        /// <summary>Puts the window in the middle of its screen, with the title bar never above the top.</summary>
        public static void Center(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var details = new MonitorDetails { Size = Marshal.SizeOf(typeof(MonitorDetails)) };
            Rect32 now;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out now) || !GetMonitorInfo(MonitorFromWindow(handle, 2), ref details))
            {
                return;
            }

            var work = details.Work;
            var x = work.Left + (work.Right - work.Left - (now.Right - now.Left)) / 2;
            var y = work.Top + (work.Bottom - work.Top - (now.Bottom - now.Top)) / 2;
            MoveTo(window, new Point(Math.Max(work.Left, x), Math.Max(work.Top, y)));
        }

        /// <summary>Moves a window that sticks out of its screen's usable area (behind the taskbar, for example) back inside it.</summary>
        public static void IntoView(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var details = new MonitorDetails { Size = Marshal.SizeOf(typeof(MonitorDetails)) };
            Rect32 now;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out now) || !GetMonitorInfo(MonitorFromWindow(handle, 2), ref details))
            {
                return;
            }

            var work = details.Work;
            var x = Math.Max(work.Left, Math.Min(now.Left, work.Right - (now.Right - now.Left)));
            var y = Math.Max(work.Top, Math.Min(now.Top, work.Bottom - (now.Bottom - now.Top)));
            if (x != now.Left || y != now.Top)
            {
                MoveTo(window, new Point(x, y));
            }
        }

        /// <summary>
        /// Call before the window is shown. Its current Width/Height are used until a size has been saved.
        /// It also opens where it was closed (or centered, when that was on another screen). A window closed while
        /// maximized opens maximized again, and goes back to its last normal size from there.
        /// </summary>
        public static void Keep(Window window, string name)
        {
            var wanted = new int[0]; // the size (and place) put back, checked again once the window is drawn
            window.Loaded += delegate
            {
                string saved;
                if (!Read().TryGetValue(name, out saved))
                {
                    return;
                }

                var parts = saved.Split(',');
                int w, h;
                if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out w) ||
                    !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out h))
                {
                    return;
                }

                try
                {
                    wanted = Fit(window, w, h);
                    int x, y;
                    if (parts.Length > 3 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) &&
                        int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) &&
                        MonitorFromPoint(new Point32 { X = x + w / 2, Y = y + h / 2 }, 0) == MonitorFromWindow(new WindowInteropHelper(window).Handle, 2)) // 0 = none if off every screen
                    {
                        wanted = new[] { wanted[0], wanted[1], x, y };
                    }

                    Resize(window, wanted);
                    if (parts[parts.Length - 1] == "max" && window.ResizeMode != ResizeMode.NoResize)
                    {
                        window.WindowState = WindowState.Maximized;
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't restore the size of " + name + ": " + ex.Message);
                }
            };

            window.ContentRendered += delegate
            {
                try
                {
                    var now = Pixels(window);
                    var note = now == null ? "unknown" : now[0] + " x " + now[1] + " at " + now[2] + ", " + now[3];
                    if (wanted.Length > 0 && now != null && window.WindowState == WindowState.Normal && (now[0] != wanted[0] || now[1] != wanted[1]))
                    {
                        Resize(window, wanted); // something changed it while the window was opening
                        note += ", put back to " + wanted[0] + " x " + wanted[1];
                    }

                    Util.Log("Window " + name + " opened: " + note + (window.WindowState == WindowState.Maximized ? " (maximized)" : string.Empty));
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't check the size of " + name + ": " + ex.Message);
                }
            };

            window.Closing += delegate
            {
                if (window.WindowState == WindowState.Minimized)
                {
                    return;
                }

                try
                {
                    var max = window.WindowState == WindowState.Maximized;
                    var size = Pixels(window);
                    if (max)
                    {
                        // the size it had before it was maximized
                        var before = window.RestoreBounds;
                        var scale = Scale(window);
                        size = before.IsEmpty ? size : new[]
                        {
                            (int)Math.Round(before.Width * scale.X), (int)Math.Round(before.Height * scale.Y),
                            (int)Math.Round(before.Left * scale.X), (int)Math.Round(before.Top * scale.Y)
                        };
                    }

                    var file = File();
                    if (size == null || file == null)
                    {
                        return;
                    }

                    var all = Read();
                    all[name] = string.Join(",", size.Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray()) + (max ? ",max" : string.Empty);
                    System.IO.File.WriteAllLines(file, all.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value).ToArray());
                    Util.Log("Window " + name + " closed: " + all[name]);
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't save the size of " + name + ": " + ex.Message);
                }
            };
        }

        /// <summary>The window's width, height, left and top in screen pixels, or null.</summary>
        private static int[] Pixels(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            Rect32 now;
            return handle == IntPtr.Zero || !GetWindowRect(handle, out now) ? null : new[] { now.Right - now.Left, now.Bottom - now.Top, now.Left, now.Top };
        }

        private static Point Scale(Window window)
        {
            var source = PresentationSource.FromVisual(window);
            return source == null || source.CompositionTarget == null
                ? new Point(1, 1)
                : new Point(source.CompositionTarget.TransformToDevice.M11, source.CompositionTarget.TransformToDevice.M22);
        }

        /// <summary>Never bigger than the screen the window is on.</summary>
        private static int[] Fit(Window window, int w, int h)
        {
            var details = new MonitorDetails { Size = Marshal.SizeOf(typeof(MonitorDetails)) };
            if (GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(window).Handle, 2), ref details)) // 2 = nearest
            {
                w = Math.Min(w, details.Work.Right - details.Work.Left);
                h = Math.Min(h, details.Work.Bottom - details.Work.Top);
            }

            return new[] { w, h };
        }

        /// <summary>Sets the size in screen pixels: at the place given after it, else around the same middle. Kept on the window's screen.</summary>
        private static void Resize(Window window, int[] size)
        {
            var handle = new WindowInteropHelper(window).Handle;
            Rect32 now;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out now))
            {
                return;
            }

            var x = size.Length > 2 ? size[2] : now.Left + (now.Right - now.Left - size[0]) / 2;
            var y = size.Length > 2 ? size[3] : now.Top + (now.Bottom - now.Top - size[1]) / 2;
            var details = new MonitorDetails { Size = Marshal.SizeOf(typeof(MonitorDetails)) };
            if (GetMonitorInfo(MonitorFromWindow(handle, 2), ref details))
            {
                x = Math.Max(details.Work.Left, Math.Min(details.Work.Right - size[0], x));
                y = Math.Max(details.Work.Top, Math.Min(details.Work.Bottom - size[1], y));
            }

            SetWindowPos(handle, IntPtr.Zero, x, y, size[0], size[1], NoZOrder | NoActivate);
        }
    }
}
