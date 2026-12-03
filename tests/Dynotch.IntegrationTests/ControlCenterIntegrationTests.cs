using Dynotch.App.Platform.Audio;
using Dynotch.Core.Abstractions;
using Dynotch.Core.ControlCenter;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.IntegrationTests;

/// <summary>
/// Spec §18/§19 against the real Windows. Read-only on purpose: nothing here changes the volume, the output, the
/// brightness, the theme or a radio. The one write sets the current default output as default again (no change), to
/// prove the <c>IPolicyConfig</c> layout without disturbing the user.
/// </summary>
public class ControlCenterIntegrationTests
{
    [Fact]
    public void Lists_output_devices_and_reads_the_volume()
    {
        using var audio = new CoreAudioProvider(NullLogger<CoreAudioProvider>.Instance);
        var outputs = audio.GetDevices(AudioFlow.Output);
        var level = audio.GetLevel(AudioFlow.Output);
        if (outputs.Count == 0)
        {
            Assert.Null(level); // no playback device on this machine
            return;
        }

        Assert.Single(outputs, d => d.IsDefault);
        Assert.NotNull(level);
        Assert.InRange(level!.Volume, 0f, 1f);
        Assert.Equal(outputs.Single(d => d.IsDefault).Id, level.DeviceId);
        Assert.All(outputs, d => Assert.False(string.IsNullOrWhiteSpace(d.Name)));
    }

    [Fact]
    public void Setting_the_current_default_again_succeeds_and_changes_nothing()
    {
        using var audio = new CoreAudioProvider(NullLogger<CoreAudioProvider>.Instance);
        if (audio.GetDevices(AudioFlow.Output).FirstOrDefault(d => d.IsDefault) is not { } current)
        {
            return;
        }

        Assert.True(audio.TrySetDefault(current.Id));
        Assert.Equal(current.Id, audio.GetDevices(AudioFlow.Output).Single(d => d.IsDefault).Id);
    }

    [Fact]
    public async Task Reads_brightness_theme_and_radios()
    {
        var system = new WindowsSystemControls(NullLogger<WindowsSystemControls>.Instance);
        var brightness = await system.GetBrightnessAsync();
        Assert.True(brightness is null or >= 0 and <= 100);
        Assert.NotNull(system.IsDarkMode()); // every Windows 10/11 user profile has the value
        var wifi = await system.GetRadioAsync(RadioKind.WiFi);
        var bluetooth = await system.GetRadioAsync(RadioKind.Bluetooth);
        // Report what this machine has (null = no such radio); reading must never throw.
        Console.WriteLine($"brightness={brightness} wifi={wifi} bluetooth={bluetooth}");
    }
}
