using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using ImageFolderSync.Models;
using ImageFolderSync.Services;
using Xunit;

namespace ImageFolderSync.Core.Tests
{
    /// <summary>Runs the real watcher on a temporary folder. "Photos" are a few made-up bytes.</summary>
    public sealed class FolderWatcherServiceTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "ifs-" + Guid.NewGuid().ToString("N"));
        private readonly ConcurrentQueue<(string Name, long LengthWhenRead)> _added =
            new ConcurrentQueue<(string, long)>();
        private readonly ConcurrentQueue<string> _removed = new ConcurrentQueue<string>();
        private readonly FolderWatcherService _watcher;

        public FolderWatcherServiceTests()
        {
            Directory.CreateDirectory(_dir);
            _watcher = new FolderWatcherService(
                e => { e.Latitude = 1; e.Longitude = 2; },
                settleTime: TimeSpan.FromMilliseconds(500),
                folderRetryInterval: TimeSpan.FromMilliseconds(100));
            _watcher.ImageAdded += (s, e) =>
            {
                _added.Enqueue((e.FileName, new FileInfo(e.FilePath).Length));
                e.IsOnMap = true;   // what the dock pane does once the marker is posted
            };
            _watcher.ImageRemoved += (s, path) => _removed.Enqueue(Path.GetFileName(path));
        }

        public void Dispose()
        {
            _watcher.Dispose();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        private string Photo(string relative, string content)
        {
            var path = Path.Combine(_dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content);
            return path;
        }

        private static void WaitFor(Func<bool> condition, string what)
        {
            var end = DateTime.UtcNow.AddSeconds(20);
            while (!condition())
            {
                Assert.True(DateTime.UtcNow < end, "timed out waiting for " + what);
                Thread.Sleep(25);
            }
        }

        private string[] Names => _added.Select(a => a.Name).OrderBy(n => n).ToArray();

        [Fact]
        public void FindsExistingAndNewPhotos_AndIgnoresOtherFiles()
        {
            Photo("old.jpg", "old");
            Photo("notes.txt", "x");
            Photo("._old.jpg", "mac stub");
            _watcher.Start(_dir);
            WaitFor(() => _added.Count == 1, "the existing photo");
            Photo("new.HEIC", "new");
            WaitFor(() => _added.Count == 2, "the new photo");
            Assert.Equal(new[] { "new.HEIC", "old.jpg" }, Names);
        }

        [Fact]
        public void PhotoStillBeingCopied_IsReadOnlyWhenComplete()
        {
            _watcher.Start(_dir);
            var path = Path.Combine(_dir, "slow.jpg");
            var chunk = Encoding.ASCII.GetBytes(new string('x', 1000));
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
                for (int i = 0; i < 15; i++)
                {
                    f.Write(chunk, 0, chunk.Length);
                    f.Flush(true);
                    Assert.Empty(_added);
                    Thread.Sleep(100);
                }
            WaitFor(() => _added.Count == 1, "the finished photo");
            Assert.Equal(15000, _added.Single().LengthWhenRead);
        }

        [Fact]
        public void Burst_IsReportedOncePerPhoto()
        {
            _watcher.Start(_dir);
            for (int i = 0; i < 400; i++) Photo($"DSC_{i:0000}.JPG", "photo " + i);
            WaitFor(() => _added.Count >= 400, "400 photos");
            Thread.Sleep(700);
            Assert.Equal(400, _added.Count);
            Assert.Equal(400, Names.Distinct().Count());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Subfolders_OnlyWhenAsked(bool include)
        {
            Photo("top.jpg", "top");
            Photo(Path.Combine("100CANON", "IMG_0001.JPG"), "one");
            _watcher.Start(_dir, include);
            WaitFor(() => _added.Count == (include ? 2 : 1), "the existing photos");

            // The camera starts a new folder while we are watching.
            Photo(Path.Combine("101CANON", "IMG_0002.JPG"), "two");
            if (include) WaitFor(() => _added.Count == 3, "the photo in the new folder");
            Thread.Sleep(900);
            Assert.Equal(include ? 3 : 1, _added.Count);
        }

        [Fact]
        public void TemporaryNameRenamedToPhoto_IsPickedUp()
        {
            _watcher.Start(_dir);
            var part = Photo("IMG_1.jpg.part", "photo");
            Thread.Sleep(300);
            File.Move(part, Path.Combine(_dir, "IMG_1.jpg"));
            WaitFor(() => _added.Count == 1, "the renamed photo");
        }

        [Fact]
        public void DeletedPhoto_IsRemoved()
        {
            var path = Photo("a.jpg", "a");
            _watcher.Start(_dir);
            WaitFor(() => _added.Count == 1, "the photo");
            File.Delete(path);
            WaitFor(() => _removed.Count == 1, "the removal");
            Assert.Empty(_watcher.GetTrackedEntries());
        }

        [Fact]
        public void CardTakenOutAndAnotherPutIn_ReadsTheNewPhotosOnly()
        {
            Photo("DSC_0001.JPG", "first camera");
            var kept = Photo("DSC_0002.JPG", "same photo");
            var keptTime = File.GetLastWriteTimeUtc(kept);
            _watcher.Start(_dir);
            WaitFor(() => _added.Count == 2, "the first card");

            // Same names, but only DSC_0001 holds a different photo.
            var away = _dir + "-away";
            Directory.Move(_dir, away);
            Thread.Sleep(500);
            File.WriteAllText(Path.Combine(away, "DSC_0001.JPG"), "second camera");
            Directory.Move(away, _dir);
            Assert.Equal(keptTime, File.GetLastWriteTimeUtc(kept));

            WaitFor(() => _added.Count == 3, "the second card's photo");
            Thread.Sleep(900);
            Assert.Equal(new[] { "DSC_0001.JPG", "DSC_0001.JPG", "DSC_0002.JPG" }, Names);
            Assert.Equal(new[] { "DSC_0001.JPG" }, _removed.ToArray());
        }

        [Fact]
        public void Stop_EndsTheWatch()
        {
            _watcher.Start(_dir);
            _watcher.Stop();
            Photo("late.jpg", "late");
            Thread.Sleep(1200);
            Assert.Empty(_added);
            Assert.False(_watcher.IsWatching);
        }
    }
}
