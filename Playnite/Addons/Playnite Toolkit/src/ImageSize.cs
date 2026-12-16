using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace PlayniteToolkit
{
    /// <summary>A picture's width and height from the first bytes of its file, so the size can be shown without downloading it all.</summary>
    internal static class ImageSize
    {
        private static readonly HttpClient client = NewClient();

        private static HttpClient NewClient()
        {
            var c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(20);
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) PlayniteToolkit");
            return c;
        }

        /// <summary>Width and height read from the start of the file at "url"; null if it can't be told.</summary>
        public static async Task<int[]> Probe(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return null;
            }

            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("Range", "bytes=0-65535");
                using (request)
                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        return null;
                    }

                    using (var stream = await response.Content.ReadAsStreamAsync())
                    {
                        // a site that ignores the range sends the whole file: stop reading at 64 KB
                        var buffer = new byte[65536];
                        var total = 0;
                        while (total < buffer.Length)
                        {
                            var n = await stream.ReadAsync(buffer, total, buffer.Length - total);
                            if (n <= 0)
                            {
                                break;
                            }

                            total += n;
                            var found = Read(buffer, total);
                            if (found != null)
                            {
                                return found;
                            }
                        }

                        return Read(buffer, total);
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static int Big16(byte[] b, int i)
        {
            return (b[i] << 8) | b[i + 1];
        }

        private static int Big32(byte[] b, int i)
        {
            return (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
        }

        private static int Little16(byte[] b, int i)
        {
            return b[i] | (b[i + 1] << 8);
        }

        /// <summary>Width and height from the first "length" bytes of a PNG, JPG, GIF, BMP or WebP file; null if not there yet.</summary>
        public static int[] Read(byte[] b, int length)
        {
            if (b == null || length < 26)
            {
                return null;
            }

            // PNG: the IHDR chunk comes first
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
            {
                return new[] { Big32(b, 16), Big32(b, 20) };
            }

            // GIF
            if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F')
            {
                return new[] { Little16(b, 6), Little16(b, 8) };
            }

            // BMP
            if (b[0] == 'B' && b[1] == 'M')
            {
                return new[] { BitConverter.ToInt32(b, 18), Math.Abs(BitConverter.ToInt32(b, 22)) };
            }

            // WebP: lossy (VP8), lossless (VP8L) or extended (VP8X)
            if (length >= 30 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
            {
                if (b[12] == 'V' && b[13] == 'P' && b[14] == '8')
                {
                    if (b[15] == ' ')
                    {
                        return new[] { Little16(b, 26) & 0x3FFF, Little16(b, 28) & 0x3FFF };
                    }

                    if (b[15] == 'L')
                    {
                        var bits = b[21] | (b[22] << 8) | (b[23] << 16) | (b[24] << 24);
                        return new[] { (bits & 0x3FFF) + 1, ((bits >> 14) & 0x3FFF) + 1 };
                    }

                    if (b[15] == 'X')
                    {
                        return new[] { (b[24] | (b[25] << 8) | (b[26] << 16)) + 1, (b[27] | (b[28] << 8) | (b[29] << 16)) + 1 };
                    }
                }

                return null;
            }

            // JPG: walk the markers to the frame header (SOF0 to SOF15, except DHT, JPG and DAC)
            if (b[0] == 0xFF && b[1] == 0xD8)
            {
                var i = 2;
                while (i + 9 < length)
                {
                    if (b[i] != 0xFF)
                    {
                        return null;
                    }

                    var marker = b[i + 1];
                    if (marker == 0xFF)
                    {
                        i++;
                        continue;
                    }

                    if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                    {
                        return new[] { Big16(b, i + 7), Big16(b, i + 5) };
                    }

                    if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0x01)
                    {
                        i += 2;
                        continue;
                    }

                    i += 2 + Big16(b, i + 2);
                }
            }

            return null;
        }

        /// <summary>Width and height of a whole downloaded file; null if it isn't a picture this knows.</summary>
        public static int[] Read(byte[] bytes)
        {
            return bytes == null ? null : Read(bytes, bytes.Length);
        }

        /// <summary>"1920 x 620".</summary>
        public static string Text(int width, int height)
        {
            return width + " x " + height;
        }

        /// <summary>True when the largest crop of the target's shape is clearly smaller than the target, so it would be stretched and blurry.</summary>
        public static bool TooSmall(int width, int height, int targetWidth, int targetHeight)
        {
            if (width <= 0 || height <= 0 || targetWidth <= 0 || targetHeight <= 0)
            {
                return false;
            }

            var aspect = targetWidth / (double)targetHeight;
            var cropWidth = Math.Min(width, height * aspect);
            return cropWidth < targetWidth * 0.9;
        }
    }
}
