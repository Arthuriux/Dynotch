using Dynotch.Core.Recording;
using Microsoft.VisualBasic.FileIO;

namespace Dynotch.App.Platform.Recording;

internal sealed class RecordingFileSystem : IRecordingFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public void EnsureFolder(string folder) => Directory.CreateDirectory(folder);

    public long? FreeSpace(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public long SizeOf(string path) => new FileInfo(path).Length;

    public void Recycle(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);

    public void Move(string from, string to) => File.Move(from, to);
}
