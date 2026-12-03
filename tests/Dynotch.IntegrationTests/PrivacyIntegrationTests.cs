using Dynotch.App.Platform.Privacy;
using Dynotch.Core.Privacy;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.IntegrationTests;

/// <summary>Spec §16 against the real consent store. Read-only: only reads what Windows already records.</summary>
public class PrivacyIntegrationTests
{
    [Fact]
    public void Reads_the_consent_store_and_evaluates_it()
    {
        using var provider = new ConsentStorePrivacyProvider(NullLogger<ConsentStorePrivacyProvider>.Instance);
        provider.Start();
        var entries = provider.ReadEntries();

        foreach (var e in entries)
        {
            Assert.True(e.StartFileTime > 0);
            Assert.False(string.IsNullOrWhiteSpace(e.FallbackName));
            Assert.False(string.IsNullOrWhiteSpace(provider.DisplayName(e)));
        }

        // Whatever is in use now must be a running app; stopped entries never count.
        var active = PrivacyEvaluator.Active(entries, provider, Environment.ProcessPath);
        Assert.All(active, u => Assert.Contains(entries, e => e.KeyName == u.AppKey && e.MarkedInUse));
        provider.Stop();
    }

    [Fact]
    public void Live_capture_monitor_starts_reads_and_stops_cleanly()
    {
        using var monitor = new LiveCaptureMonitor(NullLogger.Instance);
        var thread = new Thread(monitor.Start);
        thread.SetApartmentState(ApartmentState.STA); // the island calls it from the UI thread
        thread.Start();
        thread.Join();

        var snapshot = monitor.Snapshot();
        Assert.All(snapshot, s => Assert.True(s.ProcessId > 0));
        monitor.Stop();
        Assert.Empty(monitor.Snapshot());
    }

    [Fact]
    public void Process_keys_match_the_consent_store_format()
    {
        var key = ConsentStorePrivacyProvider.KeyOf(Environment.ProcessId);
        Assert.NotNull(key);
        Assert.False(key.Value.Packaged);
        Assert.Equal(Environment.ProcessPath, new ConsentEntry(PrivacyResource.Microphone, key.Value.Name, false, 1, 0).ExePath, ignoreCase: true);
    }
}
