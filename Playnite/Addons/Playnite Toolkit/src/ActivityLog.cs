using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace PlayniteToolkit
{
    /// <summary>
    /// What the Toolkit changed and when, for the Recent Activity page: activity.jsonl in the data folder, one line per
    /// change. Background jobs write here too, so everything goes through one lock. It must never break what it records.
    /// </summary>
    internal static class ActivityLog
    {
        public const int KeepDays = 90;
        private const int KeepLines = 6000; // a safety limit; 90 days normally stay far below it

        // kinds: the filters of the page
        public const string Apps = "Apps";
        public const string Games = "Games";
        public const string Images = "Images";
        public const string Metadata = "Metadata";
        public const string Backups = "Uploads and Backups";

        // what Undo can take back
        public const string UndoPortable = "portable";
        public const string UndoImages = "images";
        public const string UndoClaude = "claude";

        public class Entry
        {
            public DateTime At;
            public string Kind;
            public string Topic;   // a success settles earlier problems with the same topic and subject
            public Guid? Game;
            public string Name;
            public string Did;     // "Updated", "App status:"
            public string From;
            public string To;
            public bool Auto;      // the Toolkit started it
            public string Batch;   // changes of one run share this and are one line on the page
            public bool Bad;       // failed or waiting
            public bool Waiting;
            public bool Solved;    // a problem that is over
            public string Undo;
            public string Key;     // which backup Undo needs
            public List<Guid> Ids; // the apps of an images entry
            public bool Undone;
            public string Folder;

            [JsonIgnore]
            public string Text
            {
                get
                {
                    var change = string.IsNullOrEmpty(To) ? null : string.IsNullOrEmpty(From) ? To : From + " \u2192 " + To;
                    return string.Join(" ", new[] { Did, change }.Where(p => !string.IsNullOrEmpty(p)).ToArray());
                }
            }
        }

        private static readonly object gate = new object();
        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            DefaultValueHandling = DefaultValueHandling.Ignore
        };
        private static string file;
        private static List<Entry> all; // oldest first; read once

        [ThreadStatic]
        private static int auto; // how many Auto() blocks this thread is in

        [ThreadStatic]
        private static string autoBatch;

        private static volatile string userBatch; // the user's run may record from two threads

        public static void Init(string dataPath)
        {
            lock (gate)
            {
                file = Path.Combine(dataPath, "activity.jsonl");
                all = null;
            }
        }

        // ------------------------------------------------------------ who started it

        private class Block : IDisposable
        {
            private Action end;

            public Block(Action end)
            {
                this.end = end;
            }

            public void Dispose()
            {
                if (end != null)
                {
                    end();
                    end = null;
                }
            }
        }

        /// <summary>What this thread records until the block ends was started by the Toolkit itself, and belongs together.</summary>
        public static IDisposable Auto()
        {
            if (auto++ == 0)
            {
                autoBatch = Guid.NewGuid().ToString("N");
            }

            return new Block(() =>
            {
                if (--auto == 0)
                {
                    autoBatch = null;
                }
            });
        }

        /// <summary>What the user's run records until the block ends belongs together.</summary>
        public static IDisposable Group()
        {
            if (auto > 0 || userBatch != null)
            {
                return new Block(null); // already part of a run
            }

            userBatch = Guid.NewGuid().ToString("N");
            return new Block(() => userBatch = null);
        }

        // ------------------------------------------------------------ recording

        public static void Add(Entry entry)
        {
            try
            {
                lock (gate)
                {
                    if (file == null)
                    {
                        return;
                    }

                    Read();
                    entry.At = DateTime.Now;
                    entry.Auto = auto > 0;
                    entry.Batch = entry.Auto ? autoBatch : userBatch;
                    var rewrite = Settle(entry);
                    all.Add(entry);
                    if (rewrite)
                    {
                        Write();
                    }
                    else
                    {
                        File.AppendAllText(file, JsonConvert.SerializeObject(entry, Json) + Environment.NewLine, new System.Text.UTF8Encoding(false));
                    }
                }
            }
            catch (Exception ex)
            {
                Util.Log("Recent Activity: couldn't record a change: " + ex.Message);
            }
        }

        public static void Add(string kind, string topic, Guid? game, string name, string did, string from = null, string to = null)
        {
            Add(new Entry { Kind = kind, Topic = topic, Game = game, Name = name, Did = did, From = from, To = to });
        }

        /// <summary>Something that failed or has to wait. The same problem again only moves the earlier line up.</summary>
        public static void Problem(string kind, string topic, Guid? game, string name, string text, bool waiting = false)
        {
            Add(new Entry { Kind = kind, Topic = topic, Game = game, Name = name, Did = text, Bad = true, Waiting = waiting });
        }

        /// <summary>Earlier problems of the same subject: over when it worked, replaced when it is still the same. True when a line changed.</summary>
        private static bool Settle(Entry entry)
        {
            var before = all.Where(e => e.Bad && !e.Solved && e.Topic == entry.Topic && (entry.Game.HasValue ? e.Game == entry.Game : e.Name == entry.Name)).ToList();
            foreach (var old in before)
            {
                if (old.Waiting || (entry.Bad && old.Did == entry.Did))
                {
                    all.Remove(old);
                }
                else if (!entry.Bad || !entry.Waiting)
                {
                    old.Solved = true;
                }
            }

            return before.Count > 0;
        }

        /// <summary>It works again, though there was nothing new to list.</summary>
        public static void Settled(string topic, string name)
        {
            try
            {
                lock (gate)
                {
                    Read();
                    if (Settle(new Entry { Topic = topic, Name = name }))
                    {
                        Write();
                    }
                }
            }
            catch (Exception ex)
            {
                Util.Log("Recent Activity: couldn't settle a problem: " + ex.Message);
            }
        }

        /// <summary>After an undo, also one started from another page.</summary>
        public static void MarkUndone(string undo, string key)
        {
            try
            {
                lock (gate)
                {
                    Read();
                    var hits = all.Where(e => e.Undo == undo && e.Key == key && !e.Undone).ToList();
                    hits.ForEach(e => e.Undone = true);
                    if (hits.Count > 0)
                    {
                        Write();
                    }
                }
            }
            catch (Exception ex)
            {
                Util.Log("Recent Activity: couldn't mark an undo: " + ex.Message);
            }
        }

        // ------------------------------------------------------------ reading

        /// <summary>Newest first.</summary>
        public static List<Entry> List()
        {
            lock (gate)
            {
                Read();
                var list = all.ToList();
                list.Reverse();
                return list;
            }
        }

        /// <summary>True when this game had a change of this topic in the last minutes.</summary>
        public static bool Just(Guid game, string topic, int minutes)
        {
            try
            {
                lock (gate)
                {
                    Read();
                    var since = DateTime.Now.AddMinutes(-minutes);
                    return all.Any(e => e.Game == game && e.Topic == topic && e.At > since);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void Clear()
        {
            lock (gate)
            {
                all = new List<Entry>();
                Write();
            }
        }

        private static void Read()
        {
            if (all != null)
            {
                return;
            }

            var read = new List<Entry>();
            var lines = 0;
            if (file != null && File.Exists(file))
            {
                foreach (var line in File.ReadAllLines(file, System.Text.Encoding.UTF8))
                {
                    lines++;
                    try
                    {
                        var entry = JsonConvert.DeserializeObject<Entry>(line, Json);
                        if (entry != null && entry.Kind != null && entry.At > DateTime.Now.AddDays(-KeepDays))
                        {
                            read.Add(entry);
                        }
                    }
                    catch (Exception)
                    {
                        // half a line, from a power cut
                    }
                }
            }

            read = read.Skip(Math.Max(0, read.Count - KeepLines)).ToList();
            all = read;
            if (read.Count < lines)
            {
                Write();
            }
        }

        private static void Write()
        {
            if (file == null)
            {
                return;
            }

            var fresh = file + ".new";
            File.WriteAllLines(fresh, all.Select(e => JsonConvert.SerializeObject(e, Json)).ToArray(), new System.Text.UTF8Encoding(false));
            File.Copy(fresh, file, true);
            File.Delete(fresh);
        }
    }
}
