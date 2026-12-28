using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace PlayniteToolkit
{
    /// <summary>What the picture strip and the suggestions share: target sizes and thumbnails. (The old picker window was here until 8.0.)</summary>
    internal static class ImagePicker
    {
        /// <summary>The size a picture of this kind ends up as; a smaller one gets stretched. Logos have none.</summary>
        public static int[] DefaultTarget(ImageKind kind)
        {
            switch (kind)
            {
                case ImageKind.Icon: return new[] { 460, 215 };
                case ImageKind.Cover: return new[] { 600, 900 };
                case ImageKind.Logo: return null;
                default: return new[] { 1920, 620 };
            }
        }

        internal static BitmapSource Thumb(byte[] bytes)
        {
            if (bytes == null)
            {
                return null;
            }

            try
            {
                if (Webp.Is(bytes))
                {
                    return MediaBorders.Shrink(Webp.Decode(bytes), 480);
                }

                var image = new BitmapImage();
                using (var stream = new MemoryStream(bytes))
                {
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 480;
                    image.StreamSource = stream;
                    image.EndInit();
                }

                image.Freeze();
                return image;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
