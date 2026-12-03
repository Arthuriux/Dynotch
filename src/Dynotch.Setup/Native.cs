using System.Runtime.InteropServices;

namespace Dynotch.Setup;

internal static partial class Native
{
    [LibraryImport("kernel32.dll")]
    public static partial ushort GetUserDefaultUILanguage();

    // ------------------------------------------------------------ TaskDialog (comctl32 v6, see app.manifest)

    /// <summary>TASKDIALOGCONFIG: commctrl.h declares it with 1-byte packing on every architecture.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct TASKDIALOGCONFIG
    {
        public uint cbSize;
        public nint hwndParent;
        public nint hInstance;
        public int dwFlags;
        public int dwCommonButtons;
        public nint pszWindowTitle;
        public nint pszMainIcon;
        public nint pszMainInstruction;
        public nint pszContent;
        public uint cButtons;
        public nint pButtons;
        public int nDefaultButton;
        public uint cRadioButtons;
        public nint pRadioButtons;
        public int nDefaultRadioButton;
        public nint pszVerificationText;
        public nint pszExpandedInformation;
        public nint pszExpandedControlText;
        public nint pszCollapsedControlText;
        public nint pszFooterIcon;
        public nint pszFooter;
        public nint pfCallback;
        public nint lpCallbackData;
        public uint cxWidth;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct TASKDIALOG_BUTTON
    {
        public int nButtonID;
        public nint pszButtonText;
    }

    public const int TDF_ALLOW_DIALOG_CANCELLATION = 0x0008;
    public const int TDF_SHOW_MARQUEE_PROGRESS_BAR = 0x0400;
    public const int TDF_CALLBACK_TIMER = 0x0800;
    public const int TDF_POSITION_RELATIVE_TO_WINDOW = 0x1000;
    public const int TDF_VERIFICATION_FLAG_CHECKED = 0x0100;
    public const int TDF_SIZE_TO_CONTENT = 0x01000000;

    public const int TDCBF_OK_BUTTON = 0x0001;
    public const int TDCBF_CANCEL_BUTTON = 0x0008;

    public const int IDOK = 1;
    public const int IDCANCEL = 2;

    public const uint TDN_CREATED = 0;
    public const uint TDN_TIMER = 4;
    public const uint WM_USER = 0x0400;
    public const uint TDM_CLICK_BUTTON = WM_USER + 102;
    public const uint TDM_SET_PROGRESS_BAR_MARQUEE = WM_USER + 107;
    public const uint TDM_ENABLE_BUTTON = WM_USER + 111;

    public static readonly nint TD_WARNING_ICON = 0xFFFF;
    public static readonly nint TD_ERROR_ICON = 0xFFFE;
    public static readonly nint TD_INFORMATION_ICON = 0xFFFD;

    [LibraryImport("comctl32.dll")]
    public static partial int TaskDialogIndirect(in TASKDIALOGCONFIG config, out int button, out int radioButton, out int verificationFlagChecked);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    // ------------------------------------------------------------ COM (shortcuts)

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    public static partial int CoInitializeEx(nint reserved, uint coInit);

    public const uint CLSCTX_INPROC_SERVER = 1;
    public const uint COINIT_APARTMENTTHREADED = 2;
}
