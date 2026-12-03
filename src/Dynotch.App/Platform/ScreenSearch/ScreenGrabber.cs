using System.Runtime.InteropServices;
using Dynotch.Core.Layout;
using Dynotch.Core.ScreenSearch;

namespace Dynotch.App.Platform.ScreenSearch;

/// <summary>Takes a still image of a screen rectangle (GDI BitBlt). Windows excluded from capture are not included.</summary>
internal static class ScreenGrabber
{
    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint hdc, ref BITMAPINFOHEADER bmi, uint usage, out nint bits, nint section, uint offset);

    /// <summary>Captures <paramref name="rect"/> (virtual-screen pixels).</summary>
    public static ScreenImage Capture(PixelRect rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ArgumentException("Empty capture rectangle.", nameof(rect));
        }

        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = rect.Width,
            biHeight = -rect.Height, // top-down rows
            biPlanes = 1,
            biBitCount = 32,
        };
        var bitmap = CreateDIBSection(screen, ref header, 0, out var bits, 0, 0);
        try
        {
            if (bitmap == 0)
            {
                throw new InvalidOperationException("CreateDIBSection failed.");
            }

            var old = SelectObject(memory, bitmap);
            var ok = BitBlt(memory, 0, 0, rect.Width, rect.Height, screen, rect.X, rect.Y, SRCCOPY | CAPTUREBLT);
            SelectObject(memory, old);
            if (!ok)
            {
                throw new InvalidOperationException("BitBlt failed.");
            }

            var bytes = new byte[rect.Width * rect.Height * 4];
            Marshal.Copy(bits, bytes, 0, bytes.Length);
            for (var i = 3; i < bytes.Length; i += 4)
            {
                bytes[i] = 255; // GDI leaves alpha undefined: the screen is opaque
            }

            return new ScreenImage(bytes, rect.Width, rect.Height);
        }
        finally
        {
            if (bitmap != 0)
            {
                DeleteObject(bitmap);
            }

            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }
}
