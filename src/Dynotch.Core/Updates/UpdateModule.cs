using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Updates;

public enum UpdateState
{
    /// <summary>Not checked yet in this session.</summary>
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,

    /// <summary>The installer is downloaded and its SHA-256 matches the release.</summary>
    ReadyToInstall,
    Failed,
}

/// <summary>
/// Opt-in update check (spec §43, Configuración → General → Buscar actualizaciones). Asks GitHub for the latest
/// release of the public repository, at most once a day and only while the option is on; nothing about the user is
/// sent (only a "Dynotch/x.y.z" user agent). The installer is downloaded only when the user asks, checked against the
/// SHA-256 published with the release and only then offered to run; the installer itself asks before updating.
/// </summary>
public sealed class UpdateModule : IIslandModule, IDisposable
{
    public const string ModuleId = "dynotch.updates";
    public const string ActivityId = "dynotch.update";

    public static readonly Uri LatestRelease = new("https://api.github.com/repos/Arthuriux/Dynotch/releases/latest");
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);
    private const long MaxInstallerBytes = 400L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly SettingsService _settings;
    private readonly IslandStateMachine _states;
    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private ITimer? _timer;
    private Version? _announced;
    private bool _running;

    public UpdateModule(HttpClient http, SettingsService settings, IslandStateMachine states, Version current, string downloadFolder,
        TimeProvider? time = null, ILogger<UpdateModule>? logger = null)
    {
        _http = http;
        _settings = settings;
        _states = states;
        Current = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
        _folder = downloadFolder;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    /// <summary>The running version (major.minor.patch).</summary>
    public Version Current { get; }

    public UpdateState State { get; private set; } = UpdateState.Idle;

    /// <summary>The newer release, when one was found.</summary>
    public UpdateRelease? Available { get; private set; }

    /// <summary>Download progress, 0..1.</summary>
    public double Progress { get; private set; }

    /// <summary>The verified installer, once downloaded.</summary>
    public string? InstallerPath { get; private set; }

    /// <summary>Raised on any change of state or progress, possibly on a thread-pool thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _running = true;
        _settings.Changed += OnSettingsChanged;
        DeleteOldDownloads();
        Schedule();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _running = false;
        _settings.Changed -= OnSettingsChanged;
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }

        return Task.CompletedTask;
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.General.CheckForUpdates != e.Current.General.CheckForUpdates)
        {
            Schedule();
        }
    }

    /// <summary>Next automatic check: a day after the last one, but never sooner than a short while after start.</summary>
    private void Schedule()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            var general = _settings.Current.General;
            if (!_running || !general.CheckForUpdates)
            {
                return;
            }

            var now = _time.GetUtcNow();
            var due = general.UpdateCheckedAt is { } last && last <= now ? last + Interval - now : TimeSpan.Zero;
            if (due < FirstDelay)
            {
                due = FirstDelay;
            }

            _timer = _time.CreateTimer(_ => _ = CheckAsync(announce: true), null, due, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Asks GitHub for the latest release. <paramref name="announce"/> shows a newer version in the island (once per
    /// version and session); the "Buscar ahora" button only updates the settings page.
    /// </summary>
    public async Task<UpdateState> CheckAsync(bool announce = false, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (State is UpdateState.Checking or UpdateState.Downloading)
            {
                return State;
            }

            State = UpdateState.Checking;
        }

        Raise();
        UpdateState result;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Dynotch", Current.ToString(3)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);

            UpdateRelease? release = null;
            if (response.StatusCode != HttpStatusCode.NotFound) // 404 = no release published yet
            {
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                release = ReleaseParser.Parse(json) ?? throw new InvalidDataException("Unexpected release data.");
            }

            var newer = release is not null && release.Version > Current;
            lock (_gate)
            {
                if (!newer || Available?.Version != release!.Version)
                {
                    InstallerPath = null; // a different release: the old download no longer applies
                }

                Available = newer ? release : null;
                State = newer ? (InstallerPath is not null ? UpdateState.ReadyToInstall : UpdateState.Available) : UpdateState.UpToDate;
                result = State;
            }

            _settings.Update(s => s with { General = s.General with { UpdateCheckedAt = _time.GetUtcNow() } });
            _logger.LogInformation("Update check: latest {Latest}, running {Current}.", release?.Version.ToString(3) ?? "none", Current.ToString(3));
            if (newer && announce)
            {
                Announce(release!);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidDataException or IOException)
        {
            _logger.LogInformation("Update check failed: {Message}", ex.Message);
            lock (_gate)
            {
                State = UpdateState.Failed;
                result = State;
            }
        }

        Raise();
        Schedule();
        return result;
    }

    private void Announce(UpdateRelease release)
    {
        if (_announced == release.Version)
        {
            return;
        }

        _announced = release.Version;
        _states.Post(new IslandActivity
        {
            Id = ActivityId,
            Kind = IslandActivityKind.SystemEvent,
            Priority = IslandPriority.Normal,
            Duration = TimeSpan.FromSeconds(8),
            RequestsPeek = true,
            Glyph = "",
            Title = Loc.Format("Update_AvailableTitle", release.Version.ToString(3)),
            Subtitle = Loc.Get("Update_AvailableWhere"),
        });
    }

    /// <summary>
    /// Downloads the installer of <see cref="Available"/> and checks it against the published SHA-256. Returns the
    /// file when it matches; a file that does not match is deleted and never offered.
    /// </summary>
    public async Task<string?> DownloadAsync(CancellationToken cancellationToken = default)
    {
        UpdateRelease release;
        lock (_gate)
        {
            if (State == UpdateState.ReadyToInstall && InstallerPath is not null && File.Exists(InstallerPath))
            {
                return InstallerPath;
            }

            if (Available is not { CanInstall: true } available || State is UpdateState.Checking or UpdateState.Downloading)
            {
                return null;
            }

            release = available;
            State = UpdateState.Downloading;
            Progress = 0;
        }

        Raise();
        var target = Path.Combine(_folder, Path.GetFileName(release.InstallerName!));
        var partial = target + ".part";
        try
        {
            if (release.InstallerSize > MaxInstallerBytes)
            {
                throw new InvalidDataException("Installer larger than expected.");
            }

            Directory.CreateDirectory(_folder);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DownloadTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, release.InstallerUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Dynotch", Current.ToString(3)));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                var lastReport = 0.0;
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > release.InstallerSize)
                    {
                        throw new InvalidDataException("Installer larger than published.");
                    }

                    sha.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                    Progress = (double)total / release.InstallerSize;
                    if (Progress - lastReport >= 0.02)
                    {
                        lastReport = Progress;
                        Raise();
                    }
                }
            }

            var hash = Convert.ToHexString(sha.GetHashAndReset());
            if (total != release.InstallerSize || !string.Equals(hash, release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Installer does not match the release (SHA-256 {hash}).");
            }

            File.Move(partial, target, overwrite: true);
            lock (_gate)
            {
                InstallerPath = target;
                Progress = 1;
                State = UpdateState.ReadyToInstall;
            }

            _logger.LogInformation("Update {Version} downloaded and verified.", release.Version.ToString(3));
            Raise();
            return target;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Update download failed: {Message}", ex.Message);
            TryDelete(partial);
            lock (_gate)
            {
                State = UpdateState.Failed;
            }

            Raise();
            return null;
        }
    }

    /// <summary>Installers from earlier updates are not kept.</summary>
    private void DeleteOldDownloads()
    {
        try
        {
            if (Directory.Exists(_folder))
            {
                foreach (var file in Directory.EnumerateFiles(_folder))
                {
                    TryDelete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not clean the update folder.");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // in use or gone; it is retried on the next start
        }
    }

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
