using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;

namespace PlayniteToolkit
{
    /// <summary>
    /// Reads and writes WebP pictures with the ImageMagick library Playnite brings along for the same purpose. It is found by name
    /// at run time, so a newer Playnite with another version of it doesn't break the Toolkit. No windows and no WPF in here.
    /// Also keeps the settings of Convert to WebP (webp.json).
    /// </summary>
    internal static class Webp
    {
        public const int Quality = 90;
        public const int LongestSide = 16383; // WebP can't hold more

        // ------------------------------------------------------------ settings

        private class Settings
        {
            public bool On = true;                            // new pictures, and older ones when they are marked Done
            public HashSet<string> Kept = new HashSet<string>(); // pictures (by their name in the library) that stay as they are
            public long Saved;                                // bytes, all conversions together
        }

        private static string file;
        private static Settings settings;
        private static readonly object gate = new object();

        public static void Init(string dataPath)
        {
            lock (gate)
            {
                file = Path.Combine(dataPath, "webp.json");
                settings = null;
            }
        }

        private static Settings Now()
        {
            if (settings == null)
            {
                settings = new Settings();
                try
                {
                    if (file != null && File.Exists(file))
                    {
                        settings = JsonConvert.DeserializeObject<Settings>(Util.ReadText(file)) ?? settings;
                        settings.Kept = settings.Kept ?? new HashSet<string>();
                    }
                }
                catch (Exception ex)
                {
                    Util.Damaged(file, ex);
                }
            }

            return settings;
        }

        private static void Change(Action<Settings> change)
        {
            lock (gate)
            {
                change(Now());
                try
                {
                    if (file != null)
                    {
                        Util.WriteText(file, JsonConvert.SerializeObject(settings, Formatting.Indented));
                    }
                }
                catch (Exception ex)
                {
                    Util.Log("WebP: couldn't save the settings: " + ex.Message);
                }
            }
        }

        public static bool On
        {
            get { lock (gate) { return Now().On; } }
            set { Change(s => s.On = value); }
        }

        public static long Saved
        {
            get { lock (gate) { return Now().Saved; } }
        }

        public static void AddSaved(long bytes)
        {
            Change(s => s.Saved = Math.Max(0, s.Saved + bytes));
        }

        public static bool IsKept(string value)
        {
            lock (gate)
            {
                return Now().Kept.Contains(value);
            }
        }

        public static void Keep(IEnumerable<string> values)
        {
            var list = values.ToList();
            if (list.Count > 0)
            {
                Change(s => s.Kept.UnionWith(list));
            }
        }

        // ------------------------------------------------------------ which files

        public static bool Is(byte[] b)
        {
            return b != null && b.Length > 15 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P';
        }

        public static bool Is(string path)
        {
            var head = new byte[16];
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                return stream.Read(head, 0, 16) == 16 && Is(head);
            }
        }

        public static bool Named(string path)
        {
            return path != null && path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The kinds that become WebP. Icons with several sizes and GIFs (they may move) stay as they are.</summary>
        public static bool CanBecome(string path)
        {
            return path != null && new[] { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff" }.Contains((Path.GetExtension(path) ?? string.Empty).ToLowerInvariant());
        }

        // ------------------------------------------------------------ ImageMagick

        private class Magick
        {
            public ConstructorInfo FromBytes, FromRaw;
            public Type Read;
            public object WebP, Bgra;
            public MethodInfo Write, Define;
            public PropertyInfo Quality, Width, Height;
        }

        private static Magick magick;

        private static Magick Tool()
        {
            lock (gate)
            {
                if (magick != null)
                {
                    return magick;
                }

                Func<string, bool> right = name => name.StartsWith("Magick.NET-Q", StringComparison.OrdinalIgnoreCase);
                var library = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => right(a.GetName().Name));
                if (library == null)
                {
                    var found = Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "Magick.NET-Q*.dll").FirstOrDefault();
                    if (found == null)
                    {
                        throw new NotSupportedException("This Playnite has no ImageMagick library, so WebP images can't be made.");
                    }

                    library = Assembly.Load(Path.GetFileNameWithoutExtension(found));
                }

                var image = library.GetType("ImageMagick.MagickImage", true);
                var tool = new Magick { Read = library.GetType("ImageMagick.MagickReadSettings", true) };
                tool.FromBytes = image.GetConstructor(new[] { typeof(byte[]) });
                tool.FromRaw = image.GetConstructors().First(c =>
                {
                    var p = c.GetParameters();
                    return p.Length == 2 && p[0].ParameterType == typeof(byte[]) && p[1].ParameterType.IsAssignableFrom(tool.Read);
                });
                var format = tool.Read.GetProperty("Format").PropertyType;
                tool.WebP = Enum.Parse(format, "WebP");
                tool.Bgra = Enum.Parse(format, "Bgra");
                tool.Write = image.GetMethod("ToByteArray", new[] { format });
                tool.Quality = image.GetProperty("Quality");
                tool.Width = image.GetProperty("Width");
                tool.Height = image.GetProperty("Height");
                tool.Define = tool.Read.GetMethod("SetDefine", new[] { format, typeof(string), typeof(string) });
                magick = tool;
                Util.Log("WebP: using " + library.GetName().Name + " " + library.GetName().Version);
                return magick;
            }
        }

