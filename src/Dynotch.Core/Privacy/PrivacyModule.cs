using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Privacy;

/// <summary>
/// Privacy indicators (spec §16): which apps use the microphone or camera. Event driven (registry change
/// notifications and app exits, no polling). The island shows small dots while anything is in use and peeks briefly
/// when an app starts using a resource; the panel lists the apps.
/// </summary>
public sealed class PrivacyModule : IIslandModule
{
    public const string ActivityId = "privacy";

    public static readonly TimeSpan PeekFor = TimeSpan.FromSeconds(4);

    private readonly IPrivacyUsageProvider _provider;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly string? _ownExe;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private IReadOnlyList<PrivacyUsage> _active = [];
    private bool _started;

    public PrivacyModule(IPrivacyUsageProvider provider, IslandStateMachine states, SettingsService settings, string? ownExePath,
        ILogger<PrivacyModule>? logger = null)
    {
        _provider = provider;
        _states = states;
        _settings = settings;
        _ownExe = ownExePath;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => "dynotch.privacy";

    /// <summary>The apps using the microphone or camera now (empty while the feature is off).</summary>
    public IReadOnlyList<PrivacyUsage> Active
    {
        get
        {
            lock (_gate)
            {
                return _active;
            }
        }
    }

    public bool MicrophoneInUse => Active.Any(u => u.Resource == PrivacyResource.Microphone);

    public bool CameraInUse => Active.Any(u => u.Resource == PrivacyResource.Camera);

    /// <summary>The list of active uses changed. Raised on a background thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _provider.Changed += OnProviderChanged;
        _settings.Changed += OnSettingsChanged;
        _started = true;
        if (_settings.Current.Privacy.Enabled)
        {
            _provider.Start();
        }

        // The first reading never peeks: what was already in use before Dynotch started is just shown.
        Refresh(allowPeek: false);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            _provider.Changed -= OnProviderChanged;
            _settings.Changed -= OnSettingsChanged;
            _provider.Stop();
            _started = false;
        }

        return Task.CompletedTask;
    }

    /// <summary>Re-reads the consent store. Public for tests; normally driven by the provider's notifications.</summary>
    public void Refresh(bool allowPeek = true)
    {
        IReadOnlyList<PrivacyUsage> now;
        try
        {
            now = _settings.Current.Privacy.Enabled
                ? PrivacyEvaluator.Active(_provider.ReadEntries(), _provider, _ownExe)
                : [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Privacy indicators could not be read.");
            return;
        }

        IReadOnlyList<PrivacyUsage> before;
        lock (_gate)
        {
            before = _active;
            if (Same(before, now))
            {
                return;
            }

            _active = now;
        }

        // Peek only for a resource × app pair that just started.
        var started = now.Where(u => !before.Any(b => b.Resource == u.Resource && b.AppKey == u.AppKey)).ToList();
        foreach (var u in started)
        {
            _logger.LogInformation("{App} started using the {Resource}.", u.AppName, u.Resource);
        }

        if (now.Count == 0)
        {
            _states.Dismiss(ActivityId);
        }
        else if (started.Count > 0 && allowPeek && _settings.Current.Privacy.PeekOnStart)
        {
            var first = started[0];
            _states.Post(new IslandActivity
            {
                Id = ActivityId,
                Kind = IslandActivityKind.SystemEvent,
                Priority = IslandPriority.High,
                Duration = PeekFor,
                RequestsPeek = true,
                Glyph = first.Resource == PrivacyResource.Camera ? "" : "",
                Title = first.AppName,
                Subtitle = Loc.Get(first.Resource == PrivacyResource.Camera ? "Privacy_UsingCamera" : "Privacy_UsingMicrophone"),
                Payload = new PrivacyPayload(now),
            });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool Same(IReadOnlyList<PrivacyUsage> a, IReadOnlyList<PrivacyUsage> b) =>
        a.Count == b.Count && a.All(x => b.Any(y => y.Resource == x.Resource && y.AppKey == x.AppKey && y.AppName == x.AppName));

    private void OnProviderChanged(object? sender, EventArgs e) => Refresh();

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Privacy.Enabled == e.Current.Privacy.Enabled)
        {
            return;
        }

        if (e.Current.Privacy.Enabled)
        {
            _provider.Start();
        }
        else
        {
            _provider.Stop();
        }

        Refresh(allowPeek: false);
    }
}
