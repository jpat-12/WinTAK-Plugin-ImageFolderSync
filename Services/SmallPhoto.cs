using System;
using System.IO;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// The small copy of a photo that travels to other users inside the marker's CoT, as a
    /// base64 <c>&lt;image mime="image/jpeg"&gt;</c> detail. ATAK saves such an image as the
    /// marker's attachment (its public ImageDetailHandler).
    ///
    /// The size limit matters: TAK messages are limited to 64 KB. TAK Server's public source
    /// turns a larger one into a file download instead of a marker, and base64 adds a third.
    /// Free of WPF and WinTAK types so it can be unit tested on any OS.
    /// </summary>
    public static class SmallPhoto
    {
        public const string DetailName = "image";
        public const string MimeType   = "image/jpeg";

        /// <summary>Largest JPEG that is sent. As base64 this is 40 KB, well under the 64 KB limit.</summary>
        public const int MaxBytes = 30 * 1024;

        // Longest side in pixels and JPEG quality, best first.
        private static readonly int[][] Attempts =
        {
            new[] { 640, 70 }, new[] { 640, 55 }, new[] { 640, 40 },
            new[] { 480, 45 }, new[] { 480, 30 },
            new[] { 320, 40 }, new[] { 320, 25 },
        };

        /// <summary>
        /// Calls <paramref name="encode"/> (longest side, quality) with smaller and smaller settings
        /// until the JPEG fits <see cref="MaxBytes"/>. Returns it without metadata, or null.
        /// </summary>
        public static byte[] Build(Func<int, int, byte[]> encode)
        {
            foreach (var attempt in Attempts)
            {
                var jpeg = StripMetadata(encode(attempt[0], attempt[1]));
                if (jpeg != null && jpeg.Length <= MaxBytes) return jpeg;
            }
            return null;
        }

        /// <summary>The factor that makes the longest side fit; never above 1, so nothing is enlarged.</summary>
        public static double Scale(int width, int height, int maxSide) =>
            Math.Min(1.0, (double)maxSide / Math.Max(1, Math.Max(width, height)));

        /// <summary>
        /// Copies a JPEG without its metadata: EXIF (position, time, camera, serial numbers), XMP, IPTC,
        /// embedded thumbnails and comments. Only JFIF (APP0) and Adobe (APP14), which say how to
        /// read the pixels, are kept. Returns null if the data isn't a whole JPEG.
        /// </summary>
        public static byte[] StripMetadata(byte[] jpeg)
        {
            if (jpeg == null || jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return null;

            using (var output = new MemoryStream(jpeg.Length))
            {
                output.Write(jpeg, 0, 2);
                int at = 2;
                while (at + 4 <= jpeg.Length)
                {
                    if (jpeg[at] != 0xFF) return null;
                    byte marker = jpeg[at + 1];
                    if (marker == 0xFF) { at++; continue; }        // fill byte
                    int size = 2 + (jpeg[at + 2] << 8 | jpeg[at + 3]);
                    if (size < 4 || at + size > jpeg.Length) return null;

                    if (marker == 0xDA)
                    {
                        // Picture data runs to the end marker. Cameras can put more after it.
                        int end = EndOfImage(jpeg, at + size);
                        if (end < 0) return null;
                        output.Write(jpeg, at, end - at);
                        return output.ToArray();
                    }

                    bool isApp = marker >= 0xE0 && marker <= 0xEF;
                    bool isComment = marker == 0xFE;
                    if (!isComment && (!isApp || marker == 0xE0 && IsJfif(jpeg, at) || marker == 0xEE))
                        output.Write(jpeg, at, size);
                    at += size;
                }
                return null;
            }
        }

        private static bool IsJfif(byte[] b, int at) =>
            at + 9 <= b.Length && b[at + 4] == 'J' && b[at + 5] == 'F' && b[at + 6] == 'I' && b[at + 7] == 'F' && b[at + 8] == 0;

        // Inside picture data 0xFF is always followed by 0x00 or a restart marker, so FF D9 is the end.
        private static int EndOfImage(byte[] b, int from)
        {
            for (int i = from; i + 1 < b.Length; i++)
                if (b[i] == 0xFF && b[i + 1] == 0xD9) return i + 2;
            return -1;
        }
    }
}
