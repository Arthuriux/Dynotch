using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Dynotch.App.Platform;

/// <summary>
/// An app's own icon, read from its exe by the shell (SHGetFileInfo) and copied into a bitmap. The thumbnail API
/// (StorageFile.GetThumbnailAsync) returned the generic file icon for many executables.
/// </summary>
internal static class ShellIcons
{
    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_LARGEICON = 0x0;
    private const int DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public nint hbmMask;
        public nint hbmColor;
    }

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

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public short bmPlanes;
        public short bmBitsPixel;
        public nint bmBits;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(nint icon, out ICONINFO info);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(nint obj, int size, out BITMAP bitmap);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, int usage);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, char[] name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    /// <summary>
    /// The exe of a running process. Unlike Process.MainModule this also works for apps running as administrator
    /// (AnyDesk, for example) and needs no more than the right to ask for the name.
    /// </summary>
    public static string? ExePath(int pid)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// The exe for a process name saved without one (the browsers of the default list): a running process with
    /// that name, else the app's registered path (App Paths, as the Run dialog uses). Read-only.
    /// </summary>
    public static string? FindExe(string processName)
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(processName))
        {
            using (p)
            {
                if (ExePath(p.Id) is { } running)
                {
                    return running;
                }
            }
        }

        foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{processName}.exe");
                if (key?.GetValue(null) is string registered && File.Exists(registered.Trim('"')))
                {
                    return registered.Trim('"');
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }

        return null;
    }

    private static readonly Dictionary<string, (int Width, int Height, byte[] Pixels)?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The exe's icon (32 px), or null when the shell gives none. Call on the UI thread.</summary>
    public static WriteableBitmap? FromFile(string path)
    {
        if (!Cache.TryGetValue(path, out var pixels))
        {
            pixels = Read(path);
            Cache[path] = pixels;
        }

        if (pixels is not { } p)
        {
            return null;
        }

        var bitmap = new WriteableBitmap(p.Width, p.Height);
        using (var stream = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bitmap.PixelBuffer))
        {
            stream.Write(p.Pixels, 0, p.Pixels.Length);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    /// <summary>Premultiplied BGRA pixels of the icon.</summary>
    private static (int, int, byte[])? Read(string path)
    {
        var info = new SHFILEINFO();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON) == 0 || info.hIcon == 0)
        {
            return null;
        }

        try
        {
            if (!GetIconInfo(info.hIcon, out var icon))
            {
                return null;
            }

            try
            {
                if (icon.hbmColor == 0 || GetObject(icon.hbmColor, Marshal.SizeOf<BITMAP>(), out var bmp) == 0)
                {
                    return null; // monochrome icon: rare for apps, the generic glyph stays
                }

                int w = bmp.bmWidth, h = bmp.bmHeight;
                var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                var bits = new byte[w * h * 4];
                var dc = CreateCompatibleDC(0);
                try
                {
                    if (GetDIBits(dc, icon.hbmColor, 0, (uint)h, bits, ref header, DIB_RGB_COLORS) == 0)
                    {
                        return null;
                    }
                }
                finally
                {
                    DeleteDC(dc);
                }

                var hasAlpha = false;
                for (var i = 3; i < bits.Length; i += 4)
                {
                    if (bits[i] != 0)
                    {
                        hasAlpha = true;
                        break;
                    }
                }

                for (var i = 0; i < bits.Length; i += 4)
                {
                    var a = hasAlpha ? bits[i + 3] : (byte)255; // old icons without alpha: opaque
                    bits[i] = (byte)(bits[i] * a / 255);
                    bits[i + 1] = (byte)(bits[i + 1] * a / 255);
                    bits[i + 2] = (byte)(bits[i + 2] * a / 255);
                    bits[i + 3] = a;
                }

                return (w, h, bits);
            }
            finally
            {
                DeleteObject(icon.hbmColor);
                DeleteObject(icon.hbmMask);
            }
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }
}
