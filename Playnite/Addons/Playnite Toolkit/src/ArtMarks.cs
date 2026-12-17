using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace PlayniteToolkit
{
    /// <summary>
    /// Which pictures you've marked as done (header, cover, background), per game.
    /// Kept in art-done.json in the Toolkit's data folder, so Playnite's tags stay clean.
    /// </summary>
    internal static class ArtMarks
    {
        private static string file;
        private static Dictionary<Guid, int> marks;
        private static readonly object gate = new object();

        public static void Init(string dataPath)
        {
            file = Path.Combine(dataPath, "art-done.json");
        }

        private static int Bit(ImageKind kind)
        {
            return kind == ImageKind.Icon ? 1 : (kind == ImageKind.Cover ? 2 : 4);
        }

        private static Dictionary<Guid, int> All()
        {
            if (marks == null)
            {
                marks = new Dictionary<Guid, int>();
                try
                {
                    if (file != null && File.Exists(file))
                    {
                        var read = JsonConvert.DeserializeObject<Dictionary<Guid, int>>(File.ReadAllText(file));
                        if (read != null)
                        {
                            marks = read;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't read art-done.json: " + ex.Message);
                }
            }

            return marks;
        }

        public static bool IsDone(Guid game, ImageKind kind)
        {
            lock (gate)
            {
                int value;
                return All().TryGetValue(game, out value) && (value & Bit(kind)) != 0;
            }
        }

        public static void Set(Guid game, ImageKind kind, bool done)
        {
            SetMany(new[] { game }, new[] { kind }, done);
        }

        /// <summary>Marks (or unmarks) the given picture types on every given game, then saves once.</summary>
        public static void SetMany(IEnumerable<Guid> games, IEnumerable<ImageKind> kinds, bool done)
        {
            lock (gate)
            {
                var all = All();
                var bits = 0;
                foreach (var kind in kinds)
                {
                    bits |= Bit(kind);
                }

                foreach (var game in games)
                {
                    int value;
                    all.TryGetValue(game, out value);
                    value = done ? value | bits : value & ~bits;
                    if (value == 0)
                    {
                        all.Remove(game);
                    }
                    else
                    {
                        all[game] = value;
                    }
                }

                try
                {
                    if (file != null)
                    {
                        Util.WriteText(file, JsonConvert.SerializeObject(all));
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("Couldn't save art-done.json: " + ex.Message);
                }
            }
        }
    }
}
