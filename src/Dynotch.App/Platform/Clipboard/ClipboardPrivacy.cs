using System.Runtime.InteropServices;

namespace Dynotch.App.Platform.Clipboard;

/// <summary>
/// Honors the clipboard formats apps use to keep sensitive content (passwords, OTP codes) out of clipboard monitors
/// and history, as documented by Microsoft for clipboard history and clipboard viewers.
/// </summary>
internal static class ClipboardPrivacy
{
    private static readonly uint ExcludeFromMonitoring = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint CanIncludeInHistory = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint ViewerIgnore = Native.RegisterClipboardFormat("Clipboard Viewer Ignore");

    /// <summary>True when the current clipboard content must not be captured. Must run on the window's thread.</summary>
    public static bool IsSensitive(nint hwnd)
    {
        if (Native.IsClipboardFormatAvailable(ExcludeFromMonitoring) || Native.IsClipboardFormatAvailable(ViewerIgnore))
        {
            return true;
        }

        if (!Native.IsClipboardFormatAvailable(CanIncludeInHistory))
        {
            return false;
        }

        // "CanIncludeInClipboardHistory" holds a DWORD: 0 = keep out of history.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (Native.OpenClipboard(hwnd))
            {
                try
                {
                    var handle = Native.GetClipboardData(CanIncludeInHistory);
                    if (handle == 0 || Native.GlobalSize(handle) < sizeof(int))
                    {
                        return true; // marked but unreadable: err on the safe side
                    }

                    var ptr = Native.GlobalLock(handle);
                    try
                    {
                        return ptr == 0 || Marshal.ReadInt32(ptr) == 0;
                    }
                    finally
                    {
                        Native.GlobalUnlock(handle);
                    }
                }
                finally
                {
                    Native.CloseClipboard();
                }
            }

            Thread.Sleep(15); // another app holds the clipboard
        }

        return true; // could not verify: do not capture
    }
}
