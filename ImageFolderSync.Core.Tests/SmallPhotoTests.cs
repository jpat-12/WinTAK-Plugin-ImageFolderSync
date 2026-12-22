using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ImageFolderSync.Services;
using Xunit;

namespace ImageFolderSync.Core.Tests
{
    /// <summary>The small copy that is sent with a marker. The JPEGs are structural fakes; positions are made up.</summary>
    public class SmallPhotoTests
    {
        private static readonly byte[] Jfif = Segment(0xE0, Encoding.ASCII.GetBytes("JFIF\0"), new byte[9]);
        private static readonly byte[] Quant = Segment(0xDB, new byte[65]);
        private static readonly byte[] Scan = SyntheticExif.Cat(
            Segment(0xDA, new byte[10]), new byte[] { 1, 2, 0xFF, 0x00, 3, 0xFF, 0xD0, 4 });
        private static readonly byte[] End = { 0xFF, 0xD9 };

        private static byte[] Segment(byte marker, params byte[][] body)
        {
            var data = SyntheticExif.Cat(body);
            int len = data.Length + 2;
            return SyntheticExif.Cat(new byte[] { 0xFF, marker, (byte)(len >> 8), (byte)len }, data);
        }

        private static byte[] Jpeg(params byte[][] parts) =>
            SyntheticExif.Cat(new byte[] { 0xFF, 0xD8 }, SyntheticExif.Cat(parts));

        private static byte[] JpegOfSize(int size)
        {
            var frame = Jpeg(Jfif, Quant, Scan, End);
            return Jpeg(Jfif, Quant, Scan, new byte[size - frame.Length], End);
        }

        [Fact]
        public void Metadata_is_removed_and_the_picture_is_kept()
        {
            var adobe = Segment(0xEE, Encoding.ASCII.GetBytes("Adobe"), new byte[7]);
            var exif  = Segment(0xE1, Encoding.ASCII.GetBytes("Exif\0\0"), SyntheticExif.Tiff(new SyntheticExif.Options()));
            var photo = Jpeg(
                Jfif, exif,
                Segment(0xE1, Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0<x/>")),
                Segment(0xE0, Encoding.ASCII.GetBytes("JFXX\0thumbnail")),
                Segment(0xED, Encoding.ASCII.GetBytes("Photoshop 3.0\0owner")),
                adobe, Quant,
                Segment(0xFE, Encoding.ASCII.GetBytes("serial 1234")),
                Scan, End, Encoding.ASCII.GetBytes("a second picture or video after the end"));
            Assert.True(TiffExifParser.Parse(JpegExifReader.TryReadExifTiff(new MemoryStream(photo))).HasGps);

            Assert.Equal(Jpeg(Jfif, adobe, Quant, Scan, End), SmallPhoto.StripMetadata(photo));
        }

        [Fact]
        public void Broken_files_give_nothing_instead_of_an_error()
        {
            Assert.Null(SmallPhoto.StripMetadata(null));
            Assert.Null(SmallPhoto.StripMetadata(Encoding.ASCII.GetBytes("not a photo")));
            var photo = Jpeg(Jfif, Quant, Scan, End);
            for (int len = 0; len < photo.Length; len++)
                Assert.Null(SmallPhoto.StripMetadata(photo.Take(len).ToArray()));
        }

        [Fact]
        public void The_first_setting_that_fits_is_used()
        {
            var asked = new List<(int side, int quality)>();
            var result = SmallPhoto.Build((side, quality) =>
            {
                asked.Add((side, quality));
                return JpegOfSize(side == 640 ? 50_000 : 20_000);
            });

            Assert.Equal(20_000, result.Length);
            Assert.Equal((640, 70), asked[0]);
            Assert.Equal(480, asked.Last().side);
            Assert.Equal(asked.OrderByDescending(a => a.side).ThenByDescending(a => a.quality), asked);
        }

        [Fact]
        public void A_photo_that_never_fits_is_not_sent() =>
            Assert.Null(SmallPhoto.Build((side, quality) => JpegOfSize(SmallPhoto.MaxBytes + 1)));

        [Fact]
        public void The_largest_photo_fits_a_tak_message_and_the_receiver_accepts_it()
        {
            var photo = SmallPhoto.Build((side, quality) => JpegOfSize(SmallPhoto.MaxBytes));
            var base64 = Convert.ToBase64String(photo);

            // TAK Server doesn't deliver a marker over 65,536 bytes as one; leave 20 KB for the rest of it.
            Assert.True(base64.Length <= 65_536 - 20_000);
            Assert.Equal(photo, IncomingImage.TryDecode(base64, out var extension));
            Assert.Equal(".jpg", extension);
        }

        [Theory]
        [InlineData(6000, 4000, 640, 640)]
        [InlineData(4000, 6000, 640, 640)]
        [InlineData(320, 200, 640, 320)]    // never enlarged
        public void Scale_fits_the_longest_side(int width, int height, int max, int expected) =>
            Assert.Equal(expected, Math.Max(width, height) * SmallPhoto.Scale(width, height, max), 6);

        [Fact]
        public void A_received_photo_is_saved_once()
        {
            var root = Path.Combine(Path.GetTempPath(), "ifs-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.False(IncomingImage.HasAttachment(root, "marker-1"));
                IncomingImage.Save(root, "marker-1", new byte[] { 1 }, ".jpg");
                Assert.True(IncomingImage.HasAttachment(root, "marker-1"));
                Assert.False(IncomingImage.HasAttachment(root, "marker-2"));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Orientation_is_read(bool littleEndian)
        {
            var tiff = OrientationTiff(littleEndian, 6);
            Assert.Equal(6, TiffExifParser.Parse(tiff).Orientation);
            Assert.Equal(1, TiffExifParser.Parse(OrientationTiff(littleEndian, 9)).Orientation);
            Assert.Equal(1, TiffExifParser.Parse(SyntheticExif.Tiff(new SyntheticExif.Options())).Orientation);
        }

        private static byte[] OrientationTiff(bool le, byte value) => le
            ? new byte[] { 0x49, 0x49, 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, value, 0, 0, 0, 0, 0, 0, 0 }
            : new byte[] { 0x4D, 0x4D, 0, 42, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, value, 0, 0, 0, 0, 0, 0 };
    }
}
