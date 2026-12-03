using System.Net.Http.Headers;

namespace Dynotch.Core.Music;

/// <summary>Stores secrets (API tokens) encrypted for the current Windows user.</summary>
public interface ISecretStore
{
    string? Get(string name);

    void Set(string name, string? value);
}

/// <summary>
/// AudD (https://audd.io) recognition: POST https://api.audd.io/ with <c>api_token</c>, the clip as <c>file</c>
/// and <c>return=apple_music,spotify</c>. Needs the user's own API token and an Internet connection.
/// </summary>
public sealed class AudDProvider(HttpClient http, ISecretStore secrets, TimeProvider? time = null) : IMusicRecognitionProvider
{
    public const string ProviderId = "audd";
    public const string TokenSecret = "audd.token";
    private static readonly Uri Endpoint = new("https://api.audd.io/");

    public string Id => ProviderId;

    public string ServiceName => AudDResponse.ServiceName;

    public bool RequiresInternet => true;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(secrets.Get(TokenSecret));

    public async Task<RecognitionOutcome> IdentifyAsync(AudioClip clip, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clip);
        var token = secrets.Get(TokenSecret);
        if (string.IsNullOrWhiteSpace(token))
        {
            return RecognitionOutcome.Fail("no token");
        }

        using var form = new MultipartFormDataContent
        {
            { new StringContent(token.Trim()), "api_token" },
            { new StringContent("apple_music,spotify"), "return" },
        };
        var file = new ByteArrayContent(clip.ToWav());
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "clip.wav");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await http.PostAsync(Endpoint, form, timeout.Token).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return RecognitionOutcome.Fail($"HTTP {(int)response.StatusCode}");
        }

        return AudDResponse.Parse(json, (time ?? TimeProvider.System).GetUtcNow());
    }
}
