using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace PlayniteToolkit
{
    /// <summary>A picture of the user's own on top of (or behind) the logo in the builder. The logo itself is one too, without a file.</summary>
    internal class ExtraPicture
    {
        public string File; // the Toolkit's own copy; null = the logo
        public Px Base; // trimmed, at most 1400 pixels
        public Px Shown; // Base, or recolored like the logo
        public BitmapSource Picture; // Shown as a picture; null = has to be made again
        public double Size = 0.4; // 1 = as big as fits
        public double Angle; // degrees, clockwise
        public double Opacity = 1;
        public bool Flip;
        public bool Match; // the logo's color and edge
        public Point Center;
        public int Col = -1; // snapped to the left buffer line, the middle or the right one (0-2); -1 = free
        public int Row = -1; // the same for top, middle and bottom
    }

    /// <summary>The user's extra pictures of each game, kept in the Toolkit's data folder so the header and the cover share them.</summary>
    internal static class ExtraPictures
    {
        public static string Folder(string dataPath, Guid game)
        {
            return Path.Combine(dataPath, "Extras", game.ToString());
        }

        public static List<string> List(string folder)
        {
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder).OrderBy(f => File.GetCreationTimeUtc(f)).ToList()
                : new List<string>();
        }

        /// <summary>The Toolkit's copy of a picture; the same picture isn't copied twice.</summary>
        public static string Keep(string folder, string path)
        {
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            var bytes = File.ReadAllBytes(path);
            foreach (var have in List(folder))
            {
                if (new FileInfo(have).Length == bytes.Length && File.ReadAllBytes(have).SequenceEqual(bytes))
                {
                    return have;
                }
            }

            Directory.CreateDirectory(folder);
            var copy = Util.FreePath(folder, Util.SafeFileName(Path.GetFileNameWithoutExtension(path)), Path.GetExtension(path).ToLowerInvariant());
            File.WriteAllBytes(copy, bytes);
            return copy;
        }
    }
}
