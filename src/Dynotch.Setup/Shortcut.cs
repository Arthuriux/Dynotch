using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Dynotch.Setup;

/// <summary>Start menu shortcut through the shell's documented IShellLinkW / IPersistFile (source-generated COM, AOT-safe).</summary>
internal static partial class Shortcut
{
    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly StrategyBasedComWrappers Wrappers = new();

    public static void Create(string linkPath, string target, string? arguments, string description)
    {
        var iid = typeof(IShellLinkW).GUID;
        Marshal.ThrowExceptionForHR(Native.CoCreateInstance(ClsidShellLink, 0, Native.CLSCTX_INPROC_SERVER, iid, out var unknown));
        try
        {
            var link = (IShellLinkW)Wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.UniqueInstance);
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
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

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
