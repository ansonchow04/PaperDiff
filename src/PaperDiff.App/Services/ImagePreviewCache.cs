using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PaperDiff.Core.Models;

namespace PaperDiff.App.Services;

public static class ImagePreviewCache
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, BitmapImage> Cache = new(StringComparer.Ordinal);

    public static void Clear()
    {
        lock (Gate)
        {
            Cache.Clear();
        }
    }

    public static ImageSource? Load(InlineImageData image, out string? error)
    {        error = null;
        if (!image.HasBytes)
        {
            error = "图片数据为空或为外链，无法在本地预览。";
            return null;
        }

        var targetWidth = (int)Math.Clamp(
            image.DisplayWidthPx > 0 ? image.DisplayWidthPx * 2 : 1200,
            240,
            1600);
        var key = string.IsNullOrWhiteSpace(image.Hash)
            ? $"{image.ContentType}:{image.Bytes.Length}:{image.Bytes[0]}:{image.Bytes[^1]}:{targetWidth}"
            : $"{image.Hash}:{targetWidth}";
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
        }

        try
        {
            using var stream = new MemoryStream(image.Bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = targetWidth;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            lock (Gate)
            {
                Cache[key] = bitmap;
            }
            return bitmap;
        }
        catch (Exception ex)
        {
            error = $"图片格式无法预览（{image.ContentType}）：{ex.Message}";
            return null;
        }
    }
}
