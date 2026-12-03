namespace Dynotch.Core.Privacy;

public enum PrivacyResource
{
    Microphone,
    Camera,
}

/// <summary>
/// One app's record in Windows' capability consent store (the data behind Windows' own "in use" indicator):
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{microphone|webcam}</c>.
/// Packaged apps are keyed by package family name; desktop apps under <c>NonPackaged</c> by their path with '#'.
/// </summary>
public sealed record ConsentEntry(PrivacyResource Resource, string KeyName, bool Packaged, long StartFileTime, long StopFileTime)
{
    /// <summary>The executable path of a desktop app ("C:#Program Files#x.exe" → "C:\Program Files\x.exe").</summary>
    public string? ExePath => Packaged ? null : KeyName.Replace('#', '\\');

    /// <summary>Package family name of a packaged app ("Publisher.App_hash").</summary>
    public string? PackageFamilyName => Packaged ? KeyName : null;

    /// <summary>Windows writes a start time and clears the stop time while the resource is in use.</summary>
    public bool MarkedInUse => StartFileTime > 0 && StopFileTime == 0;

    public DateTimeOffset? StartedAt => StartFileTime > 0 ? DateTimeOffset.FromFileTime(StartFileTime) : null;

    /// <summary>A readable name when nothing better is known: file name without ".exe", or the package name.</summary>
    public string FallbackName
    {
        get
        {
            if (ExePath is { } path)
            {
                return Path.GetFileNameWithoutExtension(path);
            }

            var name = KeyName.Split('_')[0];
            var dot = name.LastIndexOf('.');
            return dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : name;
        }
    }
}

/// <summary>An app using the microphone or camera right now.</summary>
public sealed record PrivacyUsage(PrivacyResource Resource, string AppKey, string AppName, DateTimeOffset Since);

/// <summary>Island payload of the privacy activity: who uses what.</summary>
public sealed record PrivacyPayload(IReadOnlyList<PrivacyUsage> Usages);

/// <summary>Reads the consent store and tells whether an app is really still running.</summary>
public interface IPrivacyUsageProvider
{
    /// <summary>Something in the consent store changed, or a watched app exited. Raised on a background thread.</summary>
    event EventHandler? Changed;

    void Start();

    void Stop();

    IReadOnlyList<ConsentEntry> ReadEntries();

    /// <summary>
    /// True when the entry's app is running and was already running when the use started. An app that crashed
    /// leaves "in use" behind forever; this rejects such stale entries.
    /// </summary>
    bool IsRunningSinceStart(ConsentEntry entry);

    /// <summary>Friendly app name (file description, package display name…).</summary>
    string DisplayName(ConsentEntry entry);
}

public static class PrivacyEvaluator
{
    /// <summary>The entries that are really in use, newest first, without this process itself.</summary>
    public static IReadOnlyList<PrivacyUsage> Active(IEnumerable<ConsentEntry> entries, IPrivacyUsageProvider provider, string? ownExePath)
    {
        var list = new List<PrivacyUsage>();
        foreach (var e in entries)
        {
            if (!e.MarkedInUse
                || (ownExePath is not null && string.Equals(e.ExePath, ownExePath, StringComparison.OrdinalIgnoreCase))
                || !provider.IsRunningSinceStart(e))
            {
                continue;
            }

            list.Add(new PrivacyUsage(e.Resource, e.KeyName, provider.DisplayName(e), e.StartedAt!.Value));
        }

        return list.OrderByDescending(u => u.Since).ToList();
    }
}
