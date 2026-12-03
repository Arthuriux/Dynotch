using NAudio.CoreAudioApi;

namespace Dynotch.App.Platform.Recording;

internal static class AudioDevices
{
    /// <summary>Active microphones (endpoint id, friendly name). Empty when audio enumeration is unavailable.</summary>
    public static IReadOnlyList<(string Id, string Name)> Microphones()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                .Select(d => (d.ID, d.FriendlyName))
                .ToArray();
        }
        catch (Exception ex)
        {
            App.LogWarning($"Microphones could not be listed: {ex.Message}");
            return [];
        }
    }
}
