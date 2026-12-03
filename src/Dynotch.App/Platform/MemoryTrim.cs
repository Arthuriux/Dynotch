using System.Runtime;
using Microsoft.UI.Xaml;

namespace Dynotch.App.Platform;

/// <summary>
/// A resident utility should give memory back after a heavy window closes (spec §48): a couple of seconds later, one
/// aggressive (compacting, decommitting) collection reclaims the window's whole object graph instead of waiting for
/// allocation pressure that may never come while the island idles.
/// </summary>
internal static class MemoryTrim
{
    private static int _scheduled;

    public static void AfterClose(Window window) => window.Closed += (_, _) => Schedule();

    public static void Schedule()
    {
        if (Interlocked.Exchange(ref _scheduled, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Interlocked.Exchange(ref _scheduled, 0);
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        });
    }
}
