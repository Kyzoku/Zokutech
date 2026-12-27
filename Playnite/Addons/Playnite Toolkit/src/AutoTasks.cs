using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Toolkit's background jobs: which ones are switched off and when each last ran (the switches are on the Settings page).
    /// Every job is on unless switched off here. Two jobs keep their own on/off state (app ages, LaunchBox).
    /// </summary>
    internal static class AutoTasks
    {
        public const string AppUpdates = "appupdates";
        public const string Guides = "guides";
        public const string Installed = "installed";
        public const string Ages = "ages";
        public const string Owned = "owned";
        public const string Expiry = "expiry";
        public const string DataBackup = "databackup";

        private class Data
        {
            public List<string> Off = new List<string>();
            public Dictionary<string, DateTime> Ran = new Dictionary<string, DateTime>();
        }

        private static readonly object gate = new object();
        private static string file;

        public static void Init(string dataPath)
        {
            file = Path.Combine(dataPath, "auto-tasks.json");
        }

        private static Data Load()
        {
            try
            {
                if (file != null && File.Exists(file))
                {
                    var options = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };
                    var data = JsonConvert.DeserializeObject<Data>(Util.ReadText(file), options);
                    if (data != null)
                    {
                        if (data.Off == null)
                        {
                            data.Off = new List<string>();
                        }

                        if (data.Ran == null)
                        {
                            data.Ran = new Dictionary<string, DateTime>();
                        }

                        return data;
                    }
                }
            }
            catch (Exception ex)
            {
                Util.Damaged(file, ex);
            }

            return new Data();
        }

        private static void Save(Data data)
        {
            try
            {
                if (file != null)
                {
                    Util.WriteText(file, JsonConvert.SerializeObject(data, Formatting.Indented));
                }
            }
            catch (Exception)
            {
            }
        }

        public static bool IsOn(string key)
        {
            lock (gate)
            {
                return !Load().Off.Contains(key);
            }
        }

        public static void SetOn(string key, bool on)
        {
            lock (gate)
            {
                var data = Load();
                data.Off.Remove(key);
                if (!on)
                {
                    data.Off.Add(key);
                }

                Save(data);
            }
        }

        /// <summary>Notes that a job just ran.</summary>
        public static void Ran(string key)
        {
            lock (gate)
            {
                var data = Load();
                data.Ran[key] = DateTime.Now;
                Save(data);
            }
        }

        public static DateTime? LastRan(string key)
        {
            lock (gate)
            {
                DateTime when;
                return Load().Ran.TryGetValue(key, out when) ? when : (DateTime?)null;
            }
        }
    }
}
