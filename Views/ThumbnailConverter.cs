using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageFolderSync.Views
{
    /// <summary>
    /// Turns an image file path into a small, frozen thumbnail for the dock pane's strip.
    /// Decodes at thumbnail size (WIC scales JPEGs while decoding, so this stays cheap) and
    /// keeps a bounded cache. Returns null when Windows cannot decode the file (e.g. HEIC
    /// without the Microsoft HEIF extension); the XAML shows a text placeholder instead.
    /// </summary>
    public sealed class ThumbnailConverter : IValueConverter
    {
        public int DecodeHeight { get; set; } = 72;

        private const int MaxCached = 300;

        // Keyed by path + last-write time so an edited photo gets a fresh thumbnail.
        private static readonly Dictionary<string, ImageSource> Cache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> CacheOrder = new Queue<string>();
        private static readonly object CacheLock = new object();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var path = value as string;
            if (string.IsNullOrEmpty(path)) return null;

            string key;
            try { key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks; }
            catch { return null; }

            lock (CacheLock)
                if (Cache.TryGetValue(key, out var cached)) return cached;

            var thumb = Load(path, DecodeHeight);

            lock (CacheLock)
            {
                if (!Cache.ContainsKey(key))
                {
                    Cache[key] = thumb;
                    CacheOrder.Enqueue(key);
                    while (CacheOrder.Count > MaxCached)
                        Cache.Remove(CacheOrder.Dequeue());
                }
            }
            return thumb;
        }

        private static ImageSource Load(string path, int decodeHeight)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;   // read now so the file is not held open
                    img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    img.DecodePixelHeight = decodeHeight;
                    img.StreamSource = stream;
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
            }
            catch
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