        /// <summary>Numbers are int in older versions of the library and uint in newer ones.</summary>
        private static object As(Type type, int number)
        {
            return Convert.ChangeType(number, Nullable.GetUnderlyingType(type) ?? type);
        }

        private static void Set(object target, string name, int number)
        {
            var property = target.GetType().GetProperty(name);
            property.SetValue(target, As(property.PropertyType, number), null);
        }

        /// <summary>Errors inside a call by name arrive wrapped; the real one says more.</summary>
        private static T Plain<T>(Func<T> work)
        {
            try
            {
                return work();
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException(ex.InnerException == null ? ex.Message : ex.InnerException.Message, ex.InnerException ?? ex);
            }
        }

        public static byte[] Encode(Pixels picture, bool lossless = false)
        {
            if (picture.Width > LongestSide || picture.Height > LongestSide)
            {
                throw new NotSupportedException("too large for WebP");
            }

            var tool = Tool();
            return Plain(() =>
            {
                var read = Activator.CreateInstance(tool.Read);
                Set(read, "Width", picture.Width);
                Set(read, "Height", picture.Height);
                Set(read, "Depth", 8);
                tool.Read.GetProperty("Format").SetValue(read, tool.Bgra, null);
                if (tool.Define != null)
                {
                    tool.Define.Invoke(read, new[] { tool.WebP, "method", "6" }); // slower, smaller files
                    tool.Define.Invoke(read, new[] { tool.WebP, "alpha-quality", "100" });
                    if (lossless)
                    {
                        tool.Define.Invoke(read, new[] { tool.WebP, "lossless", "true" });
                    }
                }

                using (var image = (IDisposable)tool.FromRaw.Invoke(new[] { picture.Data, read }))
                {
                    tool.Quality.SetValue(image, As(tool.Quality.PropertyType, Quality), null);
                    var made = (byte[])tool.Write.Invoke(image, new[] { tool.WebP });
                    if (!Is(made))
                    {
                        throw new InvalidOperationException("the library didn't make a WebP picture");
                    }

                    return made;
                }
            });
        }

        public static Pixels Decode(byte[] bytes)
        {
            var tool = Tool();
            return Plain(() =>
            {
                using (var image = (IDisposable)tool.FromBytes.Invoke(new object[] { bytes }))
                {
                    var result = new Pixels(Convert.ToInt32(tool.Width.GetValue(image, null)), Convert.ToInt32(tool.Height.GetValue(image, null)));
                    var raw = (byte[])tool.Write.Invoke(image, new[] { tool.Bgra });
                    if (raw.Length != result.Data.Length)
                    {
                        throw new InvalidOperationException("the library gave " + raw.Length + " bytes for " + result.Width + " x " + result.Height);
                    }

                    Buffer.BlockCopy(raw, 0, result.Data, 0, raw.Length);
                    return result;
                }
            });
        }

        // ------------------------------------------------------------ one picture

        public class Made
        {
            public byte[] Bytes;
            public double Difference; // 0..100
            public bool Lossless;     // an exact copy, because compressing spoiled the border
        }

        /// <summary>
        /// The picture as WebP, read back and compared. Bordered: it has the Toolkit's border, which is drawn again in pure black so
        /// it still counts as one afterwards. Throws when the result isn't good.
        /// </summary>
        public static Made Try(Pixels picture, bool bordered, bool round)
        {
            var source = bordered ? BorderPixels.Blacken(picture, round) : picture;
            var made = new Made { Bytes = Encode(source) };
            var back = Decode(made.Bytes);
            if (back.Width != picture.Width || back.Height != picture.Height)
            {
                throw new InvalidOperationException("it came back in another size");
            }

            if (bordered && BorderPixels.Inspect(back, round) != BorderState.Done)
            {
                // strong red or blue beside the border bleeds into it at any quality; an exact copy is larger, but still smaller than a PNG
                made.Bytes = Encode(source, true);
                made.Lossless = true;
                back = Decode(made.Bytes);
            }

            if (bordered && BorderPixels.Inspect(back, round) != BorderState.Done)
            {
                throw new InvalidOperationException("its border didn't come through");
            }

            made.Difference = Difference(picture, back);
            return made;
        }

        /// <summary>How far apart two pictures of the same size are on average, in percent. See-through parts don't count.</summary>
        public static double Difference(Pixels a, Pixels b)
        {
            long total = 0;
            var pa = a.Data;
            var pb = b.Data;
            for (var i = 0; i < pa.Length; i += 4)
            {
                var alphaA = pa[i + 3];
                var alphaB = pb[i + 3];
                total += Math.Abs(pa[i] * alphaA - pb[i] * alphaB) + Math.Abs(pa[i + 1] * alphaA - pb[i + 1] * alphaB) + Math.Abs(pa[i + 2] * alphaA - pb[i + 2] * alphaB);
            }

            return total * 100.0 / (255.0 * 255.0 * 3 * a.Width * a.Height);
        }
    }
}
