using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace PlayniteToolkit
{
    /// <summary>
    /// Which pictures you've marked as done (header, cover, background), per game, and which are flagged Needs Work.
    /// Kept in art-done.json in the Toolkit's data folder, so Playnite's tags stay clean.
    /// Bits 1, 2, 4 = header, cover, background done; bits 8, 16, 32 = the same three flagged Needs Work.
    /// </summary>
    internal static class ArtMarks
    {
        private static string file;
        private static Dictionary<Guid, int> marks;
        private static readonly object gate = new object();

        /// <summary>Told which pictures were just marked done.</summary>
        public static Action<List<Guid>, List<ImageKind>> MarkedDone;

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
                        var read = JsonConvert.DeserializeObject<Dictionary<Guid, int>>(Util.ReadText(file));
                        if (read != null)
                        {
                            marks = read;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Util.Damaged(file, ex);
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

        public static bool NeedsWork(Guid game, ImageKind kind)
        {
            lock (gate)
            {
                int value;
                return All().TryGetValue(game, out value) && (value & (Bit(kind) << 3)) != 0;
            }
        }

        /// <summary>Flags (or clears) Needs Work on one picture type. Flagging takes the done mark off.</summary>
        public static void SetNeedsWork(Guid game, ImageKind kind, bool needs)
        {
            lock (gate)
            {
                var all = All();
                int value;
                all.TryGetValue(game, out value);
                value = needs ? (value | (Bit(kind) << 3)) & ~Bit(kind) : value & ~(Bit(kind) << 3);
                if (value == 0)
                {
                    all.Remove(game);
                }
                else
                {
                    all[game] = value;
                }

                Write(all);
            }
        }

        public static void Set(Guid game, ImageKind kind, bool done)
        {
            SetMany(new[] { game }, new[] { kind }, done);
        }

        /// <summary>Marks (or unmarks) the given picture types on every given game, then saves once.</summary>
        public static void SetMany(IEnumerable<Guid> which, IEnumerable<ImageKind> types, bool done)
        {
            var games = which.ToList();
            var kinds = types.ToList();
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
                    // done clears Needs Work; not done clears both
                    value = done ? (value | bits) & ~(bits << 3) : value & ~(bits | (bits << 3));
                    if (value == 0)
                    {
                        all.Remove(game);
                    }
                    else
                    {
                        all[game] = value;
                    }
                }

                Write(all);
            }

            if (done && games.Count > 0 && MarkedDone != null)
            {
                MarkedDone(games, kinds);
            }
        }

        private static void Write(Dictionary<Guid, int> all)
        {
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
