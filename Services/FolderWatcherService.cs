using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using ImageFolderSync.Models;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Watches a folder for new or changed image files and raises events so the
    /// dock-pane ViewModel can post CoT markers to the WinTAK map.
    /// </summary>
    public sealed class FolderWatcherService : IDisposable
    {
        // ── Public events ────────────────────────────────────────────────────────

        /// <summary>Raised when a new image is detected (new file or on initial scan).</summary>
        public event EventHandler<ImageEntry> ImageAdded;

        /// <summary>Raised when a tracked image file is deleted from the watched folder.</summary>
        public event EventHandler<string> ImageRemoved;

        /// <summary>Raised when a tracked image file is renamed.</summary>
        public event EventHandler<(string OldPath, string NewPath)> ImageRenamed;

        // ── State ────────────────────────────────────────────────────────────────

        private FileSystemWatcher _watcher;
        private readonly Dictionary<string, ImageEntry> _tracked =
            new Dictionary<string, ImageEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();

        // Delay before processing a Created/Changed event — lets the OS finish
        // writing the file before we try to open it.
        private static readonly TimeSpan WriteSettleDelay = TimeSpan.FromMilliseconds(750);

        public string WatchedFolder { get; private set; }
        public bool IsWatching => _watcher != null;

        // Supported extensions (lower-case)
        private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp",
            ".heic", ".heif", ".hif"   // HEIF from newer iPhones / Android phones
        };

        // ── Public API ───────────────────────────────────────────────────────────

        /// <summary>
        /// Start watching <paramref name="folderPath"/>.
        /// Performs an initial scan of existing files and then monitors for changes.
        /// </summary>
        public void Start(string folderPath)
        {
            Stop();

            if (!Directory.Exists(folderPath))
                throw new DirectoryNotFoundException($"Folder not found: {folderPath}");

            WatchedFolder = folderPath;

            _watcher = new FileSystemWatcher(folderPath)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                Filter = "*.*",
                IncludeSubdirectories = false,
                EnableRaisingEvents = false  // enable after wiring events
            };

            _watcher.Created += OnFileCreated;
            _watcher.Deleted += OnFileDeleted;
            _watcher.Renamed += OnFileRenamed;
            _watcher.Changed += OnFileChanged;
            _watcher.Error   += OnWatcherError;

            _watcher.EnableRaisingEvents = true;

            // Scan existing files on a background thread so we don't block the UI
            ThreadPool.QueueUserWorkItem(_ => ScanExistingFiles(folderPath));
        }

        /// <summary>Stop watching and clear all tracked state.</summary>
        public void Stop()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Created -= OnFileCreated;
                _watcher.Deleted -= OnFileDeleted;
                _watcher.Renamed -= OnFileRenamed;
                _watcher.Changed -= OnFileChanged;
                _watcher.Error   -= OnWatcherError;
                _watcher.Dispose();
                _watcher = null;
            }

            lock (_lock)
                _tracked.Clear();

            WatchedFolder = null;
        }

        /// <summary>Returns a snapshot of all currently-tracked entries.</summary>
        public IReadOnlyList<ImageEntry> GetTrackedEntries()
        {
            lock (_lock)
                return _tracked.Values.ToList();
        }

        // ── File-system event handlers ───────────────────────────────────────────

        private void OnFileCreated(object sender, FileSystemEventArgs e)
        {
            if (!IsImageFile(e.FullPath)) return;

            // Wait for the write to settle
            Thread.Sleep(WriteSettleDelay);
            ProcessNewFile(e.FullPath);
        }

        private void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            // Treat a change as a potential new GPS-tagged re-save; only process
            // if the file wasn't already successfully placed on the map.
            if (!IsImageFile(e.FullPath)) return;

            lock (_lock)
            {
                if (_tracked.TryGetValue(e.FullPath, out var existing) && existing.IsOnMap)
                    return;  // already on map, ignore the write event
            }

            Thread.Sleep(WriteSettleDelay);
            ProcessNewFile(e.FullPath);
        }

        private void OnFileDeleted(object sender, FileSystemEventArgs e)
        {
            if (!IsImageFile(e.FullPath)) return;

            lock (_lock)
            {
                if (!_tracked.ContainsKey(e.FullPath)) return;
                _tracked.Remove(e.FullPath);
            }

            ImageRemoved?.Invoke(this, e.FullPath);
        }

        private void OnFileRenamed(object sender, RenamedEventArgs e)
        {
            bool oldIsImage = IsImageFile(e.OldFullPath);
            bool newIsImage = IsImageFile(e.FullPath);

            if (!oldIsImage && !newIsImage) return;

            lock (_lock)
            {
                if (oldIsImage && _tracked.TryGetValue(e.OldFullPath, out var entry))
                {
                    _tracked.Remove(e.OldFullPath);

                    if (newIsImage)
                        _tracked[e.FullPath] = entry;
                }
            }

            if (oldIsImage && newIsImage)
                ImageRenamed?.Invoke(this, (e.OldFullPath, e.FullPath));
            else if (oldIsImage)
                ImageRemoved?.Invoke(this, e.OldFullPath);
            else
                ProcessNewFile(e.FullPath);
        }

        private void OnWatcherError(object sender, ErrorEventArgs e)
        {
            // The watch buffer overflowed or the directory was deleted.
            // Re-start to recover.
            var folder = WatchedFolder;
            Stop();
            if (folder != null && Directory.Exists(folder))
                Start(folder);
        }

        // ── Internal helpers ─────────────────────────────────────────────────────

        private void ScanExistingFiles(string folder)
        {
            try
            {
                var files = Directory.GetFiles(folder)
                    .Where(IsImageFile)
                    .OrderBy(f => new FileInfo(f).CreationTimeUtc);

                foreach (var file in files)
                    ProcessNewFile(file);
            }
            catch { /* folder disappeared between Start() and scan */ }
        }

        private void ProcessNewFile(string filePath)
        {
            lock (_lock)
            {
                if (_tracked.ContainsKey(filePath)) return;
            }

            var contentHash = SentImageStore.TryHashFile(filePath);

            ImageEntry entry;
            lock (_lock)
            {
                if (_tracked.ContainsKey(filePath)) return;
                entry = new ImageEntry(filePath, contentHash);
                _tracked[filePath] = entry;
            }

            PhotoMetadataReader.TryRead(entry);
            ImageAdded?.Invoke(this, entry);
        }

        private static bool IsImageFile(string path)
        {
            var ext = Path.GetExtension(path);
            return SupportedExtensions.Contains(ext);
        }

        public void Dispose() => Stop();
    }
}
