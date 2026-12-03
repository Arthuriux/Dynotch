using Dynotch.App.Platform.Media;
using Microsoft.Extensions.Logging.Abstractions;
using Windows.Media;
using Windows.Media.Control;
using Windows.Media.Playback;

namespace Dynotch.IntegrationTests;

/// <summary>
/// Spec §55 "media": the real GlobalSystemMediaTransportControls provider. The test publishes its own media session
/// (a silent MediaPlayer with its transport controls) so it never touches the user's music.
/// </summary>
public class MediaIntegrationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Title = "Dynotch integration test";

    [Fact]
    public async Task Provider_reads_and_controls_a_real_media_session()
    {
        using var player = new MediaPlayer();
        player.CommandManager.IsEnabled = false;
        var smtc = player.SystemMediaTransportControls;
        smtc.IsEnabled = true;
        smtc.IsPlayEnabled = true;
        smtc.IsPauseEnabled = true;
        smtc.DisplayUpdater.Type = MediaPlaybackType.Music;
        smtc.DisplayUpdater.MusicProperties.Title = Title;
        smtc.DisplayUpdater.MusicProperties.Artist = "Dynotch";
        smtc.DisplayUpdater.Update();
        smtc.PlaybackStatus = MediaPlaybackStatus.Playing;

        var pressed = new TaskCompletionSource<SystemMediaTransportControlsButton>(TaskCreationOptions.RunContinuationsAsynchronously);
        smtc.ButtonPressed += (_, e) => pressed.TrySetResult(e.Button);

        try
        {
            // The session is visible to the system media manager.
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var ours = await Eventually(() => manager.GetSessions().FirstOrDefault(s => IsOurs(s)));
            Assert.NotNull(ours);

            await using var provider = new WindowsMediaProvider(NullLogger<WindowsMediaProvider>.Instance, TimeProvider.System);
            await provider.StartAsync();

            // Windows picks the "current" session itself; when another app is playing it may stay on that one.
            var current = manager.GetCurrentSession();
            if (current is null || !IsOurs(current))
            {
                output.WriteLine("Another media session is current; only reading was checked.");
                Assert.Equal(current?.SourceAppUserModelId, provider.Current?.SourceAppId);
                return;
            }

            var snapshot = await Eventually(() => provider.Current is { Title: Title } s ? s : null);
            Assert.NotNull(snapshot);
            Assert.Equal("Dynotch", snapshot.Artist);
            Assert.True(snapshot.IsPlaying);

            // Control path: the provider's command reaches this session's transport controls.
            Assert.True(await provider.PlayPauseAsync());
            var button = await pressed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(SystemMediaTransportControlsButton.Pause, button);

            // A status change is observed by the provider.
            smtc.PlaybackStatus = MediaPlaybackStatus.Paused;
            // When another app is playing, Windows may make that session current as soon as ours pauses: the
            // provider then (correctly) follows it. Either way the change must be observed.
            var observed = await Eventually(() => provider.Current is { } s && (s.Title != Title || !s.IsPlaying) ? s : null);
            Assert.True(observed is not null, $"Still seen as playing: {provider.Current?.Title} ({provider.Current?.SourceAppId}), current session: {manager.GetCurrentSession()?.SourceAppUserModelId}");
            output.WriteLine(observed!.Title == Title
                ? "Read, control and status change checked on the test's own session."
                : $"After pausing, Windows made {observed.SourceAppId} current; the provider followed it.");
        }
        finally
        {
            smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            smtc.IsEnabled = false;
        }
    }

    private static bool IsOurs(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.TryGetMediaPropertiesAsync().AsTask().GetAwaiter().GetResult()?.Title == Title;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task<T?> Eventually<T>(Func<T?> probe) where T : class
    {
        for (var i = 0; i < 50; i++)
        {
            if (probe() is { } value)
            {
                return value;
            }

            await Task.Delay(100);
        }

        return null;
    }
}
