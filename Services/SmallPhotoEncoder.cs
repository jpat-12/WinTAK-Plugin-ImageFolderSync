using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageFolderSync.Services
{
    /// <summary>Makes the <see cref="SmallPhoto"/> of a photo file with Windows' own image codecs.</summary>
    public static class SmallPhotoEncoder
    {
        // Decoding straight to about this width is much cheaper than decoding a 24 MP photo in full.
        private const int DecodeWidth = 1280;

        /// <summary>
        /// Returns a small JPEG with no metadata, or null when Windows can't decode the file (such
        /// as HEIC without the HEIF extension) or it can't be made small enough.
        /// <paramref name="fromHeif"/>: the file was converted from HEIC, so it is already upright.
        /// </summary>
        public static byte[] TryCreate(string path, bool fromHeif = false)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // The copy has no EXIF, so turn the picture the way EXIF says. Windows already
                    // turns HEIC when it decodes it.
                    int orientation = 1;
                    if (!fromHeif && !HeifExifReader.IsHeifExtension(path) && !HeifExifReader.LooksLikeHeif(stream))
                        orientation = TiffExifParser.Parse(JpegExifReader.TryReadExifTiff(stream))?.Orientation ?? 1;

                    var picture = Turn(Decode(stream), orientation);
                    return SmallPhoto.Build((side, quality) => Encode(picture, side, quality));
                }
            }
            catch (Exception)
            {
                return null;   // no codec for it, or a bad file: the marker still goes out
            }
        }

        private static BitmapSource Decode(Stream stream)
        {
            stream.Position = 0;
            int width = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).PixelWidth;

            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = Math.Min(width, DecodeWidth);
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }

        private static BitmapSource Turn(BitmapSource source, int orientation)
        {
            bool mirror = orientation == 2 || orientation == 4 || orientation == 5 || orientation == 7;
            int degrees = orientation == 3 || orientation == 4 ? 180
                        : orientation == 6 || orientation == 7 ? 90
                        : orientation == 5 || orientation == 8 ? 270 : 0;
            if (!mirror && degrees == 0) return source;

            var steps = new TransformGroup();
            if (mirror) steps.Children.Add(new ScaleTransform(-1, 1));
            if (degrees != 0) steps.Children.Add(new RotateTransform(degrees));
            return new TransformedBitmap(source, steps);
        }

        private static byte[] Encode(BitmapSource picture, int maxSide, int quality)
        {
            double scale = SmallPhoto.Scale(picture.PixelWidth, picture.PixelHeight, maxSide);
            var small = new TransformedBitmap(picture, new ScaleTransform(scale, scale));

            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(small, PixelFormats.Bgr24, null, 0)));
            using (var output = new MemoryStream())
            {
                encoder.Save(output);
                return output.ToArray();
            }
        }
    }
}
