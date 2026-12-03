namespace Dynotch.Core.Layout;

/// <summary>Rectangle in physical (device) pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool Contains(int px, int py) => px >= X && px < Right && py >= Y && py < Bottom;
    public override string ToString() => $"{X},{Y} {Width}x{Height}";
}

/// <summary>Rectangle in device-independent pixels (1/96 inch).</summary>
public readonly record struct DipRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;

    public PixelRect ToPixels(double scale) => new(
        (int)Math.Floor(X * scale),
        (int)Math.Floor(Y * scale),
        (int)Math.Ceiling(Width * scale),
        (int)Math.Ceiling(Height * scale));

    /// <summary>Smallest rectangle containing both.</summary>
    public DipRect Union(DipRect other)
    {
        var x = Math.Min(X, other.X);
        var y = Math.Min(Y, other.Y);
        return new DipRect(x, y, Math.Max(Right, other.Right) - x, Math.Max(Bottom, other.Bottom) - y);
    }

    public DipRect Inflate(double amount) => new(X - amount, Y - amount, Width + (2 * amount), Height + (2 * amount));

    public DipRect Intersect(DipRect bounds)
    {
        var x = Math.Max(X, bounds.X);
        var y = Math.Max(Y, bounds.Y);
        var r = Math.Min(Right, bounds.Right);
        var b = Math.Min(Bottom, bounds.Bottom);
        return r <= x || b <= y ? new DipRect(x, y, 0, 0) : new DipRect(x, y, r - x, b - y);
    }
}

public readonly record struct DipSize(double Width, double Height);
