using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MetadataExtractor.Formats.Exif;

namespace GeoLookup.Ui;

/// <summary>Decodes JPG/HEIC through WIC (HEIC needs the Windows "HEIF Image Extensions") and applies EXIF orientation.</summary>
public static class ImageLoader
{
    /// <param name="maxSize">Longest side to decode to (0 = full size). Smaller is faster and uses less memory.</param>
    public static BitmapSource? Load(string path, int maxSize)
    {
        try
        {
            int orientation = ReadOrientation(path);

            // Load from a stream that is closed straight after decoding, so the file is never left locked
            // (it may be moved or deleted next) and WPF's per-URI image cache can't serve a stale picture.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = stream;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (maxSize > 0)
            {
                var (w, h) = PixelSize(path);
                bool landscape = w >= h;
                if (Math.Max(w, h) > maxSize)
                {
                    if (landscape) bmp.DecodePixelWidth = maxSize; else bmp.DecodePixelHeight = maxSize;
                }
            }
            bmp.EndInit();

            BitmapSource result = bmp;
            Transform? t = orientation switch
            {
                2 => new ScaleTransform(-1, 1),
                3 => new RotateTransform(180),
                4 => new ScaleTransform(1, -1),
                5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
                6 => new RotateTransform(90),
                7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
                8 => new RotateTransform(270),
                _ => null,
            };
            if (t is not null) result = new TransformedBitmap(bmp, t);
            result.Freeze();
            return result;
        }
        catch (Exception) { return null; } // no codec or unreadable
    }

    private static (int W, int H) PixelSize(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None).Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception) { return (0, 0); }
    }

    public static int ReadOrientation(string path)
    {
        try
        {
            var ifd0 = MetadataExtractor.ImageMetadataReader.ReadMetadata(path).OfType<ExifIfd0Directory>().FirstOrDefault();
            return ifd0 is not null && MetadataExtractor.DirectoryExtensions.TryGetInt32(ifd0, ExifDirectoryBase.TagOrientation, out int o) ? o : 1;
        }
        catch (Exception) { return 1; }
    }
}
