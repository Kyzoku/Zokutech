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
    /// Kept in window-sizes.txt in the Toolkit's data folder, one "name=width,height" line per window.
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

        /// <summary>Call before the window is shown. Its current Width/Height are used until a size has been saved.</summary>
        public static void Keep(Window window, string name)
        {
            window.Loaded += delegate
            {
                string saved;
                if (!Read().TryGetValue(name, out saved))
                {
                    return;
                }

                var parts = saved.Split(',');
                int w, h;
                if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out w) ||
                    !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out h))
                {
                    return;
                }

                try
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    Rect32 now;
                    if (handle == IntPtr.Zero || !GetWindowRect(handle, out now))
                    {
                        return;
                    }

                    // never bigger than the screen area the window is on
                    var source = PresentationSource.FromVisual(window);
                    var scaleX = source == null ? 1.0 : source.CompositionTarget.TransformToDevice.M11;
                    var scaleY = source == null ? 1.0 : source.CompositionTarget.TransformToDevice.M22;
                    w = Math.Min(w, (int)(SystemParameters.WorkArea.Width * scaleX));
                    h = Math.Min(h, (int)(SystemParameters.WorkArea.Height * scaleY));
                    var oldW = now.Right - now.Left;
                    var oldH = now.Bottom - now.Top;
                    if (w == oldW && h == oldH)
                    {
                        return;
                    }

                    // keep it centred where WPF placed it
                    var x = now.Left + (oldW - w) / 2;
                    var y = Math.Max((int)(SystemParameters.WorkArea.Top * scaleY), now.Top + (oldH - h) / 2);
                    SetWindowPos(handle, IntPtr.Zero, x, y, w, h, NoZOrder | NoActivate);
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't restore the size of " + name + ": " + ex.Message);
                }
            };

            window.Closing += delegate
            {
                if (window.WindowState != WindowState.Normal)
                {
                    return;
                }

                try
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    Rect32 now;
                    if (handle == IntPtr.Zero || !GetWindowRect(handle, out now))
                    {
                        return;
                    }

                    var all = Read();
                    all[name] = (now.Right - now.Left).ToString(CultureInfo.InvariantCulture) + "," + (now.Bottom - now.Top).ToString(CultureInfo.InvariantCulture);
                    var file = File();
                    if (file != null)
                    {
                        System.IO.File.WriteAllLines(file, all.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value).ToArray());
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't save the size of " + name + ": " + ex.Message);
                }
            };
        }
    }
}
