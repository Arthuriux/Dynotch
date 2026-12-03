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
}
