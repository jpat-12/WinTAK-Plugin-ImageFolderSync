using System;
using System.IO;
using ImageFolderSync.Models;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Single entry point for reading a photo's GPS position and capture time.
    ///
    /// - HEIC/HEIF: <see cref="HeifExifReader"/> + <see cref="TiffExifParser"/> (managed; WIC can
    ///   only open HEIC when the optional Microsoft HEIF/HEVC extensions are installed).
    /// - Everything else: GPS via <see cref="ExifGpsReader"/> (WIC, unchanged); capture time from
    ///   the JPEG EXIF segment via <see cref="JpegExifReader"/>.
    /// The capture time falls back to the file's last-write time.
    /// </summary>
    public static class PhotoMetadataReader
    {
        /// <summary>
        /// Fills <see cref="ImageEntry.Latitude"/>/<see cref="ImageEntry.Longitude"/>/<see cref="ImageEntry.AltitudeHae"/>
        /// and <see cref="ImageEntry.TakenAtUtc"/>. Returns true when GPS coordinates were found.
        /// </summary>
        public static bool TryRead(ImageEntry entry)
        {
            ExifInfo info = null;
            bool isHeif = false;
            try
            {
                using (var stream = new FileStream(entry.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    isHeif = HeifExifReader.IsHeifExtension(entry.FilePath) || HeifExifReader.LooksLikeHeif(stream);
                    var tiff = isHeif
                        ? HeifExifReader.TryReadExifTiff(stream)
                        : JpegExifReader.TryReadExifTiff(stream);
                    info = TiffExifParser.Parse(tiff);
                }
            }
            catch
            {
                // File locked or gone: fall through with no metadata.
            }

            entry.TakenAtUtc = info?.CapturedAtUtc ?? FileTimeUtc(entry.FilePath);

            if (!isHeif)
                return ExifGpsReader.TryReadGps(entry);

            if (info == null || !info.HasGps) return false;
            entry.Latitude    = info.Latitude;
            entry.Longitude   = info.Longitude;
            entry.AltitudeHae = info.AltitudeHae;
            return true;
        }

        private static DateTime? FileTimeUtc(string path)
        {
            try
            {
                return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null;
            }
            catch
            {
                return null;
            }
        }
    }
}
