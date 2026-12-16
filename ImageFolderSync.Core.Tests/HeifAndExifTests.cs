using System;
using System.IO;
using System.Text;
using ImageFolderSync.Services;
using Xunit;

namespace ImageFolderSync.Core.Tests
{
    public class TiffExifParserTests
    {
        private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ReadsGpsAndCaptureTime_BothByteOrders(bool littleEndian)
        {
            var tiff = SyntheticExif.Tiff(new SyntheticExif.Options { LittleEndian = littleEndian });

            var info = TiffExifParser.Parse(tiff, Utc);

            Assert.NotNull(info);
            Assert.True(info.HasGps);
            Assert.Equal(39.5123, info.Latitude.Value, 4);
            Assert.Equal(-86.2468, info.Longitude.Value, 4);
            Assert.Equal(125.5, info.AltitudeHae, 2);
            // 14:30 at -04:00 is 18:30 UTC
            Assert.Equal(new DateTime(2026, 6, 1, 18, 30, 0, DateTimeKind.Utc), info.CapturedAtUtc);
            Assert.Equal(DateTimeKind.Utc, info.CapturedAtUtc.Value.Kind);
        }

        [Fact]
        public void SouthernAndEasternHemispheres_BelowSeaLevel()
        {
            var tiff = SyntheticExif.Tiff(new SyntheticExif.Options
            {
                Lat = -34.6012, LatRef = "S", Lon = 150.7321, LonRef = "E", Alt = 12, AltRef = 1,
            });

            var info = TiffExifParser.Parse(tiff, Utc);

            Assert.Equal(-34.6012, info.Latitude.Value, 4);
            Assert.Equal(150.7321, info.Longitude.Value, 4);
            Assert.Equal(-12, info.AltitudeHae, 2);
        }

        [Fact]
        public void NoGpsTags_StillReturnsCaptureTime()
        {
            var tiff = SyntheticExif.Tiff(new SyntheticExif.Options
            {
                Lat = null, Lon = null, LatRef = null, LonRef = null, Alt = null,
            });

            var info = TiffExifParser.Parse(tiff, Utc);

            Assert.NotNull(info);
            Assert.False(info.HasGps);
            Assert.NotNull(info.CapturedAtUtc);
        }

        [Fact]
        public void NullIsland_IsRejectedLikeTheWicPath()
        {
            var tiff = SyntheticExif.Tiff(new SyntheticExif.Options { Lat = 0, Lon = 0 });
            Assert.False(TiffExifParser.Parse(tiff, Utc).HasGps);
        }

        [Fact]
        public void MissingOffset_UsesAssumedZone()
        {
            var tiff = SyntheticExif.Tiff(new SyntheticExif.Options { OffsetTimeOriginal = null });
            var plus2 = TimeZoneInfo.CreateCustomTimeZone("test+2", TimeSpan.FromHours(2), "test+2", "test+2");

            var info = TiffExifParser.Parse(tiff, plus2);

            Assert.Equal(new DateTime(2026, 6, 1, 12, 30, 0, DateTimeKind.Utc), info.CapturedAtUtc);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not a date")]
        [InlineData("0000:00:00 00:00:00")]
        public void BadDates_GiveNull(string value)
        {
            Assert.Null(TiffExifParser.ParseExifDateTime(value, null, TimeZoneInfo.Utc));
        }

        [Fact]
        public void Garbage_AndTruncatedInput_ReturnNullOrNoGps_WithoutThrowing()
        {
            Assert.Null(TiffExifParser.Parse(null));
            Assert.Null(TiffExifParser.Parse(new byte[0]));
            Assert.Null(TiffExifParser.Parse(Encoding.ASCII.GetBytes("definitely not tiff")));

            var tiff = SyntheticExif.Tiff(new SyntheticExif.Options());
            for (int len = 0; len < tiff.Length; len += 7)
            {
                var cut = new byte[len];
                Array.Copy(tiff, cut, len);
                var info = TiffExifParser.Parse(cut, Utc);   // must not throw
                if (info != null && info.HasGps)
                    Assert.InRange(info.Latitude.Value, -90, 90);
            }
        }
    }

