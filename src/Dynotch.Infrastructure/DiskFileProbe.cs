using Dynotch.Core.FileTray;

namespace Dynotch.Infrastructure;

/// <summary><see cref="IFileProbe"/> over the real file system.</summary>
public sealed class DiskFileProbe : IFileProbe
{
    public bool TryGetInfo(string path, out bool isFolder, out long size)
    {
        isFolder = false;
        size = 0;
        try
        {
            if (Directory.Exists(path))
            {
                isFolder = true;
                return true;
            }

            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return false;
            }

            size = info.Length;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
