using System.IO;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Finds the EXIF (APP1 "Exif\0\0") segment of a JPEG and returns its TIFF block, without WIC.
    /// Used for the capture time; GPS for JPEGs still comes from <c>ExifGpsReader</c> (WIC).
    /// </summary>
    public static class JpegExifReader
    {
        private const int MaxSegments = 64;

        /// <summary>Returns the TIFF block of the first EXIF APP1 segment, or null.</summary>
        public static byte[] TryReadExifTiff(Stream stream)
        {
            try
            {
                stream.Position = 0;
                if (stream.ReadByte() != 0xFF || stream.ReadByte() != 0xD8) return null;   // SOI

                for (int i = 0; i < MaxSegments; i++)
                {
                    int b = stream.ReadByte();
                    if (b != 0xFF) return null;
                    int marker = stream.ReadByte();
                    while (marker == 0xFF) marker = stream.ReadByte();     // fill bytes
                    if (marker < 0 || marker == 0xD9 || marker == 0xDA) return null;   // EOI / start of scan
                    if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;  // no length

                    int hi = stream.ReadByte(), lo = stream.ReadByte();
                    if (hi < 0 || lo < 0) return null;
                    int len = (hi << 8 | lo) - 2;
                    if (len < 0) return null;

                    if (marker == 0xE1 && len > 14)
                    {
                        var seg = new byte[len];
                        if (ReadFully(stream, seg) != len) return null;
                        if (seg[0] == 'E' && seg[1] == 'x' && seg[2] == 'i' && seg[3] == 'f' && seg[4] == 0 && seg[5] == 0)
                        {
                            var tiff = new byte[len - 6];
                            System.Buffer.BlockCopy(seg, 6, tiff, 0, tiff.Length);
                            return tiff;
                        }
                        continue;   // XMP or other APP1
                    }

                    stream.Seek(len, SeekOrigin.Current);
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static int ReadFully(Stream s, byte[] buf)
        {
            int total = 0;
            while (total < buf.Length)
            {
                int n = s.Read(buf, total, buf.Length - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }
    }
}
