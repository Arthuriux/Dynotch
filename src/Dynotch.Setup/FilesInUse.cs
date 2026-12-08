using System.Runtime.InteropServices;

namespace Dynotch.Setup;

/// <summary>A file of the install could not be replaced because another program holds it open.</summary>
internal sealed class FilesInUseException(string path, IReadOnlyList<string> programs, Exception inner)
    : IOException("In use: " + path, inner)
{
    public string Path { get; } = path;

    /// <summary>Programs that hold the file, as Windows names them (may be empty when Windows cannot tell).</summary>
    public IReadOnlyList<string> Programs { get; } = programs;
}

/// <summary>Asks the Restart Manager which programs hold files open (read only: nothing is closed or restarted).</summary>
internal static partial class FilesInUse
{
    private const int ErrorMoreData = 234;
    private const int CchRmMaxAppName = 255;
    private const int CchRmMaxSvcName = 63;

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public long ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        public fixed char strAppName[CchRmMaxAppName + 1];
        public fixed char strServiceShortName[CchRmMaxSvcName + 1];
        public int ApplicationType;
        public int AppStatus;
        public int TSSessionId;
        public int bRestartable;
    }

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmStartSession(out uint session, int flags, char* key);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmEndSession(uint session);

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmRegisterResources(uint session, uint files, nint* names, uint apps, nint uniqueProcesses, uint services, nint serviceNames);

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmGetList(uint session, out uint needed, ref uint count, RM_PROCESS_INFO* info, out int rebootReasons);

    /// <summary>Program names holding any of <paramref name="files"/>; empty when none or on any failure.</summary>
    public static unsafe IReadOnlyList<string> Holders(IReadOnlyList<string> files)
    {
        if (files.Count == 0)
        {
            return [];
        }

        var key = stackalloc char[33]; // CCH_RM_SESSION_KEY + 1
        if (RmStartSession(out var session, 0, key) != 0)
        {
            return [];
        }

        var names = new nint[files.Count];
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                names[i] = Marshal.StringToHGlobalUni(files[i]);
            }

            fixed (nint* p = names)
            {
                if (RmRegisterResources(session, (uint)names.Length, p, 0, 0, 0, 0) != 0)
                {
                    return [];
                }
            }

            uint count = 0;
            var result = RmGetList(session, out var needed, ref count, null, out _);
            if (result == 0 || result != ErrorMoreData || needed == 0)
            {
                return [];
            }

            var info = new RM_PROCESS_INFO[needed];
            count = needed;
            fixed (RM_PROCESS_INFO* pi = info)
            {
                if (RmGetList(session, out _, ref count, pi, out _) != 0)
                {
                    return [];
                }

                var list = new List<string>();
                for (var i = 0; i < count; i++)
                {
                    var name = new string(pi[i].strAppName).TrimEnd('\0');
                    if (name.Length > 0 && !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(name);
                    }
                }

                return list;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return [];
        }
        finally
        {
            foreach (var n in names)
            {
                if (n != 0)
                {
                    Marshal.FreeHGlobal(n);
                }
            }

            _ = RmEndSession(session);
        }
    }
}
