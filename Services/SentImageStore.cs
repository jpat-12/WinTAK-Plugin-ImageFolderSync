using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Remembers which photos have already been sent over the network, keyed by the
    /// SHA-256 of the file contents, so a restart (which rescans the watched folder)
    /// does not send every photo to every TAK user again. The record survives renames
    /// and moves because it does not depend on the path.
    /// </summary>
    public sealed class SentImageStore
    {
        private readonly string _path;
        private readonly HashSet<string> _sent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();

        public SentImageStore(string path)
        {
            _path = path;
            Load();
        }

        public int Count
        {
            get { lock (_lock) return _sent.Count; }
        }

        public bool Contains(string contentHash)
        {
            if (string.IsNullOrEmpty(contentHash)) return false;
            lock (_lock) return _sent.Contains(contentHash);
        }

        /// <summary>Records <paramref name="contentHash"/> as sent. Returns false if it was already recorded.</summary>
        public bool Add(string contentHash)
        {
            if (!IsHash(contentHash)) return false;
            lock (_lock)
            {
                if (!_sent.Add(contentHash)) return false;
                try
                {
                    var dir = Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(_path, contentHash.ToLowerInvariant() + Environment.NewLine, Encoding.ASCII);
                }
                catch (IOException) { /* still remembered for this session */ }
                catch (UnauthorizedAccessException) { }
                return true;
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_path)) return;
                foreach (var line in File.ReadAllLines(_path))
                {
                    var hash = line.Trim();
                    if (IsHash(hash)) _sent.Add(hash);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool IsHash(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (var c in value)
                if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        /// <summary>
        /// SHA-256 of the file as lower-case hex, or null if the file cannot be read
        /// (for example while the camera software is still writing it).
        /// </summary>
        public static string TryHashFile(string filePath, int attempts = 3, int retryDelayMs = 500)
        {
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sha = SHA256.Create())
                    {
                        var bytes = sha.ComputeHash(stream);
                        var sb = new StringBuilder(bytes.Length * 2);
                        foreach (var b in bytes) sb.Append(b.ToString("x2"));
                        return sb.ToString();
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { return null; }

                if (i + 1 < attempts) System.Threading.Thread.Sleep(retryDelayMs);
            }
            return null;
        }
    }
}
