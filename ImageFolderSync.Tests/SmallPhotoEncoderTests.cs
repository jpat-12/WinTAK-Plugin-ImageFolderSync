using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageFolderSync.Services;
using Xunit;

namespace ImageFolderSync.Tests
{
    /// <summary>The small copy made with Windows' codecs. Pictures are drawn in memory; positions are made up.</summary>
    public sealed class SmallPhotoEncoderTests : IDisposable
    {
        private readonly string _dir;

        public SmallPhotoEncoderTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ifs-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private static BitmapFrame Decode(byte[] jpeg) =>
            BitmapFrame.Create(new MemoryStream(jpeg), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

        /// <summary>Random coloured noise, the hardest thing to compress, with a white left half if asked.</summary>
        private static byte[] Picture(int width, int height, bool whiteLeft = false, ushort orientation = 0)
        {
            var pixels = new byte[width * height * 3];
            new Random(1).NextBytes(pixels);
            if (whiteLeft)
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        for (int c = 0; c < 3; c++)
                            pixels[(y * width + x) * 3 + c] = (byte)(x < width / 2 ? 255 : 0);

            var metadata = new BitmapMetadata("jpg");
            if (orientation != 0) metadata.SetQuery("/app1/ifd/{ushort=274}", orientation);
            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
            var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
            using (var ms = new MemoryStream()) { encoder.Save(ms); return ms.ToArray(); }
        }

        [Fact]
        public void A_big_detailed_photo_becomes_small()
        {
            var small = SmallPhotoEncoder.TryCreate(SyntheticJpeg.Write(_dir, "big.jpg", Picture(3000, 2000)));

            Assert.NotNull(small);
            Assert.InRange(small.Length, 1, SmallPhoto.MaxBytes);
            var frame = Decode(small);
            Assert.InRange(frame.PixelWidth, 300, 640);
            Assert.Equal(1.5, (double)frame.PixelWidth / frame.PixelHeight, 1);
        }

        [Fact]
        public void The_position_is_not_in_the_copy()
        {
            var small = SmallPhotoEncoder.TryCreate(SyntheticJpeg.Write(_dir, "gps.jpg", SyntheticJpeg.WithGps(39.5, -86.2)));

            Assert.NotNull(small);
            Assert.Null(JpegExifReader.TryReadExifTiff(new MemoryStream(small)));
            Assert.Equal(8, Decode(small).PixelWidth);   // never enlarged
        }

        [Fact]
        public void A_sideways_photo_is_turned_upright()
        {
            // 6 = turn 90 degrees clockwise to view, so the white left half ends up on top.
            var small = SmallPhotoEncoder.TryCreate(
                SyntheticJpeg.Write(_dir, "turned.jpg", Picture(400, 200, whiteLeft: true, orientation: 6)));

            var frame = new FormatConvertedBitmap(Decode(small), PixelFormats.Gray8, null, 0);
            Assert.Equal(200, frame.PixelWidth);
            Assert.Equal(400, frame.PixelHeight);
            var pixels = new byte[200 * 400];
            frame.CopyPixels(pixels, 200, 0);
            Assert.True(pixels[50 * 200 + 100] > 200);
            Assert.True(pixels[350 * 200 + 100] < 50);
        }

        [Fact]
        public void A_file_that_is_not_a_photo_gives_nothing() =>
            Assert.Null(SmallPhotoEncoder.TryCreate(SyntheticJpeg.Write(_dir, "bad.jpg", new byte[] { 1, 2, 3 })));
    }
}
