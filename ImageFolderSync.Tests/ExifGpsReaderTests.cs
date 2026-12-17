using System;
using System.IO;
using ImageFolderSync.Models;
using ImageFolderSync.Services;
using Xunit;

namespace ImageFolderSync.Tests
{
    public sealed class ExifGpsReaderTests : IDisposable
    {
        private readonly string _dir;

        public ExifGpsReaderTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ifs-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private ImageEntry Entry(string name, byte[] bytes) =>
            new ImageEntry(SyntheticJpeg.Write(_dir, name, bytes));

        [Fact]
        public void NorthWest_WithAltitude_ReadsSignedDecimalDegrees()
        {
            var e = Entry("nw.jpg", SyntheticJpeg.WithGps(38.8977, -77.0365, 15.5));

            Assert.True(ExifGpsReader.TryReadGps(e));
            Assert.True(e.HasGps);
            Assert.Equal(38.8977, e.Latitude.Value, 4);
            Assert.Equal(-77.0365, e.Longitude.Value, 4);
            Assert.Equal(15.5, e.AltitudeHae, 2);
        }

        [Fact]
        public void SouthEast_BelowSeaLevel_NegatesLatitudeAndAltitude()
        {
            var e = Entry("se.jpg", SyntheticJpeg.WithGps(-33.8568, 151.2153, -3.25));

            Assert.True(ExifGpsReader.TryReadGps(e));
            Assert.Equal(-33.8568, e.Latitude.Value, 4);
            Assert.Equal(151.2153, e.Longitude.Value, 4);
            Assert.Equal(-3.25, e.AltitudeHae, 2);
        }

        [Fact]
        public void NoAltitudeTags_AltitudeIsZero()
        {
            var e = Entry("noalt.jpg", SyntheticJpeg.WithGps(51.5, -0.12));

            Assert.True(ExifGpsReader.TryReadGps(e));
            Assert.Equal(51.5, e.Latitude.Value, 4);
            Assert.Equal(-0.12, e.Longitude.Value, 4);
            Assert.Equal(0, e.AltitudeHae);
        }

        [Fact]
        public void JpegWithoutGps_ReturnsFalse_LeavesEntryEmpty()
        {
            var e = Entry("plain.jpg", SyntheticJpeg.WithoutGps());

            Assert.False(ExifGpsReader.TryReadGps(e));
            Assert.False(e.HasGps);
            Assert.Null(e.Latitude);
            Assert.Null(e.Longitude);
            Assert.Equal("No GPS", e.Status);
        }

        [Fact]
        public void ZeroZero_IsRejected()
        {
            var e = Entry("null-island.jpg", SyntheticJpeg.WithGps(0, 0, 10));

            Assert.False(ExifGpsReader.TryReadGps(e));
            Assert.False(e.HasGps);
        }

        [Fact]
        public void NotAnImage_ReturnsFalse()
        {
            var e = Entry("notes.jpg", System.Text.Encoding.ASCII.GetBytes("not a jpeg"));

            Assert.False(ExifGpsReader.TryReadGps(e));
            Assert.False(e.HasGps);
        }

        [Fact]
        public void MissingFile_ReturnsFalse()
        {
            var e = new ImageEntry(Path.Combine(_dir, "does-not-exist.jpg"));

            Assert.False(ExifGpsReader.TryReadGps(e));
        }
    }
}
