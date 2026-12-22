using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnackPOS.Core.Catalog;

namespace SnackPOS.App.Infrastructure;

/// <summary>
/// Menu item photos: turns a picture file into a small JPEG for the database, and turns stored bytes back into an
/// image for the screen (cached, so the sell screen does not decode every photo each time it is shown).
/// </summary>
public static class Photos
{
    /// <summary>Longest side of a stored photo, in pixels. Tiles show photos at about 300×120 at most.</summary>
    private const int MaxSide = 640;
    private const int JpegQuality = 85;

    /// <summary>File types offered in the "choose a photo" dialog.</summary>
    public const string FileFilter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.heic;*.webp|All files|*.*";

    /// <summary>
    /// Reads a picture file, turns it the right way up (phone photos store their rotation separately), shrinks it
    /// and encodes it as JPEG. Throws if the file is not a picture Windows can read.
    /// </summary>
    public static byte[] PrepareFromFile(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];

        BitmapSource image = frame;
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(frame.PixelWidth, frame.PixelHeight));
        if (scale < 1.0) image = new TransformedBitmap(image, new ScaleTransform(scale, scale));

        var rotation = ExifRotation(frame);
        if (rotation != 0) image = new TransformedBitmap(image, new RotateTransform(rotation));

        // JPEG has no transparency: put transparent pictures (PNG logos) on white.
        if (image.Format != PixelFormats.Bgr24 && image.Format != PixelFormats.Bgr32)
            image = new FormatConvertedBitmap(Flatten(image), PixelFormats.Bgr24, null, 0);

        var encoder = new JpegBitmapEncoder { QualityLevel = JpegQuality };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static readonly Dictionary<long, (string Stamp, ImageSource Image)> Cache = [];

    /// <summary>The item's photo for display, or null if it has none (or it cannot be read).</summary>
    public static ImageSource? For(MenuItem item, CatalogService catalog)
    {
        if (item.PhotoUpdatedAt is not { } stamp) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(item.Id, out var hit) && hit.Stamp == stamp) return hit.Image;
        }
        var bytes = catalog.GetMenuItemPhoto(item.Id);
        var image = bytes is null ? null : ToImage(bytes);
        if (image is null) return null;
        lock (Cache) Cache[item.Id] = (stamp, image);
        return image;
    }

    /// <summary>Decodes stored photo bytes into a frozen image, or null if they cannot be read.</summary>
    public static ImageSource? ToImage(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A fill brush for a photo (cropped to fill, like a cover image), or null.</summary>
    public static Brush? ToBrush(ImageSource? image)
    {
        if (image is null) return null;
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }

    /// <summary>Clockwise rotation stored in a photo's EXIF orientation tag (0 if none).</summary>
    private static double ExifRotation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("/app1/ifd/{ushort=274}") is ushort orientation)
                return orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            // No readable metadata (PNG, BMP, …): keep as is.
        }
        return 0;
    }

    /// <summary>Draws the picture on a white background (removes transparency).</summary>
    private static BitmapSource Flatten(BitmapSource image)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new System.Windows.Rect(0, 0, image.PixelWidth, image.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, rect);
            dc.DrawImage(image, rect);
        }
        var target = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }
}
