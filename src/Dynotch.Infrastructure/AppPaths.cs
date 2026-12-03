namespace Dynotch.Infrastructure;

/// <summary>Local folders used by Dynotch. Everything lives under %LOCALAPPDATA%\Dynotch (never roamed/uploaded).</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dynotch");
        Logs = Path.Combine(Root, "logs");
        Database = Path.Combine(Root, "dynotch.db");
        ClipboardImages = Path.Combine(Root, "clipboard");
    }

    public string Root { get; }
    public string Logs { get; }
    public string Database { get; }
    public string ClipboardImages { get; }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(ClipboardImages);
    }
}
