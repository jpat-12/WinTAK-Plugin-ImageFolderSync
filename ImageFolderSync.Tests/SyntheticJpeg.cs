using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ImageFolderSync.Tests
{
    /// <summary>
    /// Builds tiny synthetic JPEGs in memory for the tests: an 8x8 grey image with,
    /// optionally, an EXIF APP1 segment holding only a GPS IFD. No real photos are used.
    /// </summary>
    internal static class SyntheticJpeg
    {
        // 8x8 solid grey baseline JPEG (JFIF, no EXIF), 629 bytes. Generated, not a photo.
        private const string PlainGreyJpegBase64 =
            "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDABALDA4MChAODQ4SERATGCgaGBYWGDEjJR0oOjM9PDkzODdASFxOQERXRTc4UG1RV19iZ2hnPk1xeXBkeFxlZ2P/2wBDARESEhgVGC8aGi9jQjhCY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2P/wAARCAAIAAgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwAooooA/9k=";

        public static byte[] WithoutGps() => Convert.FromBase64String(PlainGreyJpegBase64);

        /// <summary>
        /// JPEG with EXIF GPS tags. Latitude/longitude are signed decimal degrees; the
        /// N/S/E/W refs are derived from the sign. Altitude is metres (negative = below
        /// sea level, AltitudeRef 1); null leaves out the altitude tags.
        /// </summary>
        public static byte[] WithGps(double latitude, double longitude, double? altitude = null)
        {
            var jpeg = WithoutGps();
            var app1 = BuildExifApp1(latitude, longitude, altitude);

            // Insert after SOI and after a JFIF APP0 segment, if there is one.
            int at = 2;
            if (jpeg[2] == 0xFF && jpeg[3] == 0xE0)
                at = 4 + ((jpeg[4] << 8) | jpeg[5]);

            var result = new byte[jpeg.Length + app1.Length];
            Buffer.BlockCopy(jpeg, 0, result, 0, at);
            Buffer.BlockCopy(app1, 0, result, at, app1.Length);
            Buffer.BlockCopy(jpeg, at, result, at + app1.Length, jpeg.Length - at);
            return result;
        }

        public static string Write(string dir, string name, byte[] bytes)
        {
            var path = Path.Combine(dir, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        // ── EXIF (little-endian TIFF) ────────────────────────────────────────

        private const ushort TypeByte = 1, TypeAscii = 2, TypeLong = 4, TypeRational = 5;

        private sealed class Entry
        {
            public ushort Tag, Type;
            public uint Count;
            public byte[] Data; // inline if <= 4 bytes, else written to the data area
        }

        private static byte[] BuildExifApp1(double lat, double lon, double? alt)
        {
            var gps = new List<Entry>
            {
                new Entry { Tag = 0, Type = TypeByte,  Count = 4, Data = new byte[] { 2, 3, 0, 0 } },
                new Entry { Tag = 1, Type = TypeAscii, Count = 2, Data = Ascii(lat < 0 ? "S" : "N") },
                new Entry { Tag = 2, Type = TypeRational, Count = 3, Data = Dms(Math.Abs(lat)) },
                new Entry { Tag = 3, Type = TypeAscii, Count = 2, Data = Ascii(lon < 0 ? "W" : "E") },
                new Entry { Tag = 4, Type = TypeRational, Count = 3, Data = Dms(Math.Abs(lon)) },
            };
            if (alt.HasValue)
            {
                gps.Add(new Entry { Tag = 5, Type = TypeByte, Count = 1,
                                    Data = new byte[] { (byte)(alt.Value < 0 ? 1 : 0) } });
                gps.Add(new Entry { Tag = 6, Type = TypeRational, Count = 1,
                                    Data = Rational((uint)Math.Round(Math.Abs(alt.Value) * 100), 100) });
            }

            const int ifd0Offset = 8;
            const int ifd0Size   = 2 + 12 + 4;          // one entry: GPSInfo pointer
            int gpsOffset  = ifd0Offset + ifd0Size;
            int gpsSize    = 2 + gps.Count * 12 + 4;
            int dataOffset = gpsOffset + gpsSize;

            var tiff = new MemoryStream();
            var w = new BinaryWriter(tiff); // BinaryWriter is little-endian
            w.Write(Encoding.ASCII.GetBytes("II"));
            w.Write((ushort)42);
            w.Write((uint)ifd0Offset);

            // IFD0
            w.Write((ushort)1);
            w.Write((ushort)0x8825); w.Write(TypeLong); w.Write((uint)1); w.Write((uint)gpsOffset);
            w.Write((uint)0);

            // GPS IFD
            var data = new MemoryStream();
            w.Write((ushort)gps.Count);
            foreach (var e in gps)
            {
                w.Write(e.Tag); w.Write(e.Type); w.Write(e.Count);
                if (e.Data.Length <= 4)
                {
                    var inline = new byte[4];
                    Buffer.BlockCopy(e.Data, 0, inline, 0, e.Data.Length);
                    w.Write(inline);
                }
                else
                {
                    w.Write((uint)(dataOffset + data.Length));
                    data.Write(e.Data, 0, e.Data.Length);
                }
            }
            w.Write((uint)0);
            w.Write(data.ToArray());
            w.Flush();

            var payload = new MemoryStream();
            payload.Write(Encoding.ASCII.GetBytes("Exif\0\0"), 0, 6);
            var t = tiff.ToArray();
            payload.Write(t, 0, t.Length);
            var p = payload.ToArray();

            int segLen = p.Length + 2;
            var app1 = new byte[4 + p.Length];
            app1[0] = 0xFF; app1[1] = 0xE1;
            app1[2] = (byte)(segLen >> 8); app1[3] = (byte)segLen;
            Buffer.BlockCopy(p, 0, app1, 4, p.Length);
            return app1;
        }

        private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s + "\0");

        private static byte[] Dms(double v)
        {
            uint deg = (uint)Math.Floor(v);
            double m = (v - deg) * 60;
            uint min = (uint)Math.Floor(m);
            uint secTimes10k = (uint)Math.Round((m - min) * 60 * 10000);
            var b = new byte[24];
            Buffer.BlockCopy(Rational(deg, 1), 0, b, 0, 8);
            Buffer.BlockCopy(Rational(min, 1), 0, b, 8, 8);
            Buffer.BlockCopy(Rational(secTimes10k, 10000), 0, b, 16, 8);
            return b;
        }

        private static byte[] Rational(uint num, uint den)
        {
            var b = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(num), 0, b, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(den), 0, b, 4, 4);
            return b;
        }
    }
}
