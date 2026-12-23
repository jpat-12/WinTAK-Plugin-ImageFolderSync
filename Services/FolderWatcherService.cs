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
    ///
    /// File-system events only put a path in a waiting list; one worker thread does the
    /// reading. That keeps the watcher's small Windows event buffer free during a burst of
    /// photos, and lets a photo wait until the camera or copy has finished writing it. A
    /// half-copied JPEG already has readable GPS, so reading too early would send a cut-off
    /// photo and never look at the finished one.
    /// </summary>
    public sealed class FolderWatcherService : IDisposable
    {
        // ── Public events (raised on the worker thread) ──────────────────────────

        /// <summary>Raised when a new image is detected (new file or on initial scan).</summary>
        public event EventHandler<ImageEntry> ImageAdded;

        /// <summary>Raised when a tracked image file is deleted from the watched folder.</summary>
        public event EventHandler<string> ImageRemoved;

        /// <summary>Raised when a tracked image file is renamed.</summary>
        public event EventHandler<(string OldPath, string NewPath)> ImageRenamed;

        // ── State ────────────────────────────────────────────────────────────────

        private sealed class Pending
        {
            public long     Length = -1;
            public DateTime WriteTimeUtc;
            public DateTime UnchangedSinceUtc;
        }

        private readonly Action<ImageEntry> _readMetadata;
        private readonly TimeSpan _settleTime;
        private readonly TimeSpan _folderRetryInterval;

        private readonly Dictionary<string, ImageEntry> _tracked =
            new Dictionary<string, ImageEntry>(StringComparer.OrdinalIgnoreCase);
        // Size and write time of each tracked file when it was read.
        private readonly Dictionary<string, (long Length, DateTime WriteTimeUtc)> _stamps =
            new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Pending> _pending =
            new Dictionary<string, Pending>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();

        private FileSystemWatcher _watcher;
        private Session _session;

        /// <summary>One Start()..Stop() run, so a worker that is still finishing cannot touch the next one.</summary>
        private sealed class Session
        {
            public string Folder;
            public bool   IncludeSubfolders;
            public volatile bool Stopped;
            public volatile bool RestartWatcher;
        }

        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(150);

        // Largest buffer Windows allows for a network folder; the 8 KB default overflows
        // after a few dozen quick files.
        private const int WatcherBufferBytes = 64 * 1024;

        public string WatchedFolder { get; private set; }
        public bool IsWatching => _session != null;

        // Supported extensions (lower-case)
        private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp",
            ".heic", ".heif", ".hif"   // HEIF from newer iPhones / Android phones
        };

        /// <param name="readMetadata">Fills in an entry's GPS position and capture time.</param>
        /// <param name="settleTime">How long a file must stay unchanged before it is read.</param>
        /// <param name="folderRetryInterval">How often to look for a folder that went away (card or drive removed).</param>
        public FolderWatcherService(Action<ImageEntry> readMetadata,
                                    TimeSpan? settleTime = null, TimeSpan? folderRetryInterval = null)
        {
            _readMetadata        = readMetadata ?? throw new ArgumentNullException(nameof(readMetadata));
            _settleTime          = settleTime ?? TimeSpan.FromSeconds(1);
            _folderRetryInterval = folderRetryInterval ?? TimeSpan.FromSeconds(3);
        }

        // ── Public API ───────────────────────────────────────────────────────────

        /// <summary>
        /// Start watching <paramref name="folderPath"/>.
        /// Performs an initial scan of existing files and then monitors for changes.
        /// </summary>
        public void Start(string folderPath, bool includeSubfolders = false)
        {
            Stop();

            if (!Directory.Exists(folderPath))
                throw new DirectoryNotFoundException($"Folder not found: {folderPath}");

            var session = new Session { Folder = folderPath, IncludeSubfolders = includeSubfolders };
            _watcher      = CreateWatcher(session);
            _session      = session;
            WatchedFolder = folderPath;

            new Thread(() => Run(session)) { IsBackground = true, Name = "ImageFolderSync" }.Start();
        }

        /// <summary>Stop watching and clear all tracked state.</summary>
        public void Stop()
        {
            if (_session != null) _session.Stopped = true;
            _session = null;

            lock (_lock)
            {
                _watcher?.Dispose();
                _watcher = null;
                _tracked.Clear();
                _stamps.Clear();
                _pending.Clear();
            }

            WatchedFolder = null;
        }

        /// <summary>Returns a snapshot of all currently-tracked entries.</summary>
        public IReadOnlyList<ImageEntry> GetTrackedEntries()
        {
            lock (_lock)
                return _tracked.Values.ToList();
        }

        // ── File-system events: note the path, leave the work to the worker ──────

        private FileSystemWatcher CreateWatcher(Session session)
        {
            var watcher = new FileSystemWatcher(session.Folder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                               NotifyFilters.LastWrite | NotifyFilters.Size,
                Filter = "*.*",
                IncludeSubdirectories = session.IncludeSubfolders,
                InternalBufferSize = WatcherBufferBytes
            };

            watcher.Created += (s, e) => { if (!session.Stopped) OnCreated(session, e.FullPath); };
            watcher.Changed += (s, e) => { if (!session.Stopped) Enqueue(e.FullPath); };
            watcher.Deleted += (s, e) => { if (!session.Stopped) OnDeleted(e.FullPath); };
            watcher.Renamed += (s, e) => { if (!session.Stopped) OnRenamed(session, e); };
            // Buffer overflow, or the folder went away: the worker makes a new watcher and
            // rescans. Photos already tracked stay tracked, so none is listed or sent twice.
            watcher.Error   += (s, e) => session.RestartWatcher = true;

            watcher.EnableRaisingEvents = true;
            return watcher;
        }

        private void OnCreated(Session session, string path)
        {
            // A folder moved in arrives as one event, with none for the photos inside it.
            if (session.IncludeSubfolders && Directory.Exists(path)) Scan(session, path);
            else Enqueue(path);
        }

        private void OnDeleted(string path)
        {
            if (!IsImageFile(path)) return;
            bool wasTracked;
            lock (_lock)
            {
                _pending.Remove(path);
                _stamps.Remove(path);
                wasTracked = _tracked.Remove(path);
            }
            if (wasTracked) ImageRemoved?.Invoke(this, path);
        }

        private void OnRenamed(Session session, RenamedEventArgs e)
        {
            bool newIsImage = IsImageFile(e.FullPath);
            bool wasTracked;

            lock (_lock)
            {
                _pending.Remove(e.OldFullPath);
                wasTracked = _tracked.TryGetValue(e.OldFullPath, out var entry);
                if (wasTracked)
                {
                    _tracked.Remove(e.OldFullPath);
                    if (newIsImage) _tracked[e.FullPath] = entry;
                    if (newIsImage && _stamps.TryGetValue(e.OldFullPath, out var stamp))
                        _stamps[e.FullPath] = stamp;
                    _stamps.Remove(e.OldFullPath);
                }
            }

            if (wasTracked && newIsImage)
                ImageRenamed?.Invoke(this, (e.OldFullPath, e.FullPath));
            else if (wasTracked)
                ImageRemoved?.Invoke(this, e.OldFullPath);
            else
                OnCreated(session, e.FullPath);   // e.g. "photo.jpg.part" -> "photo.jpg"
        }

        private void Enqueue(string path)
        {
            if (!IsImageFile(path)) return;
            lock (_lock)
            {
                // Already on the map: a later write (a viewer saving a rating) is not a new photo.
                if (_tracked.TryGetValue(path, out var existing) && existing.IsOnMap) return;
                if (!_pending.ContainsKey(path)) _pending[path] = new Pending();
            }
        }

        /// <summary>
        /// After a card is taken out and another put in, the same path can hold a different
        /// photo (two cameras both write DSC_0001.JPG). Forget tracked files that changed.
        /// </summary>
        private void ForgetReplacedFiles()
        {
            List<KeyValuePair<string, (long Length, DateTime WriteTimeUtc)>> stamps;
            lock (_lock) stamps = _stamps.ToList();
            foreach (var item in stamps)
            {
                var info = new FileInfo(item.Key);
                if (info.Exists && info.Length == item.Value.Length &&
                    info.LastWriteTimeUtc == item.Value.WriteTimeUtc) continue;
                OnDeleted(item.Key);
            }
        }

        // ── Worker ───────────────────────────────────────────────────────────────

        private void Run(Session session)
        {
            Scan(session, session.Folder);

            bool folderWasGone = false;
            var nextFolderCheckUtc = DateTime.UtcNow + _folderRetryInterval;
            while (!session.Stopped)
            {
                // Windows does not always report a removed card or lost network drive as an error.
                if (DateTime.UtcNow >= nextFolderCheckUtc)
                {
                    if (!Directory.Exists(session.Folder)) session.RestartWatcher = true;
                    nextFolderCheckUtc = DateTime.UtcNow + _folderRetryInterval;
                }

                if (session.RestartWatcher && !TryRestartWatcher(session, ref folderWasGone))
                {
                    folderWasGone = true;
                    Thread.Sleep(_folderRetryInterval);
                    continue;
                }

                foreach (var path in TakeReadyFiles(session))
                {
                    if (session.Stopped) return;
                    try { ProcessFile(session, path); }
                    catch { /* one bad photo or handler must not end the watch */ }
                }

                Thread.Sleep(PollInterval);
            }
        }

        private bool TryRestartWatcher(Session session, ref bool folderWasGone)
        {
            if (!Directory.Exists(session.Folder)) return false;
            try
            {
                session.RestartWatcher = false;
                var fresh = CreateWatcher(session);
                lock (_lock)
                {
                    if (session.Stopped) { fresh.Dispose(); return true; }
                    _watcher?.Dispose();
                    _watcher = fresh;
                }
            }
            catch
            {
                session.RestartWatcher = true;   // the folder went away again
                return false;
            }
            if (folderWasGone)
            {
                try { ForgetReplacedFiles(); }
                catch (IOException) { session.RestartWatcher = true; return false; }
                folderWasGone = false;
            }
            Scan(session, session.Folder);
            return true;
        }

        /// <summary>Queues every image already in <paramref name="folder"/>.</summary>
        private void Scan(Session session, string folder)
        {
            var folders = new Stack<string>();
            folders.Push(folder);
            while (folders.Count > 0 && !session.Stopped)
            {
                var current = folders.Pop();
                try
                {
                    foreach (var file in Directory.GetFiles(current)) Enqueue(file);
                    if (!session.IncludeSubfolders) continue;
                    foreach (var sub in Directory.GetDirectories(current))
                        // Skip links: one that points back up the tree would never end.
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0)
                            folders.Push(sub);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }   // e.g. "System Volume Information" on a card
            }
        }

        /// <summary>Files that have stopped growing and are no longer held open for writing, oldest first.</summary>
        private List<string> TakeReadyFiles(Session session)
        {
            List<KeyValuePair<string, Pending>> waiting;
            lock (_lock) waiting = _pending.ToList();

            var ready = new List<KeyValuePair<string, Pending>>();
            foreach (var item in waiting)
            {
                if (session.Stopped) break;
                var info = new FileInfo(item.Key);
                bool exists;
                long length = 0;
                var writeTime = default(DateTime);
                try
                {
                    exists = info.Exists;
                    if (exists) { length = info.Length; writeTime = info.LastWriteTimeUtc; }
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                if (!exists)
                {
                    lock (_lock) _pending.Remove(item.Key);
                    continue;
                }

                var p   = item.Value;
                var now = DateTime.UtcNow;
                if (length != p.Length || writeTime != p.WriteTimeUtc)
                {
                    p.Length            = length;
                    p.WriteTimeUtc      = writeTime;
                    p.UnchangedSinceUtc = now;
                    continue;
                }
                if (length > 0 && now - p.UnchangedSinceUtc >= _settleTime && NoWriterHasItOpen(item.Key))
                    ready.Add(item);
            }

            lock (_lock)
                foreach (var item in ready) _pending.Remove(item.Key);
            return ready.OrderBy(i => i.Value.WriteTimeUtc).Select(i => i.Key).ToList();
        }

        private static bool NoWriterHasItOpen(string path)
        {
            try
            {
                // FileShare.Read refuses while another program has the file open for writing.
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private void ProcessFile(Session session, string filePath)
        {
            var contentHash = SentImageStore.TryHashFile(filePath);
            if (contentHash == null)
            {
                Enqueue(filePath);   // locked again since the check; try later
                return;
            }

            var info = new FileInfo(filePath);
            var stamp = (info.Length, info.LastWriteTimeUtc);
            bool replaced;
            var entry = new ImageEntry(filePath, contentHash);
            lock (_lock)
            {
                if (session.Stopped) return;
                replaced = _tracked.TryGetValue(filePath, out var existing);
                if (replaced && (existing.IsOnMap || existing.ContentHash == contentHash)) return;
                _tracked[filePath] = entry;
                _stamps[filePath]  = stamp;
            }

            if (replaced) ImageRemoved?.Invoke(this, filePath);   // re-saved with GPS added
            _readMetadata(entry);
            if (!session.Stopped) ImageAdded?.Invoke(this, entry);
        }

        private static bool IsImageFile(string path)
        {
            // macOS leaves a "._IMG_0001.JPG" stub next to every photo it copies to a card.
            return SupportedExtensions.Contains(Path.GetExtension(path)) &&
                   !Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal);
        }

        public void Dispose() => Stop();
    }
}
