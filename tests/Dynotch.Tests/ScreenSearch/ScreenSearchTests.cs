using Dynotch.Core.Layout;
using Dynotch.Core.ScreenSearch;
using Dynotch.Core.Settings;

namespace Dynotch.Tests.ScreenSearch;

public class QrContentTests
{
    [Fact]
    public void Url_codes_are_links()
    {
        var qr = QrContent.Parse("https://example.com/menu?mesa=4");
        Assert.Equal(QrKind.Url, qr.Kind);
        Assert.Equal("https://example.com/menu?mesa=4", qr.Url);
    }

    [Fact]
    public void Unsafe_schemes_are_plain_text()
    {
        Assert.Equal(QrKind.Text, QrContent.Parse("javascript:alert(1)").Kind);
        Assert.Equal(QrKind.Text, QrContent.Parse("file:///C:/Windows/system32/calc.exe").Kind);
        Assert.Equal(QrKind.Text, QrContent.Parse("Hola mundo").Kind);
    }

    [Fact]
    public void Wifi_codes_expose_network_and_password()
    {
        var qr = QrContent.Parse("WIFI:T:WPA;S:Casa Pérez;P:secreta123;;");
        Assert.Equal(QrKind.Wifi, qr.Kind);
        Assert.Equal("Casa Pérez", qr.Ssid);
        Assert.Equal("secreta123", qr.Password);
        Assert.Equal("WPA", qr.Security);
        Assert.False(qr.Hidden);
    }

    [Fact]
    public void Wifi_escapes_and_any_field_order()
    {
        var qr = QrContent.Parse(@"WIFI:S:Mi\;Red\:5G;H:true;P:a\\b\;c\""d;T:WPA2;;");
        Assert.Equal("Mi;Red:5G", qr.Ssid);
        Assert.Equal("a\\b;c\"d", qr.Password);
        Assert.True(qr.Hidden);
    }

    [Fact]
    public void Open_networks_and_invalid_wifi()
    {
        var open = QrContent.Parse("WIFI:T:nopass;S:Cafe;;");
        Assert.Equal(QrKind.Wifi, open.Kind);
        Assert.Null(open.Password);
        Assert.Equal(QrKind.Text, QrContent.Parse("WIFI:T:WPA;P:x;;").Kind); // no SSID
    }
}

public class TextFinderTests
{
    [Fact]
    public void Finds_links_and_trims_punctuation()
    {
        var urls = TextFinder.FindUrls("Visita https://dynotch.app/docs. O www.ejemplo.com, y (https://a.b/c?x=1).");
        Assert.Equal(["https://dynotch.app/docs", "https://www.ejemplo.com/", "https://a.b/c?x=1"], urls);
    }

    [Fact]
    public void Ignores_non_links_and_duplicates()
    {
        Assert.Empty(TextFinder.FindUrls("ftp://x.y nada http:// localhost"));
        Assert.Single(TextFinder.FindUrls("https://x.com https://x.com"));
        Assert.Empty(TextFinder.FindUrls(null));
    }

    [Fact]
    public void Matching_is_case_and_accent_insensitive()
    {
        string[] words = ["Configuración", "de", "la", "Isla", "y", "configuracion"];
        Assert.Equal([0, 5], TextFinder.Match(words, "CONFIGURACIÓN"));
        Assert.Equal([2, 3], TextFinder.Match(words, "la isla"));
        Assert.Equal([3], TextFinder.Match(words, "sla"));
        Assert.Empty(TextFinder.Match(words, "   "));
        Assert.Empty(TextFinder.Match(words, "isla de"));
    }

