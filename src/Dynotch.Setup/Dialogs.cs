using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Dynotch.Setup;

/// <summary>Native Windows task dialogs (no UI framework, so the setup stays a small AOT exe).</summary>
internal static class Dialogs
{
    public readonly record struct Result(bool Accepted, bool Checked);

    /// <summary>
    /// The accept button has its own id: closing the window (Esc, Alt+F4, the title bar or WM_CLOSE) can then never
    /// count as accepting, whatever the dialog reports for a close.
    /// </summary>
    private const int AcceptId = 100;

    /// <summary>Fixed width in dialog units, so long texts wrap instead of stretching the window.</summary>
    private const uint DialogWidth = 250;

    /// <summary>A question with a primary button, Cancel and an optional checkbox.</summary>
    /// <param name="cancelByDefault">For destructive actions: Enter cancels instead of accepting.</param>
    public static Result Ask(string heading, string body, string acceptText, string? checkbox = null, bool isChecked = false, bool warning = false, bool cancelByDefault = false) =>
        Show(heading, body, warning ? Native.TD_WARNING_ICON : Native.TD_INFORMATION_ICON, acceptText, cancel: true, checkbox, isChecked, cancelByDefault);

    public static void Info(string heading, string? body = null) =>
        Show(heading, body, Native.TD_INFORMATION_ICON, null, cancel: false, null, false, false);

    public static void Error(string heading, string body) =>
        Show(heading, body, Native.TD_ERROR_ICON, null, cancel: false, null, false, false);

    /// <summary>Shows a marquee progress dialog until <paramref name="work"/> finishes, then returns its result.</summary>
    public static T Progress<T>(string heading, Func<T> work)
    {
        var task = Task.Run(work);
        s_progressTask = task;
        var strings = new Strings();
        try
        {
            var config = Base(strings, heading, null, 0);
            config.dwFlags |= Native.TDF_SHOW_MARQUEE_PROGRESS_BAR | Native.TDF_CALLBACK_TIMER;
            config.dwCommonButtons = Native.TDCBF_OK_BUTTON;
            unsafe
            {
                config.pfCallback = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint, int>)&ProgressCallback;
            }

            Native.TaskDialogIndirect(config, out _, out _, out _);
        }
        finally
        {
            strings.Dispose();
            s_progressTask = null;
        }

        return task.GetAwaiter().GetResult(); // rethrows the work's exception
    }

    private static Task? s_progressTask;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ProgressCallback(nint hwnd, uint notification, nint wParam, nint lParam, nint data)
    {
        if (notification == Native.TDN_CREATED)
        {
            Native.SendMessage(hwnd, Native.TDM_SET_PROGRESS_BAR_MARQUEE, 1, 0);
            Native.SendMessage(hwnd, Native.TDM_ENABLE_BUTTON, Native.IDOK, 0);
        }
        else if (notification == Native.TDN_TIMER && s_progressTask is { IsCompleted: true })
        {
            Native.SendMessage(hwnd, Native.TDM_CLICK_BUTTON, Native.IDOK, 0);
        }

        return 0;
    }

    private static Result Show(string heading, string? body, nint icon, string? acceptText, bool cancel, string? checkbox, bool isChecked, bool cancelByDefault)
    {
        using var strings = new Strings();
        var config = Base(strings, heading, body, icon);
        var buttons = nint.Zero;
        try
        {
            if (acceptText is not null)
            {
                buttons = Marshal.AllocHGlobal(Marshal.SizeOf<Native.TASKDIALOG_BUTTON>());
                Marshal.StructureToPtr(new Native.TASKDIALOG_BUTTON { nButtonID = AcceptId, pszButtonText = strings.Add(acceptText) }, buttons, false);
                config.pButtons = buttons;
                config.cButtons = 1;
                config.nDefaultButton = AcceptId;
            }
            else
            {
                config.dwCommonButtons = Native.TDCBF_OK_BUTTON;
            }

            if (cancel)
            {
                config.dwCommonButtons |= Native.TDCBF_CANCEL_BUTTON;
                config.dwFlags |= Native.TDF_ALLOW_DIALOG_CANCELLATION;
                if (cancelByDefault)
                {
                    config.nDefaultButton = Native.IDCANCEL;
                }
            }

            if (checkbox is not null)
            {
                config.pszVerificationText = strings.Add(checkbox);
                if (isChecked)
                {
                    config.dwFlags |= Native.TDF_VERIFICATION_FLAG_CHECKED;
                }
            }

            var hr = Native.TaskDialogIndirect(config, out var button, out _, out var verification);
            Marshal.ThrowExceptionForHR(hr);
            return new Result(acceptText is null ? button == Native.IDOK : button == AcceptId, verification != 0);
        }
        finally
        {
            if (buttons != nint.Zero)
            {
                Marshal.FreeHGlobal(buttons);
            }
        }
    }

    private static Native.TASKDIALOGCONFIG Base(Strings strings, string heading, string? body, nint icon) => new()
    {
        cbSize = (uint)Marshal.SizeOf<Native.TASKDIALOGCONFIG>(),
        cxWidth = DialogWidth,
        pszWindowTitle = strings.Add(Text.Get("Title")),
        pszMainIcon = icon,
        pszMainInstruction = strings.Add(heading),
        pszContent = body is null ? 0 : strings.Add(body),
    };

    /// <summary>Unmanaged copies of the dialog's strings, freed when the dialog closes.</summary>
    private sealed class Strings : IDisposable
    {
        private readonly List<nint> _items = [];

        public nint Add(string value)
        {
            var p = Marshal.StringToHGlobalUni(value);
            _items.Add(p);
            return p;
        }

        public void Dispose()
        {
            foreach (var p in _items)
            {
                Marshal.FreeHGlobal(p);
            }

            _items.Clear();
        }
    }
}
