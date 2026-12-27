using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayniteToolkit
{
    /// <summary>Pictures pasted (Ctrl+V) or dropped from a folder or a web browser, and the "Search the Web" button.</summary>
    internal static class ImageInput
    {
        private static readonly string[] PictureTypes = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".ico" };

        /// <summary>A picture taken in: the file it was saved to, or what went wrong.</summary>
        public class Taken
        {
            public string File;
            public string Problem;
        }

        /// <summary>Saves whatever picture "data" holds into "folder". Prefers the original file or web address over a copied bitmap, which loses see-through parts.</summary>
        public static async Task<Taken> Take(IDataObject data, string folder)
        {
            if (data == null)
            {
                return new Taken { Problem = "There's nothing to paste." };
            }

            // a file from Explorer
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = data.GetData(DataFormats.FileDrop) as string[];
                var file = files == null ? null : files.FirstOrDefault(f => PictureTypes.Contains((Path.GetExtension(f) ?? string.Empty).ToLowerInvariant()));
                if (file != null)
                {
                    return new Taken { File = file };
                }
            }

            // a web page: the picture's own address, from the HTML a browser hands over, else its plain-text link
            var url = AddressIn(data);
            if (url != null)
            {
                var fromWeb = await FromAddress(url, folder);
                if (fromWeb.File != null)
                {
                    return fromWeb;
                }

                var copied = FromBitmap(data, folder);
                return copied ?? fromWeb;
            }

            return FromBitmap(data, folder) ?? new Taken { Problem = "There's no picture there. Copy the picture itself (right-click it, Copy Image) or its address." };
        }

        private static string AddressIn(IDataObject data)
        {
            try
            {
                if (data.GetDataPresent(DataFormats.Html))
                {
                    var html = data.GetData(DataFormats.Html) as string;
                    if (!string.IsNullOrEmpty(html))
                    {
                        var src = Regex.Match(html, @"<img[^>]*?\ssrc\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                        if (src.Success)
                        {
                            var address = System.Net.WebUtility.HtmlDecode(src.Groups[1].Value.Trim());
                            if (address.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                            {
                                return address;
                            }

                            // a relative address is resolved against the page it was copied from
                            var page = Regex.Match(html, @"SourceURL:(\S+)");
                            Uri absolute;
                            if (Uri.TryCreate(address, UriKind.Absolute, out absolute) ||
                                (page.Success && Uri.TryCreate(new Uri(page.Groups[1].Value), address, out absolute)))
                            {
                                if (absolute.Scheme == "http" || absolute.Scheme == "https")
                                {
                                    return absolute.ToString();
                                }
                            }
                        }
                    }
                }

                foreach (var format in new[] { "UniformResourceLocatorW", "UniformResourceLocator", DataFormats.UnicodeText, DataFormats.Text })
                {
                    if (!data.GetDataPresent(format))
                    {
                        continue;
                    }

                    var value = data.GetData(format);
                    string text = value as string;
                    var stream = value as MemoryStream;
                    if (text == null && stream != null)
                    {
                        var bytes = stream.ToArray();
                        text = format.EndsWith("W") ? System.Text.Encoding.Unicode.GetString(bytes) : System.Text.Encoding.Default.GetString(bytes);
                    }

                    text = (text ?? string.Empty).Trim().Trim('\0').Trim();
                    if (Util.IsUrl(text) && !text.Contains(" ") && !text.Contains("\n"))
                    {
                        return text;
                    }
                }
            }
            catch (Exception)
            {
                // some programs put things on the clipboard that can't be read
            }

            return null;
        }

        private static async Task<Taken> FromAddress(string url, string folder)
        {
            byte[] bytes;
            var inline = Regex.Match(url, @"^data:image/[a-z+.-]+;base64,(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (inline.Success)
            {
                try
                {
                    bytes = Convert.FromBase64String(inline.Groups[1].Value);
                }
                catch (Exception)
                {
                    bytes = null;
                }
            }
            else
            {
                bytes = await ImageSources.Download(url);
            }

            if (bytes == null)
            {
                return new Taken { Problem = "That picture couldn't be downloaded. Try saving it to a file and dropping the file in." };
            }

            if (ImageSize.Read(bytes) == null)
            {
                return new Taken { Problem = "That address is a web page, not a picture. Right-click the picture itself and copy it, or copy its image address." };
            }

            return new Taken { File = Save(bytes, folder) };
        }

        private static Taken FromBitmap(IDataObject data, string folder)
        {
            try
            {
                // some programs (Firefox, image editors) offer the PNG itself, see-through parts and all
                foreach (var format in new[] { "PNG", "image/png" })
                {
                    if (data.GetDataPresent(format))
                    {
                        var stream = data.GetData(format) as MemoryStream;
                        if (stream != null && stream.Length > 0)
                        {
                            return new Taken { File = Save(stream.ToArray(), folder) };
                        }
                    }
                }

                if (data.GetDataPresent(DataFormats.Bitmap))
                {
                    var bitmap = data.GetData(DataFormats.Bitmap) as BitmapSource;
                    if (bitmap != null)
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using (var memory = new MemoryStream())
                        {
                            encoder.Save(memory);
                            return new Taken { File = Save(memory.ToArray(), folder) };
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return new Taken { Problem = "That picture couldn't be read: " + ex.Message };
            }

            return null;
        }

        private static string Save(byte[] bytes, string folder)
        {
            Directory.CreateDirectory(folder);
            var ext = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50 ? ".png"
                : bytes.Length > 12 && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P' ? ".webp"
                : bytes.Length > 3 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F' ? ".gif"
                : ".jpg";
            var path = Util.FreePath(folder, "Pasted", ext);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        /// <summary>
        /// Lets pictures be dropped on "area". "use" gets the saved file; "problem" gets a message when nothing usable was dropped.
        /// </summary>
        public static void AllowDrop(FrameworkElement area, string folder, Action<string> use, Action<string> problem)
        {
            area.AllowDrop = true;
            var panel = area as Panel;
            if (panel != null && panel.Background == null)
            {
                panel.Background = Brushes.Transparent; // an empty background doesn't catch drops
            }

            var border = area as Border;
            if (border != null && border.Background == null)
            {
                border.Background = Brushes.Transparent;
            }

            area.DragOver += (s, e) =>
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            };
            area.Drop += async (s, e) =>
            {
                e.Handled = true;
                await Deliver(e.Data, folder, use, problem);
            };
        }

        /// <summary>Ctrl+V anywhere in the window that holds "element" (except while typing in a text box).</summary>
        public static void AllowPaste(FrameworkElement element, string folder, Action<string> use, Action<string> problem)
        {
            Window hooked = null;
            KeyEventHandler handler = async (s, e) =>
            {
                if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) == 0 || Keyboard.FocusedElement is TextBox)
                {
                    return;
                }

                e.Handled = true;
                await PasteNow(folder, use, problem);
            };
            element.Loaded += delegate
            {
                var window = Window.GetWindow(element);
                if (window != null && window != hooked)
                {
                    hooked = window;
                    window.PreviewKeyDown += handler;
                }
            };
        }

        /// <summary>Takes the picture on the clipboard, as Ctrl+V does.</summary>
        public static async Task PasteNow(string folder, Action<string> use, Action<string> problem)
        {
            IDataObject data;
            try
            {
                data = Clipboard.GetDataObject();
            }
            catch (Exception)
            {
                data = null; // another program is holding the clipboard
            }

            await Deliver(data, folder, use, problem);
        }

        private static async Task Deliver(IDataObject data, string folder, Action<string> use, Action<string> problem)
        {
            try
            {
                var taken = await Take(data, folder);
                if (taken.File != null)
                {
                    use(taken.File);
                }
                else if (problem != null)
                {
                    problem(taken.Problem);
                }
            }
            catch (Exception ex)
            {
                Util.Log("Paste or drop failed: " + ex.Message);
                if (problem != null)
                {
                    problem("That picture couldn't be used: " + ex.Message);
                }
            }
        }

        // ------------------------------------------------------------ search the web

        /// <summary>Opens an image search for the game in the web browser: large pictures, with words that suit the kind of picture.</summary>
        public static void SearchWeb(string name, ImageKind kind)
        {
            var words = kind == ImageKind.Logo ? "logo transparent png"
                : kind == ImageKind.Cover ? "cover art"
                : kind == ImageKind.Icon ? "key art"
                : "wallpaper";
            var query = "\"" + ImageParsing.CleanName(name) + "\" " + words;
            var url = "https://www.google.com/search?tbm=isch&q=" + Uri.EscapeDataString(query) +
                      (kind == ImageKind.Logo ? string.Empty : "&tbs=isz:l");
            try
            {
                Process.Start(url);
            }
            catch (Exception ex)
            {
                Util.Log("Couldn't open the browser: " + ex.Message);
            }
        }

        /// <summary>A "Search the Web" button for the name in "name" (or the game's), and a picture kind given when clicked.</summary>
        public static Button WebButton(Func<string> name, Func<ImageKind> kind)
        {
            var button = new Button { Content = "Search the Web", Padding = new Thickness(12, 4, 12, 4) };
            button.ToolTip = "Opens a Google image search for large pictures of this game in your browser. Copy or drag a picture you like back here.";
            button.Click += delegate { SearchWeb(name(), kind()); };
            return button;
        }
    }
}
