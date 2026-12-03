namespace Dynotch.App.Platform;

public sealed class WindowMessageEventArgs(uint message, nint wParam, nint lParam) : EventArgs
{
    public uint Message { get; } = message;
    public nint WParam { get; } = wParam;
    public nint LParam { get; } = lParam;
    public bool Handled { get; set; }
    public nint Result { get; set; }
}

/// <summary>Hooks the window procedure of a WinUI window (comctl32 subclassing) to observe raw Win32 messages.</summary>
internal sealed class WindowSubclass : IDisposable
{
    private static nuint s_nextId = 1;
    private readonly nint _hwnd;
    private readonly nuint _id;
    private readonly Native.SubclassProc _proc; // kept alive for the lifetime of the hook
    private bool _disposed;

    public WindowSubclass(nint hwnd)
    {
        _hwnd = hwnd;
        _id = s_nextId++;
        _proc = WndProc;
        if (!Native.SetWindowSubclass(hwnd, _proc, _id, 0))
        {
            throw new InvalidOperationException("SetWindowSubclass failed.");
        }
    }

    public event EventHandler<WindowMessageEventArgs>? MessageReceived;

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam, nuint idSubclass, nuint refData)
    {
        var handlers = MessageReceived;
        if (handlers is not null)
        {
            var args = new WindowMessageEventArgs(msg, wParam, lParam);
            try
            {
                handlers(this, args);
            }
            catch (Exception ex)
            {
                // Never let managed exceptions unwind through native frames.
                App.LogUnexpected(ex, "Window message handler");
            }

            if (args.Handled)
            {
                return args.Result;
            }
        }

        return Native.DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Native.RemoveWindowSubclass(_hwnd, _proc, _id);
    }
}
