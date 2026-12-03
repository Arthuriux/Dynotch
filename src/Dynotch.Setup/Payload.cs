using System.Buffers.Binary;
using System.Text;

namespace Dynotch.Setup;

/// <summary>
/// The app is appended to the setup exe: [exe][zip][zip length: 8 bytes LE][magic: 8 bytes]. The build script writes it
/// (tools/build-installer.ps1); appending keeps the AOT exe small to compile and lets the uninstaller be the exe alone.
/// </summary>
internal static class Payload
{
    public static readonly byte[] Magic = Encoding.ASCII.GetBytes("DYNPAYLD");
    public const int TrailerSize = 16;

    public readonly record struct Info(long ExeLength, long ZipOffset, long ZipLength);

    public static Info? Find(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length < TrailerSize)
        {
            return null;
        }

        Span<byte> trailer = stackalloc byte[TrailerSize];
        file.Seek(-TrailerSize, SeekOrigin.End);
        file.ReadExactly(trailer);
        if (!trailer[8..].SequenceEqual(Magic))
        {
            return null;
        }

        var length = BinaryPrimitives.ReadInt64LittleEndian(trailer);
        var offset = file.Length - TrailerSize - length;
        return length <= 0 || offset <= 0 ? null : new Info(offset, offset, length);
    }

    /// <summary>Appends <paramref name="zip"/> to <paramref name="exe"/> (used by the build and by tests).</summary>
    public static void Append(string exe, string zip)
    {
        using var output = new FileStream(exe, FileMode.Append, FileAccess.Write);
        using (var input = File.OpenRead(zip))
        {
            input.CopyTo(output);
        }

        Span<byte> trailer = stackalloc byte[TrailerSize];
        BinaryPrimitives.WriteInt64LittleEndian(trailer, new FileInfo(zip).Length);
        Magic.CopyTo(trailer[8..]);
        output.Write(trailer);
    }

    public static Stream OpenZip(string path, Info info) => new SubStream(File.OpenRead(path), info.ZipOffset, info.ZipLength);

    /// <summary>Copies only the executable part (the uninstaller does not need the payload).</summary>
    public static void CopyExe(string source, string destination, Info? info)
    {
        if (info is null)
        {
            File.Copy(source, destination, overwrite: true);
            return;
        }

        using var input = File.OpenRead(source);
        using var output = File.Create(destination);
        var remaining = info.Value.ExeLength;
        var buffer = new byte[81920];
        while (remaining > 0)
        {
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read == 0)
            {
                throw new EndOfStreamException();
            }

            output.Write(buffer, 0, read);
            remaining -= read;
        }
    }

    /// <summary>A read-only, seekable window over part of another stream.</summary>
    private sealed class SubStream(Stream inner, long offset, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = Math.Clamp(value, 0, length);
        }

        public override int Read(byte[] buffer, int offset2, int count)
        {
            count = (int)Math.Min(count, length - _position);
            if (count <= 0)
            {
                return 0;
            }

            inner.Position = offset + _position;
            var read = inner.Read(buffer, offset2, count);
            _position += read;
            return read;
        }

        public override long Seek(long offset2, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset2,
                SeekOrigin.Current => _position + offset2,
                _ => length + offset2,
            };
            return _position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset2, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
