using System.Diagnostics;
using Dynotch.Core.Installation;

namespace Dynotch.Setup;

/// <summary>Detects the running app (its single-instance mutex) and asks it to exit cleanly (its named exit event).</summary>
internal static class RunningApp
{
    public static bool IsRunning()
    {
        if (Mutex.TryOpenExisting(ProductInfo.SingleInstanceMutex, out var mutex))
        {
            mutex.Dispose();
            return true;
        }

        return false;
    }

    /// <summary>Asks Dynotch to close and waits; as a last resort (after <paramref name="timeout"/>) ends the process.</summary>
    public static bool Close(TimeSpan timeout, Action<string> log)
    {
        if (!IsRunning())
        {
            return true;
        }

        if (EventWaitHandle.TryOpenExisting(ProductInfo.ExitEvent, out var exit))
        {
            using (exit)
            {
                exit.Set();
            }

            log("Exit requested");
        }

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            if (!IsRunning() && !Processes().Any())
            {
                return true;
            }

            Thread.Sleep(200);
        }

        // Older builds without the exit event, or a hung app: the user already agreed to close it.
        foreach (var p in Processes())
        {
            using (p)
            {
                try
                {
                    log($"Ending Dynotch process {p.Id}");
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
            }
        }

        Thread.Sleep(300);
        return !IsRunning();
    }

    private static IEnumerable<Process> Processes() =>
        Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ProductInfo.AppExe))
            .Where(p => p.SessionId == Process.GetCurrentProcess().SessionId);
}
