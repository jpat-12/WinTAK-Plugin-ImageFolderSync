using System;
using System.Globalization;
using System.Text;

namespace ImageFolderSync.Services
{
    /// <summary>GPS position and capture time read from an EXIF (TIFF) block.</summary>
    public sealed class ExifInfo
    {
        public double? Latitude    { get; set; }
        public double? Longitude   { get; set; }
        public double  AltitudeHae { get; set; }

        /// <summary>DateTimeOriginal as UTC, or null when the photo has none.</summary>
        public DateTime? CapturedAtUtc { get; set; }

        /// <summary>How to turn the picture for viewing, 1 to 8 as EXIF defines it (1 = as stored).</summary>
        public int Orientation { get; set; } = 1;

        public bool HasGps => Latitude.HasValue && Longitude.HasValue;
    }

    /// <summary>
    /// Minimal, dependency-free reader for the parts of an EXIF block this plugin uses:
    /// the GPS IFD (tags 1-6) and DateTimeOriginal / OffsetTimeOriginal from the Exif IFD.
    /// Input is the TIFF structure itself (starting at "II*\0" or "MM\0*"), as stored in a
    /// JPEG APP1 segment after "Exif\0\0" or in a HEIF "Exif" item after its header offset.
    /// Never throws on malformed input; returns null instead.
    /// </summary>
    public static class TiffExifParser
    {
        private const ushort TagOrientation         = 0x0112;
        private const ushort TagExifIfd             = 0x8769;
        private const ushort TagGpsIfd              = 0x8825;
        private const ushort TagDateTimeOriginal    = 0x9003;
        private const ushort TagOffsetTimeOriginal  = 0x9011;

        private const ushort GpsLatRef = 1, GpsLat = 2, GpsLonRef = 3, GpsLon = 4,
                             GpsAltRef = 5, GpsAlt = 6;

        // Bounds the IFD walk so a corrupt file cannot make us loop for long.
        private const int MaxEntriesPerIfd = 1000;

        /// <summary>
        /// Parses a TIFF/EXIF block. <paramref name="assumedLocalZone"/> converts a
        /// DateTimeOriginal that carries no OffsetTimeOriginal to UTC (defaults to the
        /// machine's local zone: phone photos store wall-clock time).
        /// </summary>
        public static ExifInfo Parse(byte[] tiff, TimeZoneInfo assumedLocalZone = null)
        {
            if (tiff == null) return null;
            return Parse(tiff, 0, tiff.Length, assumedLocalZone);
        }

