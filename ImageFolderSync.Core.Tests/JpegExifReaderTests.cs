using System;
using System.IO;
using System.Text;
using ImageFolderSync.Services;
using Xunit;

namespace ImageFolderSync.Core.Tests
{
    public class JpegExifReaderTests
    {
        // SOI, optional segments, then SOS so the reader stops. No pixel data is needed.
        private static byte[] Jpeg(params byte[][] segments)
        {
            var ms = new MemoryStream();
            ms.Write(new byte[] { 0xFF, 0xD8 });
            foreach (var s in segments) ms.Write(s);
            ms.Write(new byte[] { 0xFF, 0xDA, 0x00, 0x02 });
            return ms.ToArray();
        }

        private static byte[] Segment(byte marker, byte[] body)
        {
            int len = body.Length + 2;
            return SyntheticExif.Cat(new byte[] { 0xFF, marker, (byte)(len >> 8), (byte)len }, body);
        }

        private static byte[] ExifApp1(byte[] tiff) =>
            Segment(0xE1, SyntheticExif.Cat(Encoding.ASCII.GetBytes("Exif\0\0"), tiff));

        [Fact]
        public void ReadsCaptureTime_AfterJfifAndXmpSegments()
        {
            var tiff = SyntheticExif.Tiff(new SyntheticExif.Options());
            var jfif = Segment(0xE0, Encoding.ASCII.GetBytes("JFIF\0\u0001\u0001\0\0\u0001\0\u0001\0\0"));
            var xmp  = Segment(0xE1, Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0<x/>"));
            var file = Jpeg(jfif, xmp, ExifApp1(tiff));

            using (var ms = new MemoryStream(file))
            {
                var info = TiffExifParser.Parse(JpegExifReader.TryReadExifTiff(ms), TimeZoneInfo.Utc);
                Assert.Equal(new DateTime(2026, 6, 1, 18, 30, 0, DateTimeKind.Utc), info.CapturedAtUtc);
                Assert.True(info.HasGps);
            }
        }

        [Fact]
        public void NoExif_OrNotJpeg_ReturnsNull()
        {
            using (var ms = new MemoryStream(Jpeg()))
                Assert.Null(JpegExifReader.TryReadExifTiff(ms));
            using (var ms = new MemoryStream(Encoding.ASCII.GetBytes("\u0089PNG\r\n\u001a\n........")))
                Assert.Null(JpegExifReader.TryReadExifTiff(ms));
        }

        [Fact]
        public void TruncatedFiles_NeverThrow()
        {
            var file = Jpeg(ExifApp1(SyntheticExif.Tiff(new SyntheticExif.Options())));
            for (int len = 0; len < file.Length; len += 3)
            {
                var cut = new byte[len];
                Array.Copy(file, cut, len);
                using (var ms = new MemoryStream(cut))
                    JpegExifReader.TryReadExifTiff(ms);   // must not throw
            }
        }
    }
}
