using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Copies a watched photo into a marker's WinTAK attachments folder.
    ///
    /// HEIC/HEIF photos are converted to JPEG when Windows can decode them (the free
    /// "HEIF Image Extensions" + "HEVC Video Extensions" from the Microsoft Store), because
    /// WinTAK's attachment viewer and most ATAK/iTAK receivers cannot show HEIC. When Windows
    /// has no HEIF decoder the original file is copied unchanged, as before.
    /// </summary>
    public static class AttachmentWriter
    {
        private const int JpegQuality = 90;

        /// <summary>
        /// Writes the attachment for <paramref name="sourcePath"/> into <paramref name="attachDir"/>
        /// (created if needed) and returns its path. Existing files are left as they are.
        /// </summary>
        public static string WriteAttachment(string sourcePath, string attachDir)
        {
            Directory.CreateDirectory(attachDir);
            var fileName = Path.GetFileName(sourcePath);

            if (HeifExifReader.IsHeifExtension(sourcePath))
            {
                var jpegPath = Path.Combine(attachDir, Path.GetFileNameWithoutExtension(fileName) + ".jpg");
                if (File.Exists(jpegPath)) return jpegPath;
                if (TryConvertToJpeg(sourcePath, jpegPath)) return jpegPath;
            }

            var copyPath = Path.Combine(attachDir, fileName);
            if (!File.Exists(copyPath))
                File.Copy(sourcePath, copyPath, overwrite: false);
            return copyPath;
        }

        private static bool TryConvertToJpeg(string sourcePath, string jpegPath)
        {
            var tmp = jpegPath + ".tmp";
            try
            {
                BitmapFrame frame;
                using (var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var decoder = BitmapDecoder.Create(
                        input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    if (decoder.Frames.Count == 0) return false;
                    frame = decoder.Frames[0];
                }

                var encoder = new JpegBitmapEncoder { QualityLevel = JpegQuality };
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using (var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    encoder.Save(output);

                File.Move(tmp, jpegPath);
                return true;
            }
            catch (Exception)
            {
                // No HEIF codec installed (NotSupportedException / COMException), or a bad file.
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
                return false;
            }
        }
    }
}