    [Fact]
    public void Web_search_urls_are_escaped()
    {
        Assert.Equal("https://www.bing.com/search?q=hola%20mundo%20%26%20m%C3%A1s",
            TextFinder.SearchUrl(WebSearchEngine.Bing, "hola\n  mundo & más"));
        Assert.StartsWith("https://www.google.com/search?q=", TextFinder.SearchUrl(WebSearchEngine.Google, "x"));
        Assert.StartsWith("https://duckduckgo.com/?q=", TextFinder.SearchUrl(WebSearchEngine.DuckDuckGo, "x"));
        Assert.True(TextFinder.SearchUrl(WebSearchEngine.Bing, new string('a', 2000)).Length < 600);
    }
}

public class ScreenImageTests
{
    [Fact]
    public void Crop_copies_rows_and_clamps()
    {
        var bytes = new byte[4 * 4 * 4];
        for (var i = 0; i < 16; i++)
        {
            bytes[i * 4] = (byte)i; // pixel index in the blue channel
        }

        var image = new ScreenImage(bytes, 4, 4);
        var crop = image.Crop(new PixelRect(1, 1, 2, 2))!;
        Assert.Equal(2, crop.Width);
        Assert.Equal([5, 6, 9, 10], Enumerable.Range(0, 4).Select(i => (int)crop.Bgra[i * 4]));
        Assert.Equal(1, image.Crop(new PixelRect(3, 3, 10, 10))!.Width);
        Assert.Null(image.Crop(new PixelRect(5, 5, 2, 2)));
    }
}

public class ScreenSearchAnalyzerTests
{
    private sealed class FakeOcr(OcrResult? result, bool fail = false) : IOcrProvider
    {
        public string? Language { get; private set; } = "unset";
        public IReadOnlyList<(string Tag, string Name)> AvailableLanguages => [("es-MX", "español")];

        public Task<OcrResult> RecognizeAsync(ScreenImage image, string? language, CancellationToken cancellationToken = default)
        {
            Language = language;
            return fail ? throw new InvalidOperationException("no language") : Task.FromResult(result!);
        }
    }

    private sealed class FakeQr(params string[] codes) : IQrDecoder
    {
        public bool Fail { get; init; }
        public IReadOnlyList<string> Decode(ScreenImage image) => Fail ? throw new InvalidOperationException() : codes;
    }

    private static readonly ScreenImage Image = new(new byte[16], 2, 2);

    private static OcrResult Lines(params string[] lines) =>
        new(lines.Select(l => new OcrLine(l, l.Split(' ').Select(w => new OcrWord(w, new PixelRect(0, 0, 1, 1))).ToArray())).ToArray(), "es");

    [Fact]
    public async Task Combines_text_links_and_codes()
    {
        var ocr = new FakeOcr(Lines("Menú del día", "Más en www.cafe.mx"));
        var analyzer = new ScreenSearchAnalyzer(ocr, new FakeQr("https://cafe.mx/carta", "https://cafe.mx/carta", "WIFI:S:Cafe;P:1234;;"));
        var r = await analyzer.AnalyzeAsync(Image, "  ");

        Assert.Null(ocr.Language); // blank = profile languages
        Assert.Equal("Menú del día" + Environment.NewLine + "Más en www.cafe.mx", r.Text);
        Assert.Equal(["https://www.cafe.mx/", "https://cafe.mx/carta"], r.Urls);
        Assert.Equal(2, r.Codes.Count);
        Assert.Equal(QrKind.Wifi, r.Codes[1].Kind);
        Assert.False(r.OcrFailed);
    }

    [Fact]
    public async Task One_engine_failing_does_not_hide_the_other()
    {
        var noOcr = await new ScreenSearchAnalyzer(new FakeOcr(null, fail: true), new FakeQr("https://a.io")).AnalyzeAsync(Image, "es-MX");
        Assert.True(noOcr.OcrFailed);
        Assert.False(noOcr.HasText);
        Assert.Equal(["https://a.io/"], noOcr.Urls);

        var noQr = await new ScreenSearchAnalyzer(new FakeOcr(Lines("hola")), new FakeQr { Fail = true }).AnalyzeAsync(Image, null);
        Assert.Empty(noQr.Codes);
        Assert.True(noQr.HasText);
    }

    [Fact]
    public void Settings_are_normalized()
    {
        var s = SettingsNormalizer.Normalize(new AppSettings
        {
            ScreenSearch = new ScreenSearchSettings { OcrLanguage = "es-MX; drop", SaveFolder = "rel", SearchEngine = (WebSearchEngine)9 },
        }).ScreenSearch;
        Assert.Equal(string.Empty, s.OcrLanguage);
        Assert.Equal(string.Empty, s.SaveFolder);
        Assert.Equal(WebSearchEngine.Bing, s.SearchEngine);
        Assert.Equal("es-MX", SettingsNormalizer.Normalize(new AppSettings { ScreenSearch = new ScreenSearchSettings { OcrLanguage = "es-MX" } }).ScreenSearch.OcrLanguage);
    }
}
