using System.Runtime.InteropServices;
using Dynotch.App.Platform;

namespace Dynotch.IntegrationTests;

/// <summary>The island goes back above topmost windows shown without activation. Uses its own windows, off screen.</summary>
public class TopmostKeeperTests
{
    private const uint Popup = 0x80000000, TopmostToolNoActivate = 0x08000088;

    [Fact]
    public void Returns_above_a_topmost_window_that_was_not_activated() => OnWindowThread(() =>
    {
        var island = Create(-20000);
        ShowWindow(island, 4);
        using var keeper = new TopmostKeeper(island, ignoreOwnProcess: false);
        Pump(400);

        var other = Create(-19950);
        ShowWindow(other, 4); // shown, not activated: no foreground change
        Assert.True(keeper.IsCovered());
        Pump(600);
        Assert.False(keeper.IsCovered());

        SetWindowPos(other, -1, 0, 0, 0, 0, 0x13); // raised again, already visible
        Assert.True(keeper.IsCovered());
        Pump(600);
        Assert.False(keeper.IsCovered());

        DestroyWindow(other);
        DestroyWindow(island);
    });

    [Fact]
    public void Recovers_the_topmost_flag_and_ignores_windows_elsewhere() => OnWindowThread(() =>
    {
        var island = Create(-20000);
        ShowWindow(island, 4);
        using var keeper = new TopmostKeeper(island, ignoreOwnProcess: false);
        var other = Create(-15000);
        ShowWindow(other, 4);
        Assert.False(keeper.IsCovered()); // above in z-order, but not over it

        SetWindowPos(island, -2, 0, 0, 0, 0, 0x13); // something removed "always on top"
        Assert.True(keeper.IsCovered());
        Pump(600);
        Assert.False(keeper.IsCovered());

        DestroyWindow(other);
        DestroyWindow(island);
    });

    private static nint Create(int x) => CreateWindowEx(TopmostToolNoActivate, "Static", "", Popup, x, -20000, 200, 60, 0, 0, 0, 0);

    private static void Pump(int milliseconds)
    {
        var end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end)
        {
            while (PeekMessage(out var m, 0, 0, 0, 1))
            {
                DispatchMessage(ref m);
            }

            Thread.Sleep(10);
        }
    }

    private static void OnWindowThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint Hwnd; public uint Message; public nint W; public nint L; public uint Time; public int X; public int Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG message, nint hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessage(ref MSG message);
}
