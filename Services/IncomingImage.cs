using System;
using System.IO;
using System.Linq;

namespace ImageFolderSync.Services
{
    /// <summary>
    /// Validation and storage for photos that arrive inline in a CoT event, in an
    /// <c>&lt;image&gt;</c> detail holding base64 data (<c>b-i-x-i</c>, or a marker from this plugin).
    /// Kept free of WinTAK types so it can be unit tested.
    /// </summary>
    public static class IncomingImage
    {
        /// <summary>Largest decoded photo accepted from the network.</summary>
        public const int MaxImageBytes = 20 * 1024 * 1024;

        /// <summary>
        /// Decodes base64 image data and checks it is a JPEG or PNG. Returns null for
        /// anything else (bad base64, too large, unknown format).
        /// </summary>
        public static byte[] TryDecode(string base64, out string extension)
        {
            extension = null;
            if (string.IsNullOrWhiteSpace(base64)) return null;

            // Base64 is 4/3 the size of the data; reject before allocating.
            if (base64.Length > (MaxImageBytes / 3 + 1) * 4 + 1024) return null;

            byte[] bytes;
            try { bytes = Convert.FromBase64String(base64.Trim()); }
            catch (FormatException) { return null; }

            if (bytes.Length == 0 || bytes.Length > MaxImageBytes) return null;

            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                extension = ".jpg";
            else if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                     && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
                extension = ".png";
            else
                return null;

            return bytes;
        }

        /// <summary>
        /// A folder/file name derived from a CoT uid that cannot escape the attachments
        /// folder: path separators, "..", and other invalid characters are replaced.
        /// </summary>
        public static string SafeName(string uid)
        {
            if (string.IsNullOrWhiteSpace(uid)) return "image";
            var invalid = Path.GetInvalidFileNameChars();
            var chars = uid.Select(c => invalid.Contains(c) || c == '/' || c == '\\' || char.IsControl(c) ? '_' : c).ToArray();
            var name = new string(chars).Trim().Trim('.');
            if (name.Length == 0) return "image";
            return name.Length > 100 ? name.Substring(0, 100) : name;
        }

        /// <summary>True when the marker already has a file in its attachments folder.</summary>
        public static bool HasAttachment(string attachmentsRoot, string uid)
        {
            var dir = Path.Combine(attachmentsRoot, SafeName(uid));
            return Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any();
        }

        /// <summary>
        /// Writes the photo to <c>attachmentsRoot\&lt;uid&gt;\&lt;uid&gt;.ext</c> (the folder
        /// layout WinTAK uses for marker attachments) and returns the path.
        /// </summary>
        public static string Save(string attachmentsRoot, string uid, byte[] bytes, string extension)
        {
            var name = SafeName(uid);
            var dir = Path.Combine(attachmentsRoot, name);
            var fullRoot = Path.GetFullPath(attachmentsRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(dir).StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Attachment path escapes the attachments folder.");

            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name + extension);
            File.WriteAllBytes(path, bytes);
            return path;
        }
    }
}
