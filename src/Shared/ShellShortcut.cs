using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Dynotch.Shared;

/// <summary>
/// .lnk shortcuts through the shell's documented IShellLinkW / IPersistFile (source-generated COM, AOT-safe). Shared by
/// the app ("start with Windows") and the installer (Start menu and startup shortcuts).
/// </summary>
internal static partial class ShellShortcut
{
    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly StrategyBasedComWrappers Wrappers = new();
    private const uint ClsctxInprocServer = 0x1;
    private const int MaxPath = 32768;

    public static void Create(string linkPath, string target, string? arguments, string description)
    {
        WithLink(link =>
        {
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
            link.SetDescription(description);
            if (!string.IsNullOrEmpty(arguments))
            {
                link.SetArguments(arguments);
            }

            link.SetIconLocation(target, 0);
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
            ((IPersistFile)link).Save(linkPath, true);
        });
    }

    /// <summary>The target path of a shortcut, or null when it does not exist or cannot be read.</summary>
    public static string? ReadTarget(string linkPath)
    {
        if (!File.Exists(linkPath))
        {
            return null;
        }

        string? target = null;
        try
        {
            WithLink(link =>
            {
                ((IPersistFile)link).Load(linkPath, 0); // STGM_READ
                var buffer = Marshal.AllocHGlobal(MaxPath * 2);
                try
                {
                    link.GetPath(buffer, MaxPath, 0, 0x4); // SLGP_RAWPATH: no resolution
                    target = Marshal.PtrToStringUni(buffer);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            });
        }
        catch (Exception)
        {
            return null;
        }

        return string.IsNullOrEmpty(target) ? null : target;
    }

    private static void WithLink(Action<IShellLinkW> use)
    {
        var iid = typeof(IShellLinkW).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ClsidShellLink, 0, ClsctxInprocServer, iid, out var unknown));
        try
        {
            use((IShellLinkW)Wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.UniqueInstance));
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        void GetPath(nint file, int maxPath, nint findData, uint flags);
        void GetIDList(out nint idList);
        void SetIDList(nint idList);
        void GetDescription(nint name, int maxName);
        void SetDescription(string name);
        void GetWorkingDirectory(nint dir, int maxPath);
        void SetWorkingDirectory(string dir);
        void GetArguments(nint args, int maxPath);
        void SetArguments(string args);
        void GetHotkey(out ushort hotkey);
        void SetHotkey(ushort hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation(nint iconPath, int maxPath, out int icon);
        void SetIconLocation(string iconPath, int icon);
        void SetRelativePath(string path, uint reserved);
        void Resolve(nint hwnd, uint flags);
        void SetPath(string file);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        void GetClassID(out Guid classId); // IPersist
        [PreserveSig] int IsDirty();
        void Load(string fileName, uint mode);
        void Save(string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted(string fileName);
        void GetCurFile(out nint fileName);
    }
}
