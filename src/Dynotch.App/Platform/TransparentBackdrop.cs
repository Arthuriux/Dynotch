using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Platform;

/// <summary>
/// System backdrop that paints a fully transparent brush, giving the window per-pixel transparency so only
/// the island shape is visible. Uses the public <see cref="SystemBackdrop"/> extensibility point.
/// </summary>
internal sealed class TransparentBackdrop : SystemBackdrop
{
    private static Windows.UI.Composition.Compositor? s_compositor;
    private static nint s_dispatcherQueueController;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        connectedTarget.SystemBackdrop = GetCompositor().CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        disconnectedTarget.SystemBackdrop = null;
        base.OnTargetDisconnected(disconnectedTarget);
    }

    /// <summary>The backdrop brush lives in the system (Windows.UI) compositor, which requires a Windows.System dispatcher queue.</summary>
    private static Windows.UI.Composition.Compositor GetCompositor()
    {
        if (s_compositor is not null)
        {
            return s_compositor;
        }

        if (Windows.System.DispatcherQueue.GetForCurrentThread() is null && s_dispatcherQueueController == 0)
        {
            var options = new DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
                threadType = 2,      // DQTYPE_THREAD_CURRENT
                apartmentType = 0,   // DQTAT_COM_NONE
            };
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out s_dispatcherQueueController));
        }

        s_compositor = new Windows.UI.Composition.Compositor();
        return s_compositor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public int dwSize;
        public int threadType;
        public int apartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
}
