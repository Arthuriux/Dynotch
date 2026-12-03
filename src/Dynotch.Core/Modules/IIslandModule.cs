namespace Dynotch.Core.Modules;

/// <summary>
/// A self-contained feature (media, clipboard, weather, Discord...). Modules are started and isolated by
/// <see cref="ModuleHost"/>: a failing module is logged and disabled, never crashing the app.
/// </summary>
public interface IIslandModule
{
    /// <summary>Stable identifier, e.g. "dynotch.media".</summary>
    string Id { get; }

    Task StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}

public enum ModuleStatus
{
    Stopped,
    Running,
    Faulted,
}