        public static ExifInfo Parse(byte[] buf, int start, int length, TimeZoneInfo assumedLocalZone = null)
        {
            try
            {
                var r = new Reader(buf, start, length);
                if (!r.ReadHeader(out uint ifd0)) return null;

                var info = new ExifInfo();

                uint gpsIfd = 0, exifIfd = 0;
                r.WalkIfd(ifd0, (tag, type, count, valueOffset) =>
                {
                    if (tag == TagGpsIfd)  gpsIfd  = r.ScalarAsUInt(type, valueOffset);
                    if (tag == TagExifIfd) exifIfd = r.ScalarAsUInt(type, valueOffset);
                    if (tag == TagOrientation)
                    {
                        uint value = r.ScalarAsUInt(type, valueOffset);
                        if (value >= 1 && value <= 8) info.Orientation = (int)value;
                    }
                });

                if (gpsIfd != 0) ReadGps(r, gpsIfd, info);
                if (exifIfd != 0) ReadCaptureTime(r, exifIfd, info, assumedLocalZone ?? TimeZoneInfo.Local);

                return info;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Parses an EXIF DateTimeOriginal ("yyyy:MM:dd HH:mm:ss") and optional
        /// OffsetTimeOriginal ("+hh:mm") into UTC.
        /// </summary>
        public static DateTime? ParseExifDateTime(string value, string offset, TimeZoneInfo assumedLocalZone)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim().TrimEnd('\0');
            if (!DateTime.TryParseExact(value, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var local))
                return null;

            if (!string.IsNullOrWhiteSpace(offset))
            {
                offset = offset.Trim().TrimEnd('\0');
                if (TimeSpan.TryParseExact(offset.TrimStart('+', '-'), @"hh\:mm",
                        CultureInfo.InvariantCulture, out var span))
                {
                    if (offset.StartsWith("-", StringComparison.Ordinal)) span = span.Negate();
                    return DateTime.SpecifyKind(local - span, DateTimeKind.Utc);
                }
            }

            try
            {
                return TimeZoneInfo.ConvertTimeToUtc(
                    DateTime.SpecifyKind(local, DateTimeKind.Unspecified),
                    assumedLocalZone ?? TimeZoneInfo.Local);
            }
            catch (ArgumentException)
            {
                // Wall-clock time skipped by a DST change: treat it as standard time.
                var zone = assumedLocalZone ?? TimeZoneInfo.Local;
                return DateTime.SpecifyKind(local - zone.BaseUtcOffset, DateTimeKind.Utc);
            }
        }

        // ── GPS ────────────────────────────────────────────────────────────────

        private static void ReadGps(Reader r, uint ifd, ExifInfo info)
        {
            string latRef = null, lonRef = null;
            double? lat = null, lon = null, alt = null;
            byte altRef = 0;

            r.WalkIfd(ifd, (tag, type, count, valueOffset) =>
            {
                switch (tag)
                {
                    case GpsLatRef: latRef = r.ReadAscii(type, count, valueOffset); break;
                    case GpsLonRef: lonRef = r.ReadAscii(type, count, valueOffset); break;
                    case GpsLat:    lat    = r.ReadDms(type, count, valueOffset);   break;
                    case GpsLon:    lon    = r.ReadDms(type, count, valueOffset);   break;
                    case GpsAltRef: altRef = (byte)r.ScalarAsUInt(type, valueOffset); break;
                    case GpsAlt:    alt    = r.ReadRational(type, count, valueOffset); break;
                }
            });

            if (lat == null || lon == null) return;

            double latitude  = lat.Value * (IsNegativeRef(latRef) ? -1 : 1);
            double longitude = lon.Value * (IsNegativeRef(lonRef) ? -1 : 1);

            // Same validity rules as the WIC path in ExifGpsReader (JPEG/PNG/TIFF).
            if (latitude == 0 && longitude == 0) return;
            if (Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180) return;

            info.Latitude  = latitude;
            info.Longitude = longitude;
            if (alt.HasValue) info.AltitudeHae = altRef == 1 ? -alt.Value : alt.Value;
        }

        private static void ReadCaptureTime(Reader r, uint ifd, ExifInfo info, TimeZoneInfo zone)
        {
            string dt = null, off = null;
            r.WalkIfd(ifd, (tag, type, count, valueOffset) =>
            {
                if (tag == TagDateTimeOriginal)   dt  = r.ReadAscii(type, count, valueOffset);
                if (tag == TagOffsetTimeOriginal) off = r.ReadAscii(type, count, valueOffset);
            });
            info.CapturedAtUtc = ParseExifDateTime(dt, off, zone);
        }

        internal static bool IsNegativeRef(string refValue)
        {
            if (string.IsNullOrWhiteSpace(refValue)) return false;
            char c = char.ToUpperInvariant(refValue.Trim()[0]);
            return c == 'S' || c == 'W';
        }

        // ── Low-level TIFF reader ───────────────────────────────────────────────

        private sealed class Reader
        {
            private const ushort TypeByte = 1, TypeAscii = 2, TypeShort = 3, TypeLong = 4, TypeRational = 5;

            private readonly byte[] _buf;
            private readonly int _start;
            private readonly int _length;
            private bool _littleEndian;

            public Reader(byte[] buf, int start, int length)
            {
                if (start < 0 || length < 0 || start + length > buf.Length)
                    throw new ArgumentOutOfRangeException(nameof(length));
                _buf = buf; _start = start; _length = length;
            }

            public bool ReadHeader(out uint ifd0)
            {
                ifd0 = 0;
                if (_length < 8) return false;
                if (_buf[_start] == 'I' && _buf[_start + 1] == 'I') _littleEndian = true;
                else if (_buf[_start] == 'M' && _buf[_start + 1] == 'M') _littleEndian = false;
                else return false;
                if (U16(2) != 42) return false;
                ifd0 = U32(4);
                return ifd0 >= 8 && ifd0 < _length;
            }

            public delegate void EntryHandler(ushort tag, ushort type, uint count, int valueFieldOffset);

            public void WalkIfd(uint ifdOffset, EntryHandler handler)
            {
                if (ifdOffset + 2 > _length) return;
                int n = U16((int)ifdOffset);
                if (n > MaxEntriesPerIfd) return;
                for (int i = 0; i < n; i++)
                {
                    int e = (int)ifdOffset + 2 + i * 12;
                    if (e + 12 > _length) return;
                    handler(U16(e), U16(e + 2), U32(e + 4), e + 8);
                }
            }

            /// <summary>Value of a SHORT or LONG stored inline in the entry's 4-byte field.</summary>
            public uint ScalarAsUInt(ushort type, int valueField)
            {
                switch (type)
                {
                    case TypeByte:  return _buf[_start + valueField];
                    case TypeShort: return U16(valueField);
                    case TypeLong:  return U32(valueField);
                    default:        return 0;
                }
            }

            public string ReadAscii(ushort type, uint count, int valueField)
            {
                if (type != TypeAscii || count == 0 || count > 256) return null;
                int at = count <= 4 ? valueField : (int)U32(valueField);
                if (at < 0 || at + count > _length) return null;
                var s = Encoding.ASCII.GetString(_buf, _start + at, (int)count);
                int nul = s.IndexOf('\0');
                return nul >= 0 ? s.Substring(0, nul) : s;
            }

            public double? ReadRational(ushort type, uint count, int valueField)
            {
                if (type != TypeRational || count < 1) return null;
                int at = (int)U32(valueField);
                if (at < 0 || at + 8 > _length) return null;
                return Rational(at);
            }

            public double? ReadDms(ushort type, uint count, int valueField)
            {
                if (type != TypeRational || count != 3) return null;
                int at = (int)U32(valueField);
                if (at < 0 || at + 24 > _length) return null;
                double? d = Rational(at), m = Rational(at + 8), s = Rational(at + 16);
                if (d == null || m == null || s == null) return null;
                return d.Value + m.Value / 60.0 + s.Value / 3600.0;
            }

            private double? Rational(int at)
            {
                uint num = U32(at), den = U32(at + 4);
                if (den == 0) return null;
                return (double)num / den;
            }

            private ushort U16(int at)
            {
                if (at < 0 || at + 2 > _length) throw new IndexOutOfRangeException();
                int p = _start + at;
                return _littleEndian
                    ? (ushort)(_buf[p] | _buf[p + 1] << 8)
                    : (ushort)(_buf[p] << 8 | _buf[p + 1]);
            }

            private uint U32(int at)
            {
                if (at < 0 || at + 4 > _length) throw new IndexOutOfRangeException();
                int p = _start + at;
                return _littleEndian
                    ? (uint)(_buf[p] | _buf[p + 1] << 8 | _buf[p + 2] << 16 | _buf[p + 3] << 24)
                    : (uint)(_buf[p] << 24 | _buf[p + 1] << 16 | _buf[p + 2] << 8 | _buf[p + 3]);
            }
        }
    }
}
