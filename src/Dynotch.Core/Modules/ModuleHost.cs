using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Modules;

/// <summary>Starts/stops modules with fault isolation (spec §50: one failing widget must not take the app down).</summary>
public sealed class ModuleHost
{
    private readonly IReadOnlyList<IIslandModule> _modules;
    private readonly ILogger _logger;
    private readonly Dictionary<string, ModuleStatus> _status = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ModuleHost(IEnumerable<IIslandModule> modules, ILogger<ModuleHost>? logger = null)
    {
        _modules = modules?.ToArray() ?? throw new ArgumentNullException(nameof(modules));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        foreach (var m in _modules)
        {
            _status[m.Id] = ModuleStatus.Stopped;
        }
    }

    public ModuleStatus GetStatus(string id)
    {
        lock (_gate) { return _status.TryGetValue(id, out var s) ? s : ModuleStatus.Stopped; }
    }

    public async Task StartAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var module in _modules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await module.StartAsync(cancellationToken).ConfigureAwait(false);
                SetStatus(module.Id, ModuleStatus.Running);
                _logger.LogInformation("Module {ModuleId} started.", module.Id);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                SetStatus(module.Id, ModuleStatus.Faulted);
                _logger.LogError(ex, "Module {ModuleId} failed to start and was disabled.", module.Id);
            }
        }
    }

    public async Task StopAllAsync(CancellationToken cancellationToken = default)
    {
        foreach (var module in _modules.Reverse())
        {
            if (GetStatus(module.Id) != ModuleStatus.Running)
            {
                continue;
            }

            try
            {
                await module.StopAsync(cancellationToken).ConfigureAwait(false);
                SetStatus(module.Id, ModuleStatus.Stopped);
            }
            catch (Exception ex)
            {
                SetStatus(module.Id, ModuleStatus.Faulted);
                _logger.LogError(ex, "Module {ModuleId} failed to stop cleanly.", module.Id);
            }
        }
    }

    private void SetStatus(string id, ModuleStatus status)
    {
        lock (_gate) { _status[id] = status; }
    }
}
