using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PlayniteToolkit
{
    /// <summary>The file work of installing ROMs from the NAS: copying, checking and where a file goes. No Playnite here, so it can be tested on its own.</summary>
    internal static class RomFiles
    {
        /// <summary>The ending a half-copied file has until it is complete.</summary>
        public const string Part = ".copying";

        // these only list other files, so copying one alone would give a game that can't start
        private static readonly string[] Lists = { ".cue", ".gdi", ".m3u", ".m3u8", ".ccd", ".mds", ".toc" };

        /// <summary>True when the game is this one file.</summary>
        public static bool IsSingle(string file)
        {
            return !string.IsNullOrEmpty(file) && !Lists.Contains(Path.GetExtension(file).ToLowerInvariant());
        }

        public static string Trimmed(string folder)
        {
            folder = (folder ?? string.Empty).Trim();
            var root = folder.Length == 0 ? null : Path.GetPathRoot(folder);
            return root != null && folder.Length <= root.Length ? folder : folder.TrimEnd('\\', '/');
        }

        /// <summary>True when the file is in the folder or anywhere below it.</summary>
        public static bool Under(string folder, string file)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(file))
            {
                return false;
            }

            var start = Trimmed(folder);
            start = start.EndsWith(Path.DirectorySeparatorChar.ToString()) ? start : start + Path.DirectorySeparatorChar;
            return file.StartsWith(start, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The same place below the other folder, or null when the file isn't below the first one.</summary>
        public static string Mirror(string fromFolder, string toFolder, string file)
        {
            if (string.IsNullOrEmpty(toFolder) || !Under(fromFolder, file))
            {
                return null;
            }

            return Path.Combine(Trimmed(toFolder), file.Substring(Trimmed(fromFolder).Length).TrimStart('\\', '/'));
        }

        public static bool Same(string a, string b)
        {
            return string.Equals(Trimmed(a), Trimmed(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Copies under a temporary name and gives the file its real name only when all of it is there.
        /// Cancelling or an error leaves nothing behind. Never overwrites.
        /// </summary>
        public static void Copy(string from, string to, CancellationToken cancel, Action<long, long> progress)
        {
            if (File.Exists(to))
            {
                throw new IOException("There is already a file with this name: " + to);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(to));
            var part = to + Part;
            var done = false;
            try
            {
                long total;
                using (var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan))
                using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    total = source.Length;
                    var buffer = new byte[1 << 20];
                    long copied = 0;
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        target.Write(buffer, 0, read);
                        copied += read;
                        if (progress != null)
                        {
                            progress(copied, total);
                        }
                    }
                }

                cancel.ThrowIfCancellationRequested();
                if (new FileInfo(part).Length != total)
                {
                    throw new IOException("The copy isn't complete.");
                }

                File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(from));
                File.Move(part, to);
                done = true;
            }
            finally
            {
                if (!done)
                {
                    try
                    {
                        File.Delete(part);
                    }
                    catch (Exception)
                    {
                        // the next try writes over it
                    }
                }
            }
        }

        /// <summary>Why the local file must stay, or null when the NAS has the same file and it can go.</summary>
        public static string KeepBecause(string local, string nas)
        {
            if (Same(local, nas))
            {
                return "it is the NAS copy itself";
            }

            if (!File.Exists(nas))
            {
                return "its NAS copy wasn't found";
            }

            return new FileInfo(local).Length == new FileInfo(nas).Length ? null : "its NAS copy has another size";
        }

        /// <summary>Every file below the folder with its size. Folders that can't be read are skipped.</summary>
        public static Dictionary<string, long> Sizes(string folder, CancellationToken cancel)
        {
            var all = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var wait = new Stack<DirectoryInfo>();
            wait.Push(new DirectoryInfo(folder));
            while (wait.Count > 0 && !cancel.IsCancellationRequested)
            {
                var here = wait.Pop();
                try
                {
                    foreach (var item in here.EnumerateFileSystemInfos())
                    {
                        var file = item as FileInfo;
                        if (file != null)
                        {
                            all[file.FullName] = file.Length;
                        }
                        else if ((item.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            wait.Push((DirectoryInfo)item);
                        }
                    }
                }
                catch (Exception)
                {
                    // not readable
                }
            }

            return all;
        }
    }
}
