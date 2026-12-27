using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace PlayniteToolkit
{
    internal static class Util
    {
        // ------------------------------------------------------------ the Toolkit's own short log

        private static readonly object logLock = new object();
        private const int LogKeep = 400; // lines kept; the oldest go first

        /// <summary>The Toolkit's own log file (set by the plugin): toolkit.log in its data folder.</summary>
        public static string LogFile;

        /// <summary>Adds a dated line to toolkit.log, which keeps only the last few hundred lines.</summary>
        public static void Log(string text)
        {
            if (LogFile == null)
            {
                return;
            }

            try
            {
                lock (logLock)
                {
                    var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "  " +
                               (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
                    File.AppendAllText(LogFile, line + Environment.NewLine, new UTF8Encoding(false));
                    var info = new FileInfo(LogFile);
                    if (info.Length > 120 * 1024)
                    {
                        // past the size limit: keep the newest lines only
                        var lines = File.ReadAllLines(LogFile, Encoding.UTF8);
                        File.WriteAllLines(LogFile, lines.Skip(Math.Max(0, lines.Length - LogKeep)), new UTF8Encoding(false));
                    }
                }
            }
            catch (Exception)
            {
                // the log must never be the thing that breaks
            }
        }

        /// <summary>Removes download folders left in Windows' temp folder by an earlier session that ended suddenly.</summary>
        public static void SweepTemp()
        {
            try
            {
                foreach (var dir in Directory.GetDirectories(Path.GetTempPath(), "PlayniteGameTransfer_*"))
                {
                    if (Directory.GetLastWriteTime(dir) < DateTime.Now.AddDays(-1))
                    {
                        DeleteDir(dir);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// Writes a file so that a crash or power cut leaves either the old text or the new one, never half of it: the new
        /// text is complete on the disk before it takes the old file's place.
        /// </summary>
        public static void WriteText(string path, string text)
        {
            var encoding = new UTF8Encoding(false);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, text, encoding);
                return;
            }

            var half = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                using (var stream = new FileStream(half, FileMode.CreateNew, FileAccess.Write))
                {
                    var bytes = encoding.GetBytes(text);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                for (var tries = 1; ; tries++)
                {
                    try
                    {
                        File.Replace(half, path, null);
                        return;
                    }
                    catch (IOException)
                    {
                        if (tries >= 5)
                        {
                            break; // a drive that can't swap files, or something keeps the file open
                        }

                        System.Threading.Thread.Sleep(40);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        break;
                    }
                }

                File.WriteAllText(path, text, encoding); // as before 8.6; says so itself when even that fails
            }
            finally
            {
                try
                {
                    File.Delete(half);
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>Reads a text file; one that is just being swapped or saved gets a moment.</summary>
        public static string ReadText(string path)
        {
            for (var tries = 1; ; tries++)
            {
                try
                {
                    return File.ReadAllText(path, Encoding.UTF8);
                }
                catch (IOException)
                {
                    if (tries >= 4 || !File.Exists(path))
                    {
                        throw;
                    }

                    System.Threading.Thread.Sleep(40);
                }
            }
        }

        private static readonly HashSet<string> damaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Told once per file that couldn't be read; set by the plugin.</summary>
        public static Action<string> OnDamaged;

        /// <summary>
        /// One of the Toolkit's own files can't be read: keeps it as .bad, because the next save would replace it, and tells
        /// the user where the backups are.
        /// </summary>
        public static void Damaged(string path, Exception why)
        {
            lock (damaged)
            {
                if (!damaged.Add(path))
                {
                    return;
                }
            }

            Log("Couldn't read " + Path.GetFileName(path) + ": " + why.Message);
            try
            {
                File.Copy(path, path + ".bad", true);
            }
            catch (Exception ex)
            {
                Log("Couldn't keep a copy of it: " + ex.Message);
            }

            var tell = OnDamaged;
            if (tell != null)
            {
                tell(Path.GetFileName(path));
            }
        }

        public static string NewTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "PlayniteGameTransfer_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static void DeleteDir(string dir)
        {
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
            catch
            {
            }
        }

        public static string SafeFileName(string name)
        {
            name = name ?? string.Empty;
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }

            name = name.Trim();
            return name.Length == 0 ? "Game" : name;
        }

        /// <summary>A free file name like "Name.ext", "Name (2).ext", ...</summary>
        public static string FreePath(string folder, string baseName, string ext)
        {
            var target = Path.Combine(folder, baseName + ext);
            var n = 2;
            while (File.Exists(target))
            {
                target = Path.Combine(folder, baseName + " (" + n + ")" + ext);
                n++;
            }

            return target;
        }

        public static bool IsUrl(string s)
        {
            return !string.IsNullOrEmpty(s) && Regex.IsMatch(s, "^https?://", RegexOptions.IgnoreCase);
        }

        /// <summary>Reads a list of names that PowerShell may have written as an array, a single string, or null.</summary>
        public static List<string> Names(JToken t)
        {
            var list = new List<string>();
            if (t == null || t.Type == JTokenType.Null)
            {
                return list;
            }

            if (t.Type == JTokenType.Array)
            {
                foreach (var x in t)
                {
                    if (x != null && x.Type != JTokenType.Null)
                    {
                        list.Add(x.ToString());
                    }
                }
            }
            else
            {
                list.Add(t.ToString());
            }

            return list;
        }

        /// <summary>An array, or a single object PowerShell wrote without the array around it.</summary>
        public static List<JToken> Items(JToken t)
        {
            var list = new List<JToken>();
            if (t == null || t.Type == JTokenType.Null)
            {
                return list;
            }

            if (t.Type == JTokenType.Array)
            {
                list.AddRange(t);
            }
            else
            {
                list.Add(t);
            }

            return list;
        }

        public static string Str(JToken t, string key)
        {
            if (t == null || t.Type != JTokenType.Object)
            {
                return null;
            }

            var v = t[key];
            return v == null || v.Type == JTokenType.Null ? null : v.ToString();
        }

        public static bool Bool(JToken t, string key)
        {
            if (t == null || t.Type != JTokenType.Object)
            {
                return false;
            }

            var v = t[key];
            if (v == null || v.Type == JTokenType.Null)
            {
                return false;
            }

            if (v.Type == JTokenType.Boolean)
            {
                return v.Value<bool>();
            }

            bool b;
            return bool.TryParse(v.ToString(), out b) && b;
        }

        public static string YamlValue(string text, string key)
        {
            var m = Regex.Match(text ?? string.Empty, @"(?m)^\s*" + Regex.Escape(key) + @"\s*:\s*(.*?)\s*$");
            return m.Success ? m.Groups[1].Value.Trim('"', '\'') : null;
        }

        public static string JsonStringValue(string path, string key)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var m = Regex.Match(ReadText(path), "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        public static string FormatSize(double bytes)
        {
            if (bytes >= 1024.0 * 1024 * 1024)
            {
                return (bytes / (1024.0 * 1024 * 1024)).ToString("N1") + " GB";
            }

            if (bytes >= 1024.0 * 1024)
            {
                return (bytes / (1024.0 * 1024)).ToString("N1") + " MB";
            }

            return Math.Max(1, bytes / 1024).ToString("N0") + " KB";
        }

        public static long FolderSize(string path)
        {
            long sum = 0;
            try
            {
                foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        sum += new FileInfo(f).Length;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            return sum;
        }

        /// <summary>Same idea as Playnite's own safe folder names for script add-ons' data folders.</summary>
        public static string SafePathName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c.ToString(), string.Empty);
            }

            return name;
        }

        // ------------------------------------------------------------ dialogs

        /// <summary>Shows a dialog whose content is given as XAML; returns the content if OK was clicked, else null.</summary>
        public static FrameworkElement ShowXamlDialog(IPlayniteAPI api, string title, string xaml, Action<FrameworkElement> setup, bool toolkitLook = false)
        {
            var content = (FrameworkElement)XamlReader.Parse(Tk.Fill(xaml));
            if (toolkitLook)
            {
                Dlg.Dress(content); // tick boxes, choice buttons and drop-downs in the Toolkit's look
            }

            var opts = new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false };
            var window = api.Dialogs.CreateWindow(opts);
            Look.Apply(window);
            window.Title = title;
            window.Content = content;
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.ResizeMode = ResizeMode.NoResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var ok = content.FindName("btnOk") as Button;
            if (ok != null)
            {
                ok.Tag = Look.Primary;
                ok.Click += delegate { window.DialogResult = true; };
            }

            if (setup != null)
            {
                setup(content);
            }

            return window.ShowDialog() == true ? content : null;
        }

        private static readonly System.Text.RegularExpressions.Regex RemakeTag = new System.Text.RegularExpressions.Regex(
            @"\s*\((remake|remaster(ed)?)\)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// The name to look a game up by: a trailing "(Remake)" is dropped, and "(Remaster)" becomes
        /// "Remastered" (the way stores write it), so the original isn't mistaken for the remaster.
        /// </summary>
        public static string LookupName(string name)
        {
            var match = RemakeTag.Match(name ?? string.Empty);
            if (!match.Success || match.Index == 0)
            {
                return name ?? string.Empty;
            }

            var rest = name.Substring(0, match.Index).TrimEnd();
            return match.Groups[1].Value.StartsWith("remaster", StringComparison.OrdinalIgnoreCase) ? rest + " Remastered" : rest;
        }

        public static bool IsChecked(FrameworkElement root, string name)
        {
            var t = root.FindName(name) as System.Windows.Controls.Primitives.ToggleButton;
            return t != null && t.IsChecked == true;
        }
    }
}
