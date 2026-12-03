using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Dynotch.App.Island;

/// <summary>Decodes encoded images (PNG/JPEG bytes) once per byte array instance.</summary>
internal static class ImageDecoder
{
    private static readonly ConditionalWeakTable<byte[], BitmapImage> Cache = new();

    /// <summary>Returns null for empty/invalid data. Must be called on the UI thread.</summary>
    public static async Task<BitmapImage?> DecodeAsync(byte[]? bytes, int decodeWidth)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        if (Cache.TryGetValue(bytes, out var cached))
        {
            return cached;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var image = new BitmapImage { DecodePixelWidth = decodeWidth, DecodePixelType = DecodePixelType.Logical };
            await image.SetSourceAsync(stream);
            Cache.AddOrUpdate(bytes, image);
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
