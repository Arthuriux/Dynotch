using System.Runtime.InteropServices;

namespace Dynotch.App.Platform;

/// <summary>Item of the native tray context menu.</summary>
internal sealed record TrayMenuItem(uint Id, string Text, bool Enabled = true, bool Checked = false)
{
    public static TrayMenuItem Separator { get; } = new(0, string.Empty);
    public bool IsSeparator => Id == 0;
}

/// <summary>
/// Notification-area icon implemented with Shell_NotifyIcon (WinUI 3 has no tray API).
/// Uses NOTIFYICON_VERSION_4 semantics and re-registers itself when Explorer restarts.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint IconId = 1;
    private static readonly uint CallbackMessage = Native.WM_APP + 0x42;

    private readonly nint _hwnd;
    private readonly WindowSubclass _subclass;
    private readonly uint _taskbarCreated;
    private readonly string _tooltip;
    private nint _icon;
    private bool _added;

    public TrayIcon(nint hwnd, WindowSubclass subclass, string iconPath, string tooltip)
    {
        _hwnd = hwnd;
        _subclass = subclass;
        _tooltip = tooltip.Length > 127 ? tooltip[..127] : tooltip;
        _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        _icon = Native.LoadImage(0, iconPath, Native.IMAGE_ICON,
            Native.GetSystemMetrics(Native.SM_CXSMICON), Native.GetSystemMetrics(Native.SM_CYSMICON), Native.LR_LOADFROMFILE);
        _subclass.MessageReceived += OnMessage;
        Add();
    }

    /// <summary>Left click / keyboard selection.</summary>
    public event EventHandler? Invoked;

    /// <summary>Right click; argument is the screen point (physical pixels).</summary>
    public event EventHandler<Native.POINT>? MenuRequested;

    /// <summary>Shows a native popup menu at <paramref name="at"/> and returns the chosen id (0 = dismissed).</summary>
    public uint ShowMenu(IEnumerable<TrayMenuItem> items, Native.POINT at)
    {
        var menu = Native.CreatePopupMenu();
        try
        {
            foreach (var item in items)
            {
                if (item.IsSeparator)
                {
                    Native.AppendMenu(menu, Native.MF_SEPARATOR, 0, null);
                    continue;
                }

                var flags = Native.MF_STRING | (item.Enabled ? 0 : Native.MF_GRAYED) | (item.Checked ? Native.MF_CHECKED : 0);
                Native.AppendMenu(menu, flags, item.Id, item.Text);
            }

            // Required so the menu closes when the user clicks elsewhere.
            Native.SetForegroundWindow(_hwnd);
            var id = Native.TrackPopupMenuEx(menu, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON | Native.TPM_BOTTOMALIGN | Native.TPM_RIGHTALIGN,
                at.X, at.Y, _hwnd, 0);
            Native.PostMessage(_hwnd, Native.WM_NULL, 0, 0);
            return (uint)Math.Max(0, id);
        }
        finally
        {
            Native.DestroyMenu(menu);
        }
    }

    /// <summary>The user clicked the last balloon / Windows notification shown by <see cref="ShowBalloon"/>.</summary>
    public event EventHandler? BalloonClicked;

    /// <summary>
    /// Shows a Windows notification from the tray icon (Windows 10/11 turn the balloon into a toast). Silent: Dynotch
    /// plays its own sound. Returns false if the icon is missing or the shell refused it.
    /// </summary>
    public bool ShowBalloon(string title, string text)
    {
        if (!_added)
        {
            return false;
        }

        var data = CreateData();
        data.uFlags = Native.NIF_INFO;
        data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        data.szInfo = text.Length > 255 ? text[..255] : text;
        data.dwInfoFlags = Native.NIIF_INFO | Native.NIIF_NOSOUND;
        return Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
    }

    private Native.NOTIFYICONDATAW CreateData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = IconId,
        uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = _tooltip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private void Add()
    {
        var data = CreateData();
        _added = Native.Shell_NotifyIcon(Native.NIM_ADD, ref data);
        if (_added)
        {
            data.uVersion = Native.NOTIFYICON_VERSION_4;
            Native.Shell_NotifyIcon(Native.NIM_SETVERSION, ref data);
        }
        else
        {
            App.LogWarning("Shell_NotifyIcon(NIM_ADD) failed; tray icon unavailable.");
        }
    }

    private void OnMessage(object? sender, WindowMessageEventArgs e)
    {
        if (e.Message == _taskbarCreated)
        {
            Add(); // Explorer restarted.
            return;
        }

        if (e.Message != CallbackMessage)
        {
            return;
        }

        App.LogTrace($"Tray callback 0x{(long)e.LParam:X}.");
        // Version 4: LOWORD(lParam) = event, wParam = anchor point.
        switch ((uint)Native.LoWord(e.LParam) & 0xFFFF)
        {
            case Native.NIN_SELECT:
            case Native.NIN_KEYSELECT:
                Invoked?.Invoke(this, EventArgs.Empty);
                break;
            case Native.WM_CONTEXTMENU:
                MenuRequested?.Invoke(this, new Native.POINT { X = Native.LoWord(e.WParam), Y = Native.HiWord(e.WParam) });
                break;
            case Native.NIN_BALLOONUSERCLICK:
                BalloonClicked?.Invoke(this, EventArgs.Empty);
                break;
        }

        e.Handled = true;
    }

    public void Dispose()
    {
        _subclass.MessageReceived -= OnMessage;
        if (_added)
        {
            var data = CreateData();
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
            _added = false;
        }

        if (_icon != 0)
        {
            Native.DestroyIcon(_icon);
            _icon = 0;
        }
    }
}