    public class HeifExifReaderTests
    {
        private static byte[] SampleTiff() => SyntheticExif.Tiff(new SyntheticExif.Options());

        private static ExifInfo ReadHeif(byte[] file)
        {
            using (var ms = new MemoryStream(file))
                return TiffExifParser.Parse(HeifExifReader.TryReadExifTiff(ms), TimeZoneInfo.Utc);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(1, true)]
        [InlineData(2, false)]
        public void FindsExifItem_ForIlocVersionsAndIdat(int ilocVersion, bool useIdat)
        {
            var heif = SyntheticExif.Heif(SyntheticExif.HeifExifPayload(SampleTiff()), ilocVersion, useIdat);

            var info = ReadHeif(heif);

            Assert.NotNull(info);
            Assert.Equal(39.5123, info.Latitude.Value, 4);
            Assert.Equal(-86.2468, info.Longitude.Value, 4);
            Assert.Equal(new DateTime(2026, 6, 1, 18, 30, 0, DateTimeKind.Utc), info.CapturedAtUtc);
        }

        [Fact]
        public void InfeVersion3_IsSupported()
        {
            var heif = SyntheticExif.Heif(SyntheticExif.HeifExifPayload(SampleTiff()), infeVersion: 3);
            Assert.True(ReadHeif(heif).HasGps);
        }

        [Fact]
        public void WrongDeclaredOffset_FallsBackToScanningForTiffHeader()
        {
            var heif = SyntheticExif.Heif(SyntheticExif.HeifExifPayload(SampleTiff(), declaredOffset: 0));
            Assert.True(ReadHeif(heif).HasGps);
        }

        [Fact]
        public void NoExifItem_ReturnsNull()
        {
            var heif = SyntheticExif.Heif(SyntheticExif.HeifExifPayload(SampleTiff()), includeExifItem: false);
            using (var ms = new MemoryStream(heif))
                Assert.Null(HeifExifReader.TryReadExifTiff(ms));
        }

        [Fact]
        public void NonHeifInput_ReturnsNull()
        {
            var mp4ish = SyntheticExif.Heif(SyntheticExif.HeifExifPayload(SampleTiff()), majorBrand: "isom");
            // "isom" is the major brand, but the builder still lists mif1 as compatible -> HEIF.
            using (var ms = new MemoryStream(mp4ish)) Assert.True(HeifExifReader.LooksLikeHeif(ms));

            var jpegish = new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            using (var ms = new MemoryStream(jpegish))
            {
                Assert.False(HeifExifReader.LooksLikeHeif(ms));
                Assert.Null(HeifExifReader.TryReadExifTiff(ms));
            }
        }

        [Fact]
        public void TruncatedFiles_NeverThrow()
        {
            var heif = SyntheticExif.Heif(SyntheticExif.HeifExifPayload(SampleTiff()));
            for (int len = 0; len < heif.Length; len += 5)
            {
                var cut = new byte[len];
                Array.Copy(heif, cut, len);
                using (var ms = new MemoryStream(cut))
                    HeifExifReader.TryReadExifTiff(ms);   // must not throw
            }
        }

        [Fact]
        public void BoxSizePointingPastEnd_IsRejected()
        {
            var heif = SyntheticExif.Heif(SyntheticExif.HeifExifPayload(SampleTiff()));
            int metaAt = IndexOf(heif, "meta") - 4;
            heif[metaAt] = 0x7F;   // claim a huge meta box
            using (var ms = new MemoryStream(heif))
                Assert.Null(HeifExifReader.TryReadExifTiff(ms));
        }

        [Theory]
        [InlineData("IMG_0001.HEIC", true)]
        [InlineData("photo.heif", true)]
        [InlineData("DSC.hif", true)]
        [InlineData("photo.jpg", false)]
        [InlineData(null, false)]
        public void HeifExtensions(string path, bool expected)
        {
            Assert.Equal(expected, HeifExifReader.IsHeifExtension(path));
        }

        private static int IndexOf(byte[] b, string ascii)
        {
            var needle = Encoding.ASCII.GetBytes(ascii);
            for (int i = 0; i + needle.Length <= b.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && b[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }
    }
}
