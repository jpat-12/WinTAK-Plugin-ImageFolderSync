using System;
using System.IO;

namespace ImageFolderSync.Models
{
    /// <summary>
    /// Represents a single image file tracked by the folder watcher.
    /// </summary>
    public class ImageEntry
    {
        /// <summary>Unique CoT UID used for this image's map marker.</summary>
        public string Uid { get; }

        /// <summary>SHA-256 of the file contents (lower-case hex), or null if it could not be read.</summary>
        public string ContentHash { get; }

        /// <summary>Full path to the image file on disk.</summary>
        public string FilePath { get; }

        /// <summary>File name only, used as the callsign / display label.</summary>
        public string FileName => Path.GetFileName(FilePath);

        /// <summary>Latitude extracted from EXIF GPS data. Null if unavailable.</summary>
        public double? Latitude { get; set; }

        /// <summary>Longitude extracted from EXIF GPS data. Null if unavailable.</summary>
        public double? Longitude { get; set; }

        /// <summary>Altitude (metres HAE) from EXIF, or 0 if unavailable.</summary>
        public double AltitudeHae { get; set; }

        /// <summary>UTC timestamp when the image was detected / added.</summary>
        public DateTime DetectedAt { get; }

        /// <summary>
        /// UTC time the photo was taken: EXIF DateTimeOriginal, else the file's last-write time.
        /// Null until the file has been read (PhotoMetadataReader). Used by the time-window filter.
        /// </summary>
        public DateTime? TakenAtUtc { get; set; }

        /// <summary>Local-time label for the thumbnail strip, or empty when the time is unknown.</summary>
        public string TakenAtLabel =>
            TakenAtUtc.HasValue ? TakenAtUtc.Value.ToLocalTime().ToString("MM-dd HH:mm") : string.Empty;

        /// <summary>True when the marker has been successfully sent to the WinTAK map.</summary>
        public bool IsOnMap { get; set; }

        /// <summary>True when the image file contains valid GPS coordinates.</summary>
        public bool HasGps => Latitude.HasValue && Longitude.HasValue;

        /// <summary>Human-readable status shown in the dock-pane list.</summary>
        public string Status
        {
            get
            {
                if (!HasGps) return "No GPS";
                return IsOnMap ? "On Map" : "Pending";
            }
        }

        public ImageEntry(string filePath, string contentHash = null)
        {
            FilePath = filePath;
            ContentHash = contentHash;
            // A UID derived from the contents keeps the same marker for the same photo
            // across restarts instead of creating a duplicate each time the folder is rescanned.
            Uid = contentHash != null && contentHash.Length >= 32
                ? $"imagefoldersync-{contentHash.Substring(0, 32)}"
                : $"imagefoldersync-{Guid.NewGuid():N}";
            DetectedAt = DateTime.UtcNow;
        }

        public override string ToString() => $"{FileName} ({Status})";
    }
}
