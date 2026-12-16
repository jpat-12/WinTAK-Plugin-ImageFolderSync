using System;
using System.Windows.Media.Imaging;
using ImageFolderSync.Models;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Reads GPS EXIF metadata from JPEG/TIFF image files using WPF's BitmapMetadata.
    /// All query paths follow the EXIF/IFD spec accessible via WIC metadata providers.
    /// </summary>
    public static class ExifGpsReader
    {
        // WIC metadata query paths for GPS sub-IFD inside APP1
        private const string QueryLatRef = "/app1/ifd/gps/{uint=1}";
        private const string QueryLat    = "/app1/ifd/gps/{uint=2}";
        private const string QueryLonRef = "/app1/ifd/gps/{uint=3}";
        private const string QueryLon    = "/app1/ifd/gps/{uint=4}";
        private const string QueryAltRef = "/app1/ifd/gps/{uint=5}";
        private const string QueryAlt    = "/app1/ifd/gps/{uint=6}";

        /// <summary>
        /// Attempts to populate <see cref="ImageEntry.Latitude"/>, <see cref="ImageEntry.Longitude"/>,
        /// and <see cref="ImageEntry.AltitudeHae"/> from the file's EXIF GPS tags.
        /// Returns true when GPS coordinates were successfully extracted.
        /// </summary>
        public static bool TryReadGps(ImageEntry entry)
        {
            try
            {
                using (var stream = new System.IO.FileStream(
                    entry.FilePath,
                    System.IO.FileMode.Open,
                    System.IO.FileAccess.Read,
                    System.IO.FileShare.ReadWrite))
                {
                    var decoder = BitmapDecoder.Create(
                        stream,
                        BitmapCreateOptions.IgnoreColorProfile,
                        BitmapCacheOption.None);

                    if (decoder.Frames.Count == 0) return false;

                    var metadata = decoder.Frames[0].Metadata as BitmapMetadata;
                    if (metadata == null) return false;

                    var lat = ReadDmsRational(metadata, QueryLat);
                    var latRef = metadata.GetQuery(QueryLatRef) as string;
                    var lon = ReadDmsRational(metadata, QueryLon);
                    var lonRef = metadata.GetQuery(QueryLonRef) as string;

                    if (lat == null || lon == null) return false;

                    double latitude  = lat.Value * (IsNegativeRef(latRef) ? -1 : 1);
                    double longitude = lon.Value * (IsNegativeRef(lonRef) ? -1 : 1);

                    // Reject clearly invalid coordinates
                    if (latitude == 0 && longitude == 0) return false;
                    if (Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180) return false;

                    entry.Latitude  = latitude;
                    entry.Longitude = longitude;
                    entry.AltitudeHae = ReadAltitude(metadata);

                    return true;
                }
            }
            catch
            {
                // File locked, not a supported image, or no EXIF — treat as no GPS
                return false;
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Reads a DMS (degrees/minutes/seconds) rational triplet and converts to decimal degrees.
        /// EXIF stores these as an array of three ulong values encoded as rational numbers
        /// packed into a single ulong: high 32-bits = numerator, low 32-bits = denominator.
        /// </summary>
        private static double? ReadDmsRational(BitmapMetadata meta, string query)
        {
            var raw = meta.GetQuery(query);
            if (raw == null) return null;

            // WIC returns GPS DMS as ulong[] where each element is a packed rational
            if (raw is ulong[] rationals && rationals.Length == 3)
            {
                double degrees = RationalToDouble(rationals[0]);
                double minutes = RationalToDouble(rationals[1]);
                double seconds = RationalToDouble(rationals[2]);
                return degrees + minutes / 60.0 + seconds / 3600.0;
            }

            return null;
        }

        private static double RationalToDouble(ulong packed)
        {
            uint numerator   = (uint)(packed & 0xFFFFFFFF);
            uint denominator = (uint)(packed >> 32);
            if (denominator == 0) return 0;
            return (double)numerator / denominator;
        }

        private static double ReadAltitude(BitmapMetadata meta)
        {
            try
            {
                var altRef = meta.GetQuery(QueryAltRef);
                var altRaw = meta.GetQuery(QueryAlt);

                if (altRaw is ulong packed)
                {
                    double alt = RationalToDouble(packed);
                    // AltRef: 0 = above sea level, 1 = below sea level
                    bool belowSea = (altRef is byte b && b == 1);
                    return belowSea ? -alt : alt;
                }
            }
            catch { /* ignore */ }

            return 0;
        }

        private static bool IsNegativeRef(string refValue)
        {
            if (string.IsNullOrEmpty(refValue)) return false;
            char c = refValue.Trim().ToUpperInvariant()[0];
            return c == 'S' || c == 'W';
        }
    }
}
