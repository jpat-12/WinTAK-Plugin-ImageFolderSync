using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ImageFolderSync.Core.Tests
{
    /// <summary>
    /// Builds synthetic TIFF/EXIF blocks and HEIF containers in memory. The coordinates and
    /// times are made up; no real photo or location is used.
    /// </summary>
    internal static class SyntheticExif
    {
        internal sealed class Options
        {
            public bool LittleEndian = true;
            public double? Lat = 39.5123, Lon = -86.2468;   // synthetic test point
            public string LatRef = "N", LonRef = "W";
            public double? Alt = 125.5;
            public byte AltRef = 0;
            public string DateTimeOriginal = "2026:06:01 14:30:00";
            public string OffsetTimeOriginal = "-04:00";
        }

        private sealed class Entry
        {
            public ushort Tag, Type;
            public uint Count;
            public byte[] Data;  // value bytes (already in file byte order)
        }

        /// <summary>A TIFF block: IFD0 -> (GPS IFD, Exif IFD).</summary>
        public static byte[] Tiff(Options o)
        {
            var w = new W(o.LittleEndian);

            var gps = new List<Entry>();
            if (o.LatRef != null) gps.Add(Ascii(1, o.LatRef));
            if (o.Lat.HasValue)   gps.Add(Dms(w, 2, Math.Abs(o.Lat.Value)));
            if (o.LonRef != null) gps.Add(Ascii(3, o.LonRef));
            if (o.Lon.HasValue)   gps.Add(Dms(w, 4, Math.Abs(o.Lon.Value)));
            if (o.Alt.HasValue)
            {
                gps.Add(new Entry { Tag = 5, Type = 1, Count = 1, Data = new[] { o.AltRef } });
                gps.Add(new Entry { Tag = 6, Type = 5, Count = 1, Data = Rational(w, (uint)Math.Round(o.Alt.Value * 100), 100) });
            }

            var exif = new List<Entry>();
            if (o.DateTimeOriginal != null)   exif.Add(Ascii(0x9003, o.DateTimeOriginal));
            if (o.OffsetTimeOriginal != null) exif.Add(Ascii(0x9011, o.OffsetTimeOriginal));

            // Layout: header(8) | IFD0 | GPS IFD + data | Exif IFD + data
            int ifd0 = 8;
            int ifd0Size = 2 + 2 * 12 + 4;
            int gpsOff = ifd0 + ifd0Size;
            int gpsSize = IfdSize(gps);
            int exifOff = gpsOff + gpsSize;

            var ms = new MemoryStream();
            ms.Write(o.LittleEndian ? new byte[] { (byte)'I', (byte)'I' } : new byte[] { (byte)'M', (byte)'M' });
            ms.Write(w.U16(42));
            ms.Write(w.U32((uint)ifd0));

            var ifd0Entries = new List<Entry>
            {
                new Entry { Tag = 0x8769, Type = 4, Count = 1, Data = w.U32((uint)exifOff) },
                new Entry { Tag = 0x8825, Type = 4, Count = 1, Data = w.U32((uint)gpsOff) },
            };
            WriteIfd(ms, w, ifd0Entries, ifd0);
            WriteIfd(ms, w, gps, gpsOff);
            WriteIfd(ms, w, exif, exifOff);
            return ms.ToArray();
        }

        /// <summary>HEIF item payload: 4-byte offset, "Exif\0\0", TIFF.</summary>
        public static byte[] HeifExifPayload(byte[] tiff, uint? declaredOffset = 6)
        {
            var ms = new MemoryStream();
            ms.Write(BeU32(declaredOffset ?? 6));
            ms.Write(Encoding.ASCII.GetBytes("Exif\0\0"));
            ms.Write(tiff);
            return ms.ToArray();
        }

        /// <summary>
        /// A minimal HEIF file: ftyp, meta(hdlr, iinf[hvc1 item 1, Exif item 2], iloc[, idat]), mdat.
        /// With <paramref name="useIdat"/> the EXIF item lives in meta/idat (construction_method 1).
        /// </summary>
        public static byte[] Heif(byte[] exifPayload, int ilocVersion = 1, bool useIdat = false,
            string majorBrand = "heic", bool includeExifItem = true, int infeVersion = 2)
        {
            var fakeImage = new byte[64];   // stands in for HEVC data, never decoded
            for (int i = 0; i < fakeImage.Length; i++) fakeImage[i] = (byte)i;

            byte[] ftyp = Box("ftyp", Cat(Encoding.ASCII.GetBytes(majorBrand), BeU32(0),
                Encoding.ASCII.GetBytes("mif1"), Encoding.ASCII.GetBytes(majorBrand)));

            byte[] hdlr = FullBox("hdlr", 0, Cat(BeU32(0), Encoding.ASCII.GetBytes("pict"), new byte[12], new byte[] { 0 }));

            var infes = new List<byte[]> { Infe(infeVersion, 1, "hvc1") };
            if (includeExifItem) infes.Add(Infe(infeVersion, 2, "Exif"));
            byte[] iinf = FullBox("iinf", 0, Cat(BeU16((ushort)infes.Count), Cat(infes.ToArray())));

            byte[] idat = useIdat ? Box("idat", exifPayload) : new byte[0];

            // iloc size depends only on version and item count, so build once with dummy offsets
            // to learn the layout, then again with the real ones.
            byte[] Iloc(uint imageOff, uint exifOff) => IlocBox(ilocVersion, new[]
            {
                (id: 1u, method: 0, off: imageOff, len: (uint)fakeImage.Length),
                (id: 2u, method: useIdat ? 1 : 0, off: exifOff, len: (uint)exifPayload.Length),
            });

            byte[] Meta(byte[] iloc) => FullBox("meta", 0, Cat(hdlr, iinf, iloc, idat));

            int metaLen = Meta(Iloc(0, 0)).Length;
            uint mdatBody = (uint)(ftyp.Length + metaLen + 8);
            uint imageOffset = mdatBody;
            uint exifOffset = useIdat ? 0 : mdatBody + (uint)fakeImage.Length;

            byte[] meta = Meta(Iloc(imageOffset, exifOffset));
            byte[] mdat = Box("mdat", useIdat ? fakeImage : Cat(fakeImage, exifPayload));
            return Cat(ftyp, meta, mdat);
        }

        // ── Box helpers ─────────────────────────────────────────────────────────

        private static byte[] Infe(int version, uint id, string type)
        {
            var body = version >= 3
                ? Cat(BeU32(id), BeU16(0), Encoding.ASCII.GetBytes(type), new byte[] { 0 })
                : Cat(BeU16((ushort)id), BeU16(0), Encoding.ASCII.GetBytes(type), new byte[] { 0 });
            return FullBox("infe", (byte)version, body);
        }

        private static byte[] IlocBox(int version, (uint id, int method, uint off, uint len)[] items)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0x44);                 // offset_size=4, length_size=4
            ms.WriteByte(0x00);                 // base_offset_size=0, index_size=0
            ms.Write(version < 2 ? BeU16((ushort)items.Length) : BeU32((uint)items.Length));
            foreach (var it in items)
            {
                ms.Write(version < 2 ? BeU16((ushort)it.id) : BeU32(it.id));
                if (version == 1 || version == 2) ms.Write(BeU16((ushort)it.method));
                ms.Write(BeU16(0));             // data_reference_index
                ms.Write(BeU16(1));             // extent_count
                ms.Write(BeU32(it.off));
                ms.Write(BeU32(it.len));
            }
            return FullBox("iloc", (byte)version, ms.ToArray());
        }

        public static byte[] Box(string type, byte[] body) =>
            Cat(BeU32((uint)(8 + body.Length)), Encoding.ASCII.GetBytes(type), body);

        private static byte[] FullBox(string type, byte version, byte[] body) =>
            Box(type, Cat(new byte[] { version, 0, 0, 0 }, body));

        public static byte[] Cat(params byte[][] parts)
        {
            var ms = new MemoryStream();
            foreach (var p in parts) ms.Write(p);
            return ms.ToArray();
        }

        private static byte[] BeU16(ushort v) => new[] { (byte)(v >> 8), (byte)v };
        private static byte[] BeU32(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

        // ── TIFF helpers ────────────────────────────────────────────────────────

        private static Entry Ascii(ushort tag, string s)
        {
            var bytes = Encoding.ASCII.GetBytes(s + "\0");
            return new Entry { Tag = tag, Type = 2, Count = (uint)bytes.Length, Data = bytes };
        }

        private static Entry Dms(W w, ushort tag, double deg)
        {
            uint d = (uint)Math.Floor(deg);
            double minF = (deg - d) * 60;
            uint m = (uint)Math.Floor(minF);
            uint s = (uint)Math.Round((minF - m) * 60 * 10000);
            return new Entry
            {
                Tag = tag, Type = 5, Count = 3,
                Data = Cat(Rational(w, d, 1), Rational(w, m, 1), Rational(w, s, 10000)),
            };
        }

        private static byte[] Rational(W w, uint num, uint den) => Cat(w.U32(num), w.U32(den));

        private static int IfdSize(List<Entry> entries)
        {
            int size = 2 + entries.Count * 12 + 4;
            foreach (var e in entries) if (e.Data.Length > 4) size += e.Data.Length;
            return size;
        }

        private static void WriteIfd(MemoryStream ms, W w, List<Entry> entries, int ifdOffset)
        {
            if (ms.Length != ifdOffset) throw new InvalidOperationException("IFD layout mismatch");
            int dataOff = ifdOffset + 2 + entries.Count * 12 + 4;
            var data = new MemoryStream();

            ms.Write(w.U16((ushort)entries.Count));
            foreach (var e in entries)
            {
                ms.Write(w.U16(e.Tag));
                ms.Write(w.U16(e.Type));
                ms.Write(w.U32(e.Count));
                if (e.Data.Length <= 4)
                {
                    var inline = new byte[4];
                    Array.Copy(e.Data, inline, e.Data.Length);
                    ms.Write(inline);
                }
                else
                {
                    ms.Write(w.U32((uint)(dataOff + data.Length)));
                    data.Write(e.Data);
                }
            }
            ms.Write(w.U32(0));   // no next IFD
            ms.Write(data.ToArray());
        }

        private sealed class W
        {
            private readonly bool _le;
            public W(bool le) { _le = le; }
            public byte[] U16(ushort v) => _le ? new[] { (byte)v, (byte)(v >> 8) } : BeU16(v);
            public byte[] U32(uint v) => _le
                ? new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) }
                : BeU32(v);
        }
    }
}
