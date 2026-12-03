using Dynotch.Core.Layout;

namespace Dynotch.Core.ScreenSearch;

/// <summary>A BGRA8 image (top-down rows, 4 bytes per pixel).</summary>
public sealed record ScreenImage(byte[] Bgra, int Width, int Height)
{
    public int Stride => Width * 4;

    /// <summary>Copies a rectangle (clamped to the image). Returns null when the rectangle is empty.</summary>
    public ScreenImage? Crop(PixelRect rect)
    {
        var x = Math.Clamp(rect.X, 0, Width);
        var y = Math.Clamp(rect.Y, 0, Height);
        var w = Math.Clamp(rect.Right, 0, Width) - x;
        var h = Math.Clamp(rect.Bottom, 0, Height) - y;
        if (w <= 0 || h <= 0)
        {
            return null;
        }

        var bytes = new byte[w * h * 4];
        for (var row = 0; row < h; row++)
        {
            Buffer.BlockCopy(Bgra, ((y + row) * Stride) + (x * 4), bytes, row * w * 4, w * 4);
        }

        return new ScreenImage(bytes, w, h);
    }
}

public sealed record OcrWord(string Text, PixelRect Bounds);

public sealed record OcrLine(string Text, IReadOnlyList<OcrWord> Words);

public sealed record OcrResult(IReadOnlyList<OcrLine> Lines, string? Language)
{
    public static OcrResult Empty { get; } = new([], null);

    /// <summary>Lines joined with new lines.</summary>
    public string Text => string.Join(Environment.NewLine, Lines.Select(l => l.Text));

    public IEnumerable<OcrWord> Words => Lines.SelectMany(l => l.Words);
}

/// <summary>Local OCR (Windows.Media.Ocr). Runs on the device only.</summary>
public interface IOcrProvider
{
    /// <summary>Recognizer languages installed in Windows (BCP-47 tags).</summary>
    IReadOnlyList<(string Tag, string Name)> AvailableLanguages { get; }

    /// <param name="language">BCP-47 tag, or null for the user's profile languages.</param>
    Task<OcrResult> RecognizeAsync(ScreenImage image, string? language, CancellationToken cancellationToken = default);
}

/// <summary>Decodes QR codes from an image (local).</summary>
public interface IQrDecoder
{
    /// <summary>Texts of every QR code found (empty when none).</summary>
    IReadOnlyList<string> Decode(ScreenImage image);
}
