using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PlayniteToolkit
{
    /// <summary>Which of a GitHub release's files is the Windows installer to keep. Names only, no network.</summary>
    internal static class InstallerFiles
    {
        private static readonly string[] Kinds = { ".msi", ".exe", ".msix", ".msixbundle", ".appx", ".appxbundle", ".zip" };

        /// <summary>True for a file that could be backed up when the user picks it: made for this kind of PC, and of a kind that is kept.</summary>
        public static bool Fits(string name)
        {
            return Kinds.Contains(Path.GetExtension(name ?? string.Empty).ToLowerInvariant()) &&
                   !Regex.IsMatch(name, @"(?<![a-z])arm(?:64|v?\d|32)?(?![a-z])|aarch64|linux|mac ?os|darwin|osx|android|(?<![a-z])ios(?![a-z])|debug|symbols|(?<![a-z])pdb(?![a-z])|source|(?<![a-z])src(?![a-z])", RegexOptions.IgnoreCase);
        }

        private static bool Narrow(string name)
        {
            return Regex.IsMatch(name, @"x86(?![_-]?64)|win32|32.?bit|ia32|i[3-6]86", RegexOptions.IgnoreCase);
        }

        /// <summary>True for a file that installs the app: not a portable copy, a zip or a command line tool.</summary>
        public static bool Installs(string name)
        {
            var kind = Path.GetExtension(name ?? string.Empty).ToLowerInvariant();
            return Fits(name) && kind != ".zip" && !Regex.IsMatch(name, @"portable|standalone|(?<![a-z])cli(?![a-z])", RegexOptions.IgnoreCase) &&
                   (kind != ".exe" || Regex.IsMatch(name, "setup|install", RegexOptions.IgnoreCase));
        }

        /// <summary>
        /// The one to back up: what the user picked before, else the only installer, helped by the kind of file kept so far
        /// (".msi"). Null when there is none or it isn't clear; unclear tells which.
        /// </summary>
        public static string Pick(IEnumerable<string> names, string picked, string kept, out bool unclear)
        {
            unclear = false;
            var all = names.Where(Fits).ToList();
            if (picked != null)
            {
                var same = all.Where(n => n == picked).ToList();
                same = same.Count == 1 ? same : PortableFiles.SameAsset(picked, all);
                unclear = same.Count != 1;
                return same.Count == 1 ? same[0] : null;
            }

            var some = all.Where(Installs).ToList();
            var wide = some.Where(n => !Narrow(n)).ToList();
            some = wide.Count > 0 ? wide : some;
            if (some.Count > 1 && kept != null)
            {
                var alike = some.Where(n => string.Equals(Path.GetExtension(n), kept, StringComparison.OrdinalIgnoreCase)).ToList();
                some = alike.Count > 0 ? alike : some;
            }

            if (some.Count == 0)
            {
                // some projects put their installer in a zip
                some = all.Where(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !Narrow(n) && Regex.IsMatch(n, "setup|install", RegexOptions.IgnoreCase)).ToList();
            }

            unclear = some.Count > 1;
            return some.Count == 1 ? some[0] : null;
        }
    }
}
