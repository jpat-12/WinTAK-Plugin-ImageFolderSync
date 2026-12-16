using System;
using System.IO;
using System.Text;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Finds the EXIF block inside a HEIF/HEIC file (the format newer iPhones and many
    /// Android phones save by default) without any codec or NuGet package.
    ///
    /// HEIF is an ISO-BMFF container: the top-level <c>meta</c> box lists items (<c>iinf</c>)
    /// and where their bytes are (<c>iloc</c>). EXIF is stored as an item of type "Exif" whose
    /// payload is a 4-byte big-endian offset followed by the TIFF structure (usually after an
    /// "Exif\0\0" prefix). Only the container is parsed; the HEVC image data is never decoded.
    /// </summary>
    public static class HeifExifReader
    {
        // Upper bounds so a corrupt or hostile file cannot make us allocate much.
        private const long MaxMetaBoxBytes = 4 * 1024 * 1024;
        private const long MaxExifBytes    = 1 * 1024 * 1024;
        private const int  MaxTopLevelBoxes = 64;

        private static readonly string[] HeifBrands =
        {
            "heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1", "avif"
        };

        /// <summary>True for file extensions the HEIF path handles.</summary>
        public static bool IsHeifExtension(string path)
        {
            var ext = Path.GetExtension(path ?? string.Empty);
            return ext.Equals(".heic", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".heif", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".hif",  StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when the stream starts with an ISO-BMFF <c>ftyp</c> box naming a HEIF brand.</summary>
        public static bool LooksLikeHeif(Stream stream)
        {
            try
            {
                stream.Position = 0;
                var head = new byte[32];
                int n = ReadFully(stream, head, 0, head.Length);
                if (n < 16 || Ascii(head, 4) != "ftyp") return false;
                uint size = BeU32(head, 0);
                int end = (int)Math.Min(Math.Min(size, (uint)n), 32u);
                // major_brand at 8, minor_version at 12, compatible brands from 16
                if (IsHeifBrand(Ascii(head, 8))) return true;
                for (int p = 16; p + 4 <= end; p += 4)
                    if (IsHeifBrand(Ascii(head, p))) return true;
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Returns the TIFF block (starting at "II*\0" / "MM\0*") of the first EXIF item, or null
        /// when the stream is not HEIF, has no EXIF item, or is malformed.
        /// </summary>
        public static byte[] TryReadExifTiff(Stream stream)
        {
            try
            {
                if (!LooksLikeHeif(stream)) return null;

                var meta = ReadTopLevelBox(stream, "meta", MaxMetaBoxBytes);
                if (meta == null) return null;

                // meta is a FullBox: skip version + flags.
                int pos = 4;
                uint exifItemId = 0;
                byte[] iloc = null;
                byte[] idat = null;

                while (pos + 8 <= meta.Length)
                {
                    if (!ReadBoxHeader(meta, pos, meta.Length, out string type, out int bodyStart, out int boxEnd))
                        break;

                    if (type == "iinf")
                        exifItemId = FindExifItemId(meta, bodyStart, boxEnd);
                    else if (type == "iloc")
                        iloc = Slice(meta, bodyStart, boxEnd);
                    else if (type == "idat")
                        idat = Slice(meta, bodyStart, boxEnd);

                    pos = boxEnd;
                }

                if (exifItemId == 0 || iloc == null) return null;
                if (!FindItemLocation(iloc, exifItemId, out int method, out long offset, out long length))
                    return null;
                if (length <= 4 || length > MaxExifBytes) return null;

                byte[] payload;
                if (method == 0)
                {
                    if (offset < 0 || offset + length > stream.Length) return null;
                    payload = new byte[length];
                    stream.Position = offset;
                    if (ReadFully(stream, payload, 0, (int)length) != length) return null;
                }
                else if (method == 1 && idat != null)
                {
                    if (offset < 0 || offset + length > idat.Length) return null;
                    payload = Slice(idat, (int)offset, (int)(offset + length));
                }
                else
                {
                    return null;  // construction_method 2 (item references) is not used for EXIF
                }

                return ExtractTiff(payload);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Strips the HEIF EXIF item header. The spec says the first 4 bytes give the offset of
        /// the TIFF header from byte 4; some writers get it wrong, so fall back to a short scan.
        /// </summary>
        internal static byte[] ExtractTiff(byte[] payload)
        {
            if (payload == null || payload.Length < 12) return null;

            long declared = 4L + BeU32(payload, 0);
            if (declared + 8 <= payload.Length && IsTiffHeader(payload, (int)declared))
                return Slice(payload, (int)declared, payload.Length);

            int limit = Math.Min(payload.Length - 8, 64);
            for (int p = 0; p <= limit; p++)
                if (IsTiffHeader(payload, p))
                    return Slice(payload, p, payload.Length);

            return null;
        }

        // ── Box helpers ─────────────────────────────────────────────────────────

        private static byte[] ReadTopLevelBox(Stream s, string wanted, long maxBytes)
        {
            long pos = 0;
            var hdr = new byte[16];
            for (int i = 0; i < MaxTopLevelBoxes && pos + 8 <= s.Length; i++)
            {
                s.Position = pos;
                if (ReadFully(s, hdr, 0, 8) != 8) return null;
                long size = BeU32(hdr, 0);
                string type = Ascii(hdr, 4);
                int headerLen = 8;
                if (size == 1)
                {
                    if (ReadFully(s, hdr, 8, 8) != 8) return null;
                    size = (long)BeU64(hdr, 8);
                    headerLen = 16;
                }
                else if (size == 0)
                {
                    size = s.Length - pos;
                }
                if (size < headerLen || pos + size > s.Length) return null;

                if (type == wanted)
                {
                    long body = size - headerLen;
                    if (body > maxBytes) return null;
                    var buf = new byte[body];
                    s.Position = pos + headerLen;
                    return ReadFully(s, buf, 0, (int)body) == body ? buf : null;
                }
                pos += size;
            }
            return null;
        }

        private static bool ReadBoxHeader(byte[] b, int pos, int limit,
            out string type, out int bodyStart, out int boxEnd)
        {
            type = null; bodyStart = 0; boxEnd = 0;
            if (pos + 8 > limit) return false;
            long size = BeU32(b, pos);
            type = Ascii(b, pos + 4);
            int header = 8;
            if (size == 1)
            {
                if (pos + 16 > limit) return false;
                size = (long)BeU64(b, pos + 8);
                header = 16;
            }
            else if (size == 0)
            {
                size = limit - pos;
            }
            if (size < header || pos + size > limit) return false;
            bodyStart = pos + header;
            boxEnd = (int)(pos + size);
            return true;
        }

        /// <summary>Walks iinf's infe entries; returns the item_ID whose item_type is "Exif", or 0.</summary>
        private static uint FindExifItemId(byte[] b, int start, int end)
        {
            if (start + 4 > end) return 0;
            int version = b[start];
            int pos = start + 4;
            uint count;
            if (version == 0) { if (pos + 2 > end) return 0; count = BeU16(b, pos); pos += 2; }
            else              { if (pos + 4 > end) return 0; count = BeU32(b, pos); pos += 4; }

            for (uint i = 0; i < count && pos + 8 <= end; i++)
            {
                if (!ReadBoxHeader(b, pos, end, out string type, out int body, out int boxEnd)) return 0;
                if (type == "infe" && body + 4 <= boxEnd)
                {
                    int v = b[body];
                    int p = body + 4;
                    uint itemId;
                    if (v == 2 && p + 8 <= boxEnd)
                    {
                        itemId = BeU16(b, p);
                        p += 2 + 2;            // item_ID, item_protection_index
                        if (Ascii(b, p) == "Exif") return itemId;
                    }
                    else if (v >= 3 && p + 10 <= boxEnd)
                    {
                        itemId = BeU32(b, p);
                        p += 4 + 2;
                        if (Ascii(b, p) == "Exif") return itemId;
                    }
                    // infe versions 0/1 predate item_type and never carry EXIF in HEIF files.
                }
                pos = boxEnd;
            }
            return 0;
        }

        /// <summary>Reads the iloc entry for <paramref name="itemId"/>; only single-extent items are supported.</summary>
        private static bool FindItemLocation(byte[] b, uint itemId,
            out int constructionMethod, out long offset, out long length)
        {
            constructionMethod = 0; offset = 0; length = 0;
            if (b.Length < 8) return false;

            int version = b[0];
            int pos = 4;
            int offsetSize     = b[pos] >> 4;
            int lengthSize     = b[pos] & 0x0F;
            int baseOffsetSize = b[pos + 1] >> 4;
            int indexSize      = (version == 1 || version == 2) ? b[pos + 1] & 0x0F : 0;
            pos += 2;

            uint count;
            if (version < 2) { count = BeU16(b, pos); pos += 2; }
            else             { count = BeU32(b, pos); pos += 4; }

            for (uint i = 0; i < count; i++)
            {
                uint id;
                if (version < 2) { id = BeU16(b, pos); pos += 2; }
                else             { id = BeU32(b, pos); pos += 4; }

                int method = 0;
                if (version == 1 || version == 2) { method = BeU16(b, pos) & 0x0F; pos += 2; }
                pos += 2;  // data_reference_index

                long baseOffset = ReadSized(b, ref pos, baseOffsetSize);
                int extents = BeU16(b, pos); pos += 2;

                long firstOffset = 0, totalLength = 0;
                for (int e = 0; e < extents; e++)
                {
                    if (indexSize > 0) ReadSized(b, ref pos, indexSize);
                    long eo = ReadSized(b, ref pos, offsetSize);
                    long el = ReadSized(b, ref pos, lengthSize);
                    if (e == 0) firstOffset = eo;
                    totalLength += el;
                }

                if (id == itemId)
                {
                    if (extents != 1) return false;
                    constructionMethod = method;
                    offset = baseOffset + firstOffset;
                    length = totalLength;
                    return true;
                }
            }
            return false;
        }

        private static long ReadSized(byte[] b, ref int pos, int size)
        {
            long v;
            switch (size)
            {
                case 0: return 0;
                case 4: v = BeU32(b, pos); break;
                case 8: v = (long)BeU64(b, pos); break;
                default: throw new InvalidDataException("Unsupported iloc field size");
            }
            pos += size;
            return v;
        }

        // ── Byte helpers ────────────────────────────────────────────────────────

        private static bool IsHeifBrand(string brand) => Array.IndexOf(HeifBrands, brand) >= 0;

        private static bool IsTiffHeader(byte[] b, int p) =>
            p >= 0 && p + 4 <= b.Length &&
            ((b[p] == 'I' && b[p + 1] == 'I' && b[p + 2] == 42 && b[p + 3] == 0) ||
             (b[p] == 'M' && b[p + 1] == 'M' && b[p + 2] == 0 && b[p + 3] == 42));

        private static byte[] Slice(byte[] b, int start, int end)
        {
            var r = new byte[end - start];
            Buffer.BlockCopy(b, start, r, 0, r.Length);
            return r;
        }

        private static string Ascii(byte[] b, int p) =>
            p + 4 <= b.Length ? Encoding.ASCII.GetString(b, p, 4) : string.Empty;

        private static ushort BeU16(byte[] b, int p)
        {
            if (p < 0 || p + 2 > b.Length) throw new InvalidDataException();
            return (ushort)(b[p] << 8 | b[p + 1]);
        }

        private static uint BeU32(byte[] b, int p)
        {
            if (p < 0 || p + 4 > b.Length) throw new InvalidDataException();
            return (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]);
        }

        private static ulong BeU64(byte[] b, int p) => (ulong)BeU32(b, p) << 32 | BeU32(b, p + 4);

        private static int ReadFully(Stream s, byte[] buf, int off, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, off + total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }
    }
}
