using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace PlayniteToolkit
{
    /// <summary>What the Toolkit knows about one portable app.</summary>
    internal class PortableSetup
    {
        public string From;          // null or "github", "winget", "web": where the files come from
        public string Address;       // web only: the link, with the version as a placeholder
        public string Asset;         // the release file picked in Setup, as it was called then
        public string Folder;        // where the app's files go (never holds the wrapper)
        public string Strip = "";    // the folder inside the download that matches Folder
        public string SaveAs;        // a single .exe download is saved under this name
        public string RenameFrom;    // the program's name in the download, when the user's copy has another name
        public string RenameTo;      // the name it gets in Folder
        public string Pick;          // only this program is taken out of the download (chdman.exe out of MAME)
        public List<string> Keep = new List<string>(); // the user's files; a folder ends with "\"
        public List<string> LeaveOut = new List<string>(); // files of the download that aren't wanted; a folder ends with "\"
        public List<string[]> Renames = new List<string[]>(); // each time the program got another name here: old, new
        public List<string> Wanted = new List<string>();   // missing here, but added at the next update all the same
        public Dictionary<string, string> Files = NewMap();   // the app's own files as last installed
        [JsonIgnore]
        public Dictionary<string, string> Shipped = NewMap(); // what the last download held
        public string Version;
        public bool CloseIdle;       // may be closed for an automatic update when it has nothing to do
        public DateTime? Built;      // the project numbers nothing: when the build in the folder was put on GitHub
        public bool Reviewed;        // one update was looked at, so automatic ones are allowed
        public bool Auto;
        public bool ForceClose;      // it has no window to close politely, and the user agreed to force it

        // Shipped is nearly always the same as Files, so only what differs is saved
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        private Dictionary<string, string> ShippedOther
        {
            get
            {
                string same;
                return Shipped.Where(s => !Files.TryGetValue(s.Key, out same) || same != s.Value).ToDictionary(s => s.Key, s => s.Value);
            }
            set { other = value; }
        }

        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        private List<string> NotShipped
        {
            get { return Files.Keys.Where(f => !Shipped.ContainsKey(f)).ToList(); }
            set { missing = value; }
        }

        [JsonProperty("Shipped")]
        private Dictionary<string, string> ShippedAll // how it was saved before 8.7
        {
            set { Shipped = new Dictionary<string, string>(value ?? NewMap(), StringComparer.OrdinalIgnoreCase); }
        }

        [JsonIgnore]
        private Dictionary<string, string> other;
        [JsonIgnore]
        private List<string> missing;

        [OnDeserialized]
        private void Rebuild(StreamingContext context)
        {
            if (missing == null)
            {
                return; // an older file, which has all of Shipped
            }

            Shipped = new Dictionary<string, string>(Files ?? NewMap(), StringComparer.OrdinalIgnoreCase);
            missing.ForEach(m => Shipped.Remove(m));
            foreach (var pair in other ?? NewMap())
            {
                Shipped[pair.Key] = pair.Value;
            }

            other = null;
            missing = null;
        }

        public static Dictionary<string, string> NewMap()
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public PortableSetup Copy()
        {
            var copy = JsonConvert.DeserializeObject<PortableSetup>(JsonConvert.SerializeObject(this));
            copy.Tidy();
            return copy;
        }

        /// <summary>A copy to change freely that shares the two file lists: those are only ever replaced as a whole, never edited.</summary>
        public PortableSetup Light()
        {
            var copy = (PortableSetup)MemberwiseClone();
            copy.Keep = new List<string>(Keep);
            copy.LeaveOut = new List<string>(LeaveOut);
            copy.Wanted = new List<string>(Wanted);
            copy.Renames = new List<string[]>(Renames);
            return copy;
        }

        /// <summary>After reading from JSON: names compare without upper and lower case, as Windows does.</summary>
        public void Tidy()
        {
            Files = new Dictionary<string, string>(Files ?? NewMap(), StringComparer.OrdinalIgnoreCase);
            Shipped = new Dictionary<string, string>(Shipped ?? NewMap(), StringComparer.OrdinalIgnoreCase);
            Keep = Keep ?? new List<string>();
            LeaveOut = LeaveOut ?? new List<string>();
            Wanted = Wanted ?? new List<string>();
            Renames = Renames ?? new List<string[]>();
            Strip = Strip ?? string.Empty;
        }
    }

    /// <summary>
    /// The file work behind portable app updates: comparing, planning, replacing with a backup, and undoing.
    /// It has no windows and never looks outside the one folder it is given.
    /// Relative paths always use "\".
    /// </summary>
    internal static class PortableFiles
    {
        private const string InfoName = "portable-undo.json";

        public enum Act
        {
            Same,
            Add,
            Replace,
            Keep,
            Retire,
            Look,
            LeaveOut
        }

        public class Item
        {
            public string Rel;
            public Act Act;
            public string Note;
            public bool UseNew;  // Look only: take the new file instead of keeping the user's
            public bool SaveNew; // the new default is saved beside it as ".new"
        }

        public class Learned
        {
            public string Rel;   // a folder ends with "\"
            public int Count = 1;
            public long Size;
            public DateTime Changed;
            public string Why;
            public bool Ticked;
        }

        public class UndoInfo
        {
            [JsonIgnore]
            public DateTime NewDate; // only while undoing: the date of the version that is taken back
            public Guid Id;
            public string Name;
            public string OldVersion;
            public string NewVersion;
            public string OldDate;
            public DateTime Made;
            public string Folder;
            public Dictionary<string, string> Written = PortableSetup.NewMap(); // what was put there, with its hash
            public List<string> Saved = new List<string>();                      // what the zip holds
            public PortableSetup Before;

            [JsonIgnore]
            public string Zip;
        }

        /// <summary>The download doesn't fit the setup, so nothing was changed.</summary>
        public class LayoutException : Exception
        {
            public LayoutException(string message) : base(message)
            {
            }
        }

        // ------------------------------------------------------------ small helpers

        private static string Native(string rel)
        {
            return rel.Replace('\\', Path.DirectorySeparatorChar);
        }

        /// <summary>The full path of a relative one. Anything that would leave the folder is refused.</summary>
        public static string Full(string folder, string rel)
        {
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(root, Native(rel)));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The file name \"" + rel + "\" points outside the app's folder.");
            }

            return full;
        }

        public static bool Inside(string path, string folder)
        {
            var sep = Path.DirectorySeparatorChar;
            var root = Path.GetFullPath(folder).TrimEnd(sep) + sep;
            return (Path.GetFullPath(path).TrimEnd(sep) + sep).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Every file below a folder. Linked folders are not followed.</summary>
        public static List<string> List(string folder)
        {
            var found = new List<string>();
            var waiting = new Stack<string>();
            waiting.Push(string.Empty);
            while (waiting.Count > 0)
            {
                var rel = waiting.Pop();
                var info = new DirectoryInfo(rel.Length == 0 ? folder : Path.Combine(folder, Native(rel)));
                foreach (var file in info.GetFiles())
                {
                    found.Add(rel + file.Name);
                }

                foreach (var dir in info.GetDirectories())
                {
                    if ((dir.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        waiting.Push(rel + dir.Name + "\\");
                    }
                }
            }

            return found;
        }

        public static string Hash(string file)
        {
            using (var sha = SHA1.Create())
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
            }
        }

        public static bool SameContent(string a, string b)
        {
            return new FileInfo(a).Length == new FileInfo(b).Length && Hash(a) == Hash(b);
        }

        /// <summary>A part of the program itself, which only the app's makers change.</summary>
        public static bool IsProgram(string rel)
        {
            var name = rel.ToLowerInvariant();
            var types = new[] { ".exe", ".dll", ".pyd", ".sys", ".ocx", ".node", ".jar", ".pdb", ".deps.json", ".runtimeconfig.json", ".exe.config", ".dll.config", ".manifest" };
            return types.Any(t => name.EndsWith(t, StringComparison.Ordinal));
        }

        private static bool LooksLikeSettings(string rel)
        {
            var types = new[] { ".ini", ".json", ".xml", ".cfg", ".conf", ".config", ".db", ".sqlite", ".reg", ".log", ".yaml", ".yml", ".toml", ".dat", ".bak", ".settings" };
            return !IsProgram(rel) && types.Contains(Path.GetExtension(Native(rel)).ToLowerInvariant());
        }

        public static bool IsKept(IEnumerable<string> keep, string rel)
        {
            return keep.Any(k => k.EndsWith("\\", StringComparison.Ordinal)
                ? rel.StartsWith(k, StringComparison.OrdinalIgnoreCase)
                : string.Equals(k, rel, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The newer copy of a library that an old version left behind (avcodec-60.dll when the download has avcodec-63.dll), or null.</summary>
        public static string NewerCopy(string rel, IEnumerable<string> download)
        {
            if (!rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var pattern = Pattern(rel);
            return pattern == rel ? null : download.FirstOrDefault(d => string.Equals(Pattern(d), pattern, StringComparison.OrdinalIgnoreCase) && !string.Equals(d, rel, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>True for a file that may be left out. The app's own program never is; when it isn't known (main is null), no .exe is.</summary>
        public static bool CanLeaveOut(PortableSetup setup, string rel, string main)
        {
            return !new[] { main, setup.SaveAs, setup.RenameTo }.Contains(rel, StringComparer.OrdinalIgnoreCase) && (main != null || !IsExe(rel));
        }

        /// <summary>
        /// Files of the download the user must have deleted: they came with the app and are gone. Exact: the download is the version
        /// in the folder, so whatever is missing was deleted. A missing library comes back, since the app may need it, and so does
        /// everything when the app's programs are gone too.
        /// </summary>
        public static List<string> Deleted(PortableSetup setup, IEnumerable<string> download, bool exact, string main)
        {
            var all = download.ToList();
            var programs = all.Where(IsExe).ToList();
            if (programs.Count > 0 && !programs.Any(p => File.Exists(Full(setup.Folder, p))))
            {
                return new List<string>();
            }

            return all.Where(r => !File.Exists(Full(setup.Folder, r)) && CanLeaveOut(setup, r, main) && (IsExe(r) || !IsProgram(r)) &&
                !IsKept(setup.Wanted, r) && !IsKept(setup.LeaveOut, r) &&
                (exact || setup.Files.ContainsKey(r) || (setup.Shipped.ContainsKey(r) && r.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)))).ToList();
        }

        /// <summary>Takes one file off the list of left out ones. A folder there becomes its other files.</summary>
        public static void Unleave(PortableSetup setup, string rel, IEnumerable<string> download)
        {
            var folders = setup.LeaveOut.Where(k => k.EndsWith("\\", StringComparison.Ordinal) && rel.StartsWith(k, StringComparison.OrdinalIgnoreCase)).ToList();
            if (folders.Count > 0)
            {
                setup.LeaveOut.AddRange(download.Where(f => IsKept(folders, f) && !setup.LeaveOut.Contains(f)).ToList());
            }

            setup.LeaveOut.RemoveAll(k => folders.Contains(k) || string.Equals(k, rel, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>True when an update has nothing to do for the file.</summary>
        public static bool Idle(Item item)
        {
            return item.Act == Act.Same || item.Act == Act.Keep || item.Act == Act.LeaveOut;
        }

        /// <summary>Takes one file off the list of kept ones. A kept folder becomes its other files.</summary>
        public static void Unkeep(PortableSetup setup, string rel)
        {
            var folders = setup.Keep.Where(k => k.EndsWith("\\", StringComparison.Ordinal) && rel.StartsWith(k, StringComparison.OrdinalIgnoreCase)).ToList();
            if (folders.Count > 0)
            {
                setup.Keep.AddRange(List(setup.Folder).Where(f => folders.Any(k => f.StartsWith(k, StringComparison.OrdinalIgnoreCase)) && !setup.Keep.Contains(f)).ToList());
            }

            setup.Keep.RemoveAll(k => folders.Contains(k) || string.Equals(k, rel, StringComparison.OrdinalIgnoreCase));
        }

        // ------------------------------------------------------------ the download

        /// <summary>Unpacks a .zip. An entry that would land outside the folder stops it.</summary>
        public static void Unzip(string zip, string folder, Func<bool> cancelled)
        {
            using (var archive = ZipFile.OpenRead(zip))
            {
                foreach (var entry in archive.Entries)
                {
                    if (cancelled())
                    {
                        throw new OperationCanceledException();
                    }

                    var rel = entry.FullName.Replace('/', '\\');
                    if (rel.EndsWith("\\", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var target = Full(folder, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
        }

        private static List<string> Folders(IEnumerable<string> files, int deepest)
        {
            var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { string.Empty };
            foreach (var file in files)
            {
                var at = -1;
                for (var depth = 0; depth < deepest; depth++)
                {
                    at = file.IndexOf('\\', at + 1);
                    if (at < 0)
                    {
                        break;
                    }

                    all.Add(file.Substring(0, at + 1));
                }
            }

            return all.ToList();
        }

        /// <summary>True when the app's root folder holds a wrapper: a program there, and the real one in Data.</summary>
        public static bool HasWrapper(string root)
        {
            var data = Path.Combine(root, "Data");
            if (!Directory.Exists(data))
            {
                return false;
            }

            var programs = Directory.GetFiles(root, "*.exe");
            return programs.Length > 0 && (List(data).Any(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) || programs.Any(Starters.Is));
        }

        /// <summary>
        /// Finds which folder of the app matches which folder of the download, by counting equal file names.
        /// With a wrapper in the root, the root itself is never an answer. Returns the number of matching files.
        /// </summary>
        public static int Match(string root, string fixedFolder, List<string> download, out string folder, out string strip)
        {
            var wrapper = HasWrapper(root);
            var disk = List(root);
            var names = new HashSet<string>(disk, StringComparer.OrdinalIgnoreCase);
            var sep = Path.DirectorySeparatorChar;
            var places = fixedFolder == null
                ? Folders(disk, 3).Where(p => p.Length > 0 || !wrapper).ToList()
                : new List<string> { fixedFolder.TrimEnd(sep).Length <= root.TrimEnd(sep).Length ? string.Empty
                    : fixedFolder.TrimEnd(sep).Substring(root.TrimEnd(sep).Length + 1).Replace(sep, '\\') + "\\" };
            var best = 0;
            var place = fixedFolder != null ? places[0] : wrapper ? "Data\\" : string.Empty;
            var tops = download.Select(f => f.IndexOf('\\') < 0 ? string.Empty : f.Substring(0, f.IndexOf('\\') + 1)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            strip = tops.Count == 1 ? tops[0] : string.Empty;
            foreach (var part in Folders(download, 3).OrderBy(p => p.Length))
            {
                var below = download.Where(f => f.StartsWith(part, StringComparison.OrdinalIgnoreCase)).Select(f => f.Substring(part.Length)).ToList();
                if (below.Count <= best)
                {
                    continue;
                }

                foreach (var candidate in places.OrderBy(p => p.Count(c => c == '\\')))
                {
                    var hits = below.Count(f => names.Contains(candidate + f));
                    if (hits > best)
                    {
                        best = hits;
                        place = candidate;
                        strip = part;
                    }
                }
            }

            folder = place.Length == 0 ? root : Path.Combine(root, Native(place)).TrimEnd(sep);
            return best;
        }

        private static string Pattern(string text)
        {
            // a commit in the name changes with every release too (rpcs3-v0.0.44-20691-ee50b804_win64_msvc.7z)
            text = System.Text.RegularExpressions.Regex.Replace(text ?? string.Empty, @"(?<=[-_.])(?=[0-9a-f]*\d)(?=[0-9a-f]*[a-f])[0-9a-f]{7,40}(?=[-_.])", "#");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"(?<![A-Za-z\d])\d+(?:[._\-]\d+)*|(?<=\b[vV])\d+(?:[._\-]\d+)*", "#");
            return System.Text.RegularExpressions.Regex.Replace(text, @"#(?:[-_.]#)+", "#");
        }

        private static string Bits(string name)
        {
            return string.Join(",", System.Text.RegularExpressions.Regex.Matches(name.ToLowerInvariant(), @"x64|x86|win32|win64|arm64|amd64|aarch64|(?<=[-_ ])(?:32|64)(?=bit|[-_. ])")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToArray());
        }

        /// <summary>The release files that are the same one as last time, apart from the version number.</summary>
        public static List<string> SameAsset(string chosen, IEnumerable<string> names)
        {
            var all = names.ToList();
            var same = all.Where(n => string.Equals(Pattern(n), Pattern(chosen), StringComparison.OrdinalIgnoreCase)).ToList();
            var bits = same.Where(n => Bits(n) == Bits(chosen)).ToList();
            if (same.Count == 0 && Bits(chosen).Length == 0 && Environment.Is64BitOperatingSystem)
            {
                // the name only gained "x64": ShareX-19.0.2-portable.zip became ShareX-22.4.0-portable-x64.zip
                return all.Where(n => Regex64.IsMatch(n) && string.Equals(Pattern(Regex64.Replace(n, string.Empty)), Pattern(chosen), StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return same.Count > 1 ? bits : same;
        }

        private static readonly System.Text.RegularExpressions.Regex Regex64 = new System.Text.RegularExpressions.Regex(@"[-_. ](?:win(?:dows)?[-_]?)?(?:x64|x86_64|amd64|win64|64-?bit)(?=[-_. ])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// The download's files by where they go in the app's folder. A versioned folder name in the download
        /// ("App-1.2\") may change with each release; any other change of layout stops the update.
        /// </summary>
        public static Dictionary<string, string> Map(string downloadFolder, PortableSetup setup)
        {
            var files = List(downloadFolder);
            var map = PortableSetup.NewMap();
            if (setup.SaveAs != null)
            {
                if (files.Count != 1)
                {
                    throw new LayoutException("The download used to be a single program and now holds several files.");
                }

                map[setup.SaveAs] = Path.Combine(downloadFolder, Native(files[0]));
                return map;
            }

            var strip = setup.Strip;
            if (strip.Length > 0 && !files.Any(f => f.StartsWith(strip, StringComparison.OrdinalIgnoreCase)))
            {
                var like = Folders(files, 3).Where(p => p.Length > 0 && string.Equals(Pattern(p), Pattern(strip), StringComparison.OrdinalIgnoreCase)).ToList();
                if (like.Count != 1)
                {
                    throw new LayoutException("The download no longer has the folder \"" + strip.TrimEnd('\\') + "\".");
                }

                strip = like[0];
            }

            foreach (var file in files.Where(f => f.StartsWith(strip, StringComparison.OrdinalIgnoreCase)))
            {
                map[file.Substring(strip.Length)] = Path.Combine(downloadFolder, Native(file));
            }

            if (setup.RenameFrom != null && setup.RenameTo != null)
            {
                var from = setup.RenameFrom;
                if (!map.ContainsKey(from))
                {
                    var like = map.Keys.Where(k => k.IndexOf('\\') < 0 && string.Equals(Pattern(k), Pattern(from), StringComparison.OrdinalIgnoreCase)).ToList();
                    if (like.Count != 1)
                    {
                        throw new LayoutException("The download no longer has the program \"" + from + "\", which is saved as " + setup.RenameTo + ".");
                    }

                    from = like[0];
                }

                // only capitals may differ, and then it is the same file
                if (map.ContainsKey(setup.RenameTo) && !string.Equals(from, setup.RenameTo, StringComparison.OrdinalIgnoreCase))
                {
                    throw new LayoutException("The download now has both \"" + from + "\" and \"" + setup.RenameTo + "\".");
                }

                var program = map[from];
                map.Remove(from);
                map[setup.RenameTo] = program;
            }

            return map;
        }

        /// <summary>A file's name as it is written in its folder, capitals included.</summary>
        public static string RealName(string file)
        {
            var folder = Path.GetDirectoryName(file);
            var name = Path.GetFileName(file);
            return !Directory.Exists(folder) ? name
                : Directory.GetFiles(folder).Select(Path.GetFileName).FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)) ?? name;
        }

        /// <summary>Gives one file in the folder another name. Never replaces another file.</summary>
        public static void Rename(string folder, string from, string to)
        {
            if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && File.Exists(Full(folder, to)))
            {
                throw new IOException("There is already a \"" + to + "\" in the folder.");
            }

            File.Move(Full(folder, from), Full(folder, to));
        }

        /// <summary>The same list with one file under its new name.</summary>
        public static Dictionary<string, string> Renamed(Dictionary<string, string> files, string from, string to)
        {
            var result = PortableSetup.NewMap();
            foreach (var pair in files)
            {
                result[string.Equals(pair.Key, from, StringComparison.OrdinalIgnoreCase) ? to : pair.Key] = pair.Value;
            }

            return result;
        }

        /// <summary>
        /// Undo for a backup made before the program got its name of today: takes the old name back for as long as it lasts.
        /// Info.Before then describes the old version under today's name. Now: the setup before the undo.
        /// </summary>
        public static List<string> Undo(UndoInfo info, PortableSetup now)
        {
            var since = now == null ? new List<string[]>() : now.Renames.Skip(info.Before.Renames.Count).ToList();
            var moved = new List<string[]>();
            foreach (var one in Enumerable.Reverse(since))
            {
                if (File.Exists(Full(info.Folder, one[1])))
                {
                    Rename(info.Folder, one[1], one[0]);
                    moved.Add(one);
                }
            }

            try
            {
                return Undo(info);
            }
            finally
            {
                foreach (var one in Enumerable.Reverse(moved))
                {
                    if (File.Exists(Full(info.Folder, one[0])))
                    {
                        Rename(info.Folder, one[0], one[1]);
                    }
                }

                var before = info.Before;
                foreach (var one in since)
                {
                    before.Files = Renamed(before.Files, one[0], one[1]);
                    before.Shipped = Renamed(before.Shipped, one[0], one[1]);
                    before.Keep = before.Keep.Select(k => string.Equals(k, one[0], StringComparison.OrdinalIgnoreCase) ? one[1] : k).ToList();
                    before.Renames.Add(one);
                }

                if (since.Count > 0)
                {
                    before.RenameFrom = now.RenameFrom;
                    before.RenameTo = now.RenameTo;
                    before.SaveAs = now.SaveAs;
                }
            }
        }

        /// <summary>
        /// Finds a program that only has another name in the download: one .exe there that the folder doesn't have, and one
        /// here that the download doesn't have. Mine: the program the entry starts, which decides when there are several.
        /// </summary>
        public static bool OtherName(string folder, Dictionary<string, string> download, string mine, out string from, out string to)
        {
            from = to = null;
            if (!Directory.Exists(folder))
            {
                return false;
            }

            var here = Directory.GetFiles(folder).Select(Path.GetFileName).Where(IsExe).ToList();
            var fresh = download.Keys.Where(k => k.IndexOf('\\') < 0 && IsExe(k) && !here.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
            var left = here.Where(h => !download.ContainsKey(h)).ToList();
            if (fresh.Count != 1 || left.Count == 0)
            {
                return false;
            }

            from = fresh[0];
            to = left.FirstOrDefault(l => string.Equals(l, mine, StringComparison.OrdinalIgnoreCase)) ?? (left.Count == 1 ? left[0] : null);
            return to != null;
        }

        /// <summary>
        /// Points a setup at the place the user moved the app's files to: Data when there is a wrapper or starter in front
        /// of it, else the app's main folder. Only when nearly all of them are there; a program that got another name on
        /// the way is recognized by its content. False, and nothing changed, when that isn't clear.
        /// </summary>
        public static bool FollowMove(PortableSetup setup, string root)
        {
            var place = HasWrapper(root) ? Path.Combine(root, "Data") : root;
            if (!Directory.Exists(place) || string.Equals(Path.GetFullPath(place), Path.GetFullPath(setup.Folder), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var own = setup.Files.Keys.Where(setup.Shipped.ContainsKey).ToList();
            var gone = own.Where(k => !File.Exists(Full(place, k))).ToList();
            var programs = gone.Where(IsExe).ToList();
            string from = null, to = null;
            if (programs.Count == 1 && programs[0].IndexOf('\\') < 0)
            {
                from = programs[0];
                to = Directory.GetFiles(place).Where(f => IsExe(f) && !setup.Files.ContainsKey(Path.GetFileName(f)) && Hash(f) == setup.Files[from]).Select(Path.GetFileName).FirstOrDefault();
                if (to == null)
                {
                    return false;
                }

                gone.Remove(from);
            }

            if (!own.Any(IsExe) || programs.Count > 1 || gone.Count * 10 > own.Count)
            {
                return false;
            }

            if (to != null)
            {
                setup.Files = Renamed(setup.Files, from, to);
                setup.Shipped = Renamed(setup.Shipped, from, to);
                if (setup.SaveAs != null)
                {
                    setup.SaveAs = to;
                }
                else
                {
                    setup.RenameFrom = string.Equals(setup.RenameTo, from, StringComparison.OrdinalIgnoreCase) ? setup.RenameFrom : from;
                    setup.RenameTo = to;
                }
            }

            setup.Keep = setup.Keep.Where(k => !setup.Shipped.ContainsKey(k) || !IsExe(k)).ToList();
            setup.Folder = place;
            return true;
        }

        private static bool IsExe(string name)
        {
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ download addresses

        // {v.0} = the whole version with dots, {v_2} = its first two parts with underscores, {v3} = three parts run together
        private static readonly System.Text.RegularExpressions.Regex VersionMark = new System.Text.RegularExpressions.Regex(@"\{v([._\-]?)(\d)\}");

        private static string[] VersionParts(string version)
        {
            var bare = System.Text.RegularExpressions.Regex.Replace(version ?? string.Empty, @"\[[^\]]*\]", string.Empty);
            return System.Text.RegularExpressions.Regex.Match(bare, @"\d+(?:\.\d+)*").Value.Split('.').Where(p => p.Length > 0).ToArray();
        }

        public static bool HasVersion(string address)
        {
            return VersionMark.IsMatch(address ?? string.Empty);
        }

        /// <summary>Replaces a known version in a link with a placeholder: 4.35, 4_35, 4-35 or 435.</summary>
        public static string MakeAddress(string link, IEnumerable<string> versions)
        {
            foreach (var version in versions)
            {
                var parts = VersionParts(version);
                for (var count = parts.Length; count >= Math.Min(2, parts.Length) && count > 0; count--)
                {
                    foreach (var sep in new[] { ".", "_", "-", string.Empty })
                    {
                        var text = string.Join(sep, parts.Take(count).ToArray());
                        if (text.Length < 3)
                        {
                            continue; // too short to be sure it is the version
                        }

                        var mark = "{v" + sep + (count == parts.Length ? 0 : count) + "}";
                        link = System.Text.RegularExpressions.Regex.Replace(link, @"(?<!\d|\d[._\-])" + System.Text.RegularExpressions.Regex.Escape(text) + @"(?!\d|[._\-]\d)", mark.Replace("$", "$$"));
                    }
                }

                if (HasVersion(link))
                {
                    break;
                }
            }

            return link;
        }

        public static string FillAddress(string address, string version)
        {
            var parts = VersionParts(version);
            return VersionMark.Replace(address, m =>
            {
                var count = int.Parse(m.Groups[2].Value);
                return string.Join(m.Groups[1].Value, (count == 0 ? parts : parts.Take(count)).ToArray());
            });
        }

        /// <summary>The address as people read it.</summary>
        public static string ShowAddress(string address)
        {
            return VersionMark.Replace(address, "{version}");
        }

        /// <summary>The day a program was signed (from its signature's timestamp), or null if it isn't signed with one.</summary>
        public static DateTime? SignedDate(string exe)
        {
            using (var stream = File.OpenRead(exe))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 512 || reader.ReadUInt16() != 0x5A4D)
                {
                    return null;
                }

                stream.Position = 0x3C;
                var pe = (long)reader.ReadUInt32();
                if (pe + 200 > stream.Length)
                {
                    return null;
                }

                stream.Position = pe;
                if (reader.ReadUInt32() != 0x4550)
                {
                    return null;
                }

                // the signature's place is the fifth entry of the header's directory
                stream.Position = pe + 24;
                stream.Position = pe + 24 + (reader.ReadUInt16() == 0x20B ? 112 : 96) + 32;
                var start = (long)reader.ReadUInt32();
                var size = (long)reader.ReadUInt32();
                if (start == 0 || size < 16 || size > 1 << 20 || start + size > stream.Length)
                {
                    return null;
                }

                stream.Position = start;
                var text = Encoding.GetEncoding(28591).GetString(reader.ReadBytes((int)size));
                var utc = System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal;
                var culture = System.Globalization.CultureInfo.InvariantCulture;
                DateTime time;

                // a timestamp writes the year in full; the certificates in there don't
                var stamp = System.Text.RegularExpressions.Regex.Match(text, "\\x18[\\x0F-\\x17](20\\d{12})(?:\\.\\d+)?Z");
                if (stamp.Success && DateTime.TryParseExact(stamp.Groups[1].Value, "yyyyMMddHHmmss", culture, utc, out time))
                {
                    return time.ToLocalTime().Date;
                }

                // older style: the signing time next to its identifier (1.2.840.113549.1.9.5)
                stamp = System.Text.RegularExpressions.Regex.Match(text, "\\x2A\\x86\\x48\\x86\\xF7\\x0D\\x01\\x09\\x05\\x31\\x0F\\x17\\x0D(\\d{12})Z");
                return stamp.Success && DateTime.TryParseExact("20" + stamp.Groups[1].Value, "yyyyMMddHHmmss", culture, utc, out time) ? time.ToLocalTime().Date : (DateTime?)null;
            }
        }

        /// <summary>".zip", ".7z" or ".exe" by the file's first bytes; null for anything else.</summary>
        public static string FileType(string file)
        {
            var head = new byte[4];
            using (var stream = File.OpenRead(file))
            {
                stream.Read(head, 0, 4);
            }

            return head[0] == 'P' && head[1] == 'K' ? ".zip" : head[0] == '7' && head[1] == 'z' && head[2] == 0xBC ? ".7z" : head[0] == 'M' && head[1] == 'Z' ? ".exe" : null;
        }

        // ------------------------------------------------------------ Setup: which files are the user's

        /// <summary>
        /// Lists what differs from a fresh download. With the same version in hand (exact), a changed file that isn't
        /// part of the program is the user's; with another version only settings files start ticked.
        /// </summary>
        public static List<Learned> Learn(string folder, Dictionary<string, string> download, bool exact, string version, out int equal)
        {
            var result = new List<Learned>();
            equal = 0;
            var disk = Directory.Exists(folder) ? List(folder) : new List<string>();
            var shippedFolders = new HashSet<string>(Folders(download.Keys, 100), StringComparer.OrdinalIgnoreCase);
            var groups = new Dictionary<string, Learned>(StringComparer.OrdinalIgnoreCase);
            var missing = "Not in the " + version + " download";
            foreach (var rel in disk)
            {
                var info = new FileInfo(Full(folder, rel));
                string source;
                if (download.TryGetValue(rel, out source))
                {
                    if (SameContent(info.FullName, source))
                    {
                        equal++;
                        continue;
                    }

                    result.Add(new Learned
                    {
                        Rel = rel,
                        Size = info.Length,
                        Changed = info.LastWriteTime,
                        Why = IsProgram(rel) ? "Program file, differs from the download" : exact ? "Differs from the original" : "Differs from " + version,
                        Ticked = exact ? !IsProgram(rel) : LooksLikeSettings(rel)
                    });
                    continue;
                }

                // the highest folder the download doesn't have stands for everything in it
                string top = null;
                for (var at = rel.IndexOf('\\'); at >= 0; at = rel.IndexOf('\\', at + 1))
                {
                    if (!shippedFolders.Contains(rel.Substring(0, at + 1)))
                    {
                        top = rel.Substring(0, at + 1);
                        break;
                    }
                }

                Learned group;
                if (top != null && groups.TryGetValue(top, out group))
                {
                    group.Count++;
                    group.Size += info.Length;
                    group.Changed = group.Changed > info.LastWriteTime ? group.Changed : info.LastWriteTime;
                    continue;
                }

                group = new Learned { Rel = top ?? rel, Size = info.Length, Changed = info.LastWriteTime, Why = missing, Ticked = top != null || !rel.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase) };
                result.Add(group);
                if (top != null)
                {
                    groups[top] = group;
                }
            }

            return result.OrderBy(l => l.Ticked ? 0 : 1).ThenBy(l => l.Rel, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Fills the setup from what was compared and ticked. Everything not kept counts as the app's own.</summary>
        public static void Remember(PortableSetup setup, Dictionary<string, string> download, IEnumerable<string> keep)
        {
            setup.Keep = keep.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            setup.Files = PortableSetup.NewMap();
            setup.Shipped = PortableSetup.NewMap();
            foreach (var pair in download)
            {
                setup.Shipped[pair.Key] = Hash(pair.Value);
            }

            foreach (var rel in List(setup.Folder).Where(r => !IsKept(setup.Keep, r)))
            {
                setup.Files[rel] = Hash(Full(setup.Folder, rel));
            }
        }

        // ------------------------------------------------------------ planning an update

        public static List<Item> Plan(PortableSetup setup, Dictionary<string, string> download, string main = null)
        {
            // no program of the installed app in the download means it isn't the same thing any more
            var programs = setup.Files.Keys.Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && setup.Shipped.ContainsKey(f)).ToList();
            if (download.Count == 0 || (programs.Count > 0 && !programs.Any(download.ContainsKey)))
            {
                throw new LayoutException("None of the app's programs are where they used to be in the download.");
            }

            var items = new List<Item>();
            var deleted = new HashSet<string>(Deleted(setup, download.Keys, false, main), StringComparer.OrdinalIgnoreCase);
            foreach (var pair in download)
            {
                var rel = pair.Key;
                var left = IsKept(setup.LeaveOut, rel) && CanLeaveOut(setup, rel, main);
                var target = Full(setup.Folder, rel);
                if (Directory.Exists(target))
                {
                    throw new LayoutException("\"" + rel + "\" is a folder here and a file in the download.");
                }

                if (!File.Exists(target))
                {
                    items.Add(left ? new Item { Rel = rel, Act = Act.LeaveOut, Note = "Left out before" }
                        : deleted.Contains(rel) ? new Item { Rel = rel, Act = Act.LeaveOut, Note = "You deleted it, so it stays out" }
                        : new Item { Rel = rel, Act = Act.Add, Note = setup.Shipped.ContainsKey(rel) ? "Missing from your folder" : "New in this version" });
                    continue;
                }

                if (left && !IsKept(setup.Keep, rel))
                {
                    // the first time it moves to the backup; when it is there again, the user wanted it back
                    items.Add(setup.Files.ContainsKey(rel) ? new Item { Rel = rel, Act = Act.Retire, Note = "Left out" }
                        : new Item { Rel = rel, Act = Act.Keep, Note = "Left out, but you put it back" });
                    continue;
                }

                if (SameContent(target, pair.Value))
                {
                    items.Add(new Item { Rel = rel, Act = Act.Same, Note = "No change" });
                    continue;
                }

                string known;
                if (IsKept(setup.Keep, rel))
                {
                    var moved = setup.Shipped.TryGetValue(rel, out known) && known != Hash(pair.Value);
                    items.Add(new Item { Rel = rel, Act = Act.Keep, SaveNew = moved, Note = moved ? "Yours. The new default is saved as .new" : "Yours" });
                    continue;
                }

                if (setup.Files.TryGetValue(rel, out known) && known == Hash(target))
                {
                    items.Add(new Item { Rel = rel, Act = Act.Replace, Note = "Replaced by the new version" });
                    continue;
                }

                var program = IsProgram(rel);
                items.Add(new Item
                {
                    Rel = rel,
                    Act = Act.Look,
                    UseNew = program,
                    SaveNew = !program,
                    Note = known == null ? "Not from the last version, and the new one has it too" : "Changed since setup, and the new version has its own"
                });
            }

            foreach (var pair in setup.Files.Where(f => !download.ContainsKey(f.Key)))
            {
                var target = Full(setup.Folder, pair.Key);
                if (!File.Exists(target) || IsKept(setup.Keep, pair.Key))
                {
                    continue;
                }

                // settings, history and the like never came with the app, so they stay, ticked in Setup or not
                var menu = !setup.Shipped.ContainsKey(pair.Key) && Starters.InMenu(setup.Folder, pair.Key);
                if (menu || (!setup.Shipped.ContainsKey(pair.Key) && !IsProgram(pair.Key)))
                {
                    items.Add(new Item { Rel = pair.Key, Act = Act.Keep, Note = menu ? "Your launcher menu" : "Didn't come with the app, so kept" });
                    continue;
                }

                items.Add(Hash(target) == pair.Value
                    ? new Item { Rel = pair.Key, Act = Act.Retire, Note = "Not in the new version" }
                    : new Item { Rel = pair.Key, Act = Act.Keep, Note = "Not in the new version, but changed, so kept" });
            }

            var listed = new HashSet<string>(items.Select(i => i.Rel), StringComparer.OrdinalIgnoreCase);
            items.AddRange(List(setup.Folder).Where(r => !listed.Contains(r)).Select(r => new Item { Rel = r, Act = Act.Keep, Note = "Yours" }));
            return items.OrderBy(i => i.Rel, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The files on disk that an update would replace or remove (these go in the backup).</summary>
        public static List<string> Touched(PortableSetup setup, List<Item> plan)
        {
            return Writes(plan).Concat(plan.Where(i => i.Act == Act.Retire).Select(i => i.Rel))
                .Where(r => File.Exists(Full(setup.Folder, r))).ToList();
        }

        private static List<string> Writes(List<Item> plan)
        {
            return plan.Where(i => i.Act == Act.Add || i.Act == Act.Replace || (i.Act == Act.Look && i.UseNew)).Select(i => i.Rel)
                .Concat(plan.Where(SavesNew).Select(i => i.Rel + ".new")).ToList();
        }

        private static bool SavesNew(Item item)
        {
            return item.SaveNew && (item.Act == Act.Keep || (item.Act == Act.Look && !item.UseNew));
        }

        /// <summary>The first of these files that something else has open, or null.</summary>
        public static string Locked(string folder, IEnumerable<string> rels)
        {
            foreach (var rel in rels)
            {
                try
                {
                    using (new FileStream(Full(folder, rel), FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                    }
                }
                catch (IOException)
                {
                    return rel;
                }
            }

            return null;
        }

        // ------------------------------------------------------------ doing it

        private static void Put(string source, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            if (File.Exists(target))
            {
                File.SetAttributes(target, FileAttributes.Normal);
            }

            File.Copy(source, target, true);
            File.SetAttributes(target, FileAttributes.Normal);
        }

        private static void Remove(string folder, string rel)
        {
            var target = Full(folder, rel);
            if (!File.Exists(target))
            {
                return;
            }

            File.SetAttributes(target, FileAttributes.Normal);
            File.Delete(target);

            // folders left empty go too, but never the app's folder itself
            for (var dir = Path.GetDirectoryName(target); dir != null && Inside(dir, folder) && !Inside(folder, dir); dir = Path.GetDirectoryName(dir))
            {
                if (Directory.GetFileSystemEntries(dir).Length > 0)
                {
                    break;
                }

                Directory.Delete(dir);
            }
        }

        /// <summary>
        /// Backs up, then replaces. If anything fails part-way, everything is put back and the error is passed on.
        /// Changes the setup to describe the new version. <paramref name="info"/> brings the names and versions for Undo.
        /// </summary>
        public static void Apply(PortableSetup setup, Dictionary<string, string> download, List<Item> plan, UndoInfo info, string backupZip)
        {
            var folder = setup.Folder;
            var writes = Writes(plan);
            var retire = plan.Where(i => i.Act == Act.Retire).Select(i => i.Rel).ToList();
            Func<string, string> source = rel => download.ContainsKey(rel) ? download[rel] : download[rel.Substring(0, rel.Length - 4)];

            info.Made = DateTime.Now;
            info.Folder = folder;
            info.Before = setup.Copy();
            info.Saved = Touched(setup, plan);
            foreach (var rel in writes)
            {
                info.Written[rel] = Hash(source(rel));
            }

            var busy = Locked(folder, info.Saved);
            if (busy != null)
            {
                throw new IOException("\"" + busy + "\" is in use by another program. Nothing was changed.");
            }

            // the backup is complete and readable before the first file changes
            Directory.CreateDirectory(Path.GetDirectoryName(backupZip));
            var half = backupZip + ".tmp";
            try
            {
                using (var stream = new FileStream(half, FileMode.Create))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var rel in info.Saved)
                    {
                        zip.CreateEntryFromFile(Full(folder, rel), "files/" + rel.Replace('\\', '/'), CompressionLevel.Optimal);
                    }

                    using (var writer = new StreamWriter(zip.CreateEntry(InfoName).Open(), new UTF8Encoding(false)))
                    {
                        writer.Write(JsonConvert.SerializeObject(info));
                    }
                }

                using (var check = ZipFile.OpenRead(half))
                {
                    if (check.Entries.Count != info.Saved.Count + 1)
                    {
                        throw new IOException("The backup couldn't be checked. Nothing was changed.");
                    }
                }

                File.Move(half, backupZip);
            }
            catch (Exception)
            {
                File.Delete(half);
                throw;
            }

            try
            {
                foreach (var rel in writes)
                {
                    Put(source(rel), Full(folder, rel));
                }

                foreach (var rel in retire)
                {
                    Remove(folder, rel);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    foreach (var rel in writes.Where(r => !info.Saved.Contains(r, StringComparer.OrdinalIgnoreCase)))
                    {
                        Remove(folder, rel);
                    }

                    using (var zip = ZipFile.OpenRead(backupZip))
                    {
                        RestoreFrom(zip, folder, info.Saved);
                    }
                }
                catch (Exception second)
                {
                    throw new IOException("The update stopped (" + ex.Message + ") and not every file could be put back (" + second.Message +
                        "). The old files are safe in " + backupZip, ex);
                }

                File.Delete(backupZip);
                throw new IOException("The update stopped and everything was put back: " + ex.Message, ex);
            }

            // from here on the new files are the app's own
            setup.Files = PortableSetup.NewMap();
            setup.Shipped = PortableSetup.NewMap();
            foreach (var pair in download)
            {
                setup.Shipped[pair.Key] = Hash(pair.Value);
            }

            foreach (var item in plan)
            {
                if (item.Act == Act.LeaveOut && !IsKept(setup.LeaveOut, item.Rel))
                {
                    setup.LeaveOut.Add(item.Rel);
                }
                else if (item.Act == Act.Add || (item.Act == Act.Replace && IsKept(setup.LeaveOut, item.Rel)))
                {
                    Unleave(setup, item.Rel, download.Keys);
                }

                if (item.Act == Act.Add || item.Act == Act.Replace || item.Act == Act.Same || (item.Act == Act.Look && item.UseNew))
                {
                    if (!IsKept(setup.Keep, item.Rel))
                    {
                        setup.Files[item.Rel] = setup.Shipped[item.Rel];
                    }
                }
                else if (item.Act == Act.Look)
                {
                    setup.Keep.Add(item.Rel); // answered once, not at every update
                }
            }

            setup.Wanted.Clear(); // they are there now
        }

        private static void RestoreFrom(ZipArchive zip, string folder, IEnumerable<string> rels)
        {
            foreach (var rel in rels)
            {
                var entry = zip.GetEntry("files/" + rel.Replace('\\', '/'));
                if (entry == null)
                {
                    throw new IOException("The backup has no \"" + rel + "\".");
                }

                var target = Full(folder, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (File.Exists(target))
                {
                    File.SetAttributes(target, FileAttributes.Normal);
                }

                entry.ExtractToFile(target, true);
            }
        }

        // ------------------------------------------------------------ undo

        public static UndoInfo ReadBackup(string zipFile)
        {
            using (var zip = ZipFile.OpenRead(zipFile))
            {
                var entry = zip.GetEntry(InfoName);
                if (entry == null)
                {
                    return null;
                }

                using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                {
                    var info = JsonConvert.DeserializeObject<UndoInfo>(reader.ReadToEnd());
                    info.Written = new Dictionary<string, string>(info.Written, StringComparer.OrdinalIgnoreCase);
                    info.Before.Tidy();
                    info.Zip = zipFile;
                    return info;
                }
            }
        }

        /// <summary>
        /// Puts the backed-up files back and removes the ones the update added. A file that isn't part of the program
        /// and was changed after the update stays. Returns those. Safe to run again if it stops half-way.
        /// </summary>
        public static List<string> Undo(UndoInfo info)
        {
            var folder = info.Folder;
            Func<string, bool> changed = rel =>
            {
                string put;
                var target = Full(folder, rel);
                return !IsProgram(rel) && File.Exists(target) && info.Written.TryGetValue(rel, out put) && Hash(target) != put;
            };
            var there = info.Written.Keys.Concat(info.Saved).Distinct(StringComparer.OrdinalIgnoreCase).Where(r => File.Exists(Full(folder, r))).ToList();
            var busy = Locked(folder, there);
            if (busy != null)
            {
                throw new IOException("\"" + busy + "\" is in use by another program. Nothing was changed.");
            }

            var stayed = there.Where(changed).ToList();
            using (var zip = ZipFile.OpenRead(info.Zip))
            {
                RestoreFrom(zip, folder, info.Saved.Where(r => !stayed.Contains(r, StringComparer.OrdinalIgnoreCase)));
            }

            foreach (var rel in info.Written.Keys.Where(r => !info.Saved.Contains(r, StringComparer.OrdinalIgnoreCase) && !stayed.Contains(r, StringComparer.OrdinalIgnoreCase)))
            {
                Remove(folder, rel);
            }

            return stayed;
        }
    }
}
