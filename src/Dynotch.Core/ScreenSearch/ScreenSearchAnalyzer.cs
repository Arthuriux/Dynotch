using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.ScreenSearch;

/// <summary>Everything found in a selected region.</summary>
public sealed record ScreenSearchResult(OcrResult Ocr, IReadOnlyList<string> Urls, IReadOnlyList<QrContent> Codes, bool OcrFailed)
{
    public string Text => Ocr.Text;

    public bool HasText => Ocr.Lines.Count > 0;
}

/// <summary>Runs OCR and QR detection on a region (both local, in parallel). A failing engine never hides the other's result.</summary>
public sealed class ScreenSearchAnalyzer(IOcrProvider ocr, IQrDecoder qr, ILogger<ScreenSearchAnalyzer>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<ScreenSearchResult> AnalyzeAsync(ScreenImage image, string? language, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        var qrTask = Task.Run(() =>
        {
            try
            {
                return qr.Decode(image);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "QR detection failed.");
                return (IReadOnlyList<string>)[];
            }
        }, cancellationToken);

        var ocrFailed = false;
        OcrResult text;
        try
        {
            text = await ocr.RecognizeAsync(image, string.IsNullOrWhiteSpace(language) ? null : language, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OCR failed.");
            text = OcrResult.Empty;
            ocrFailed = true;
        }

        var codes = (await qrTask.ConfigureAwait(false))
            .Where(c => !string.IsNullOrEmpty(c))
            .Distinct(StringComparer.Ordinal)
            .Select(QrContent.Parse)
            .ToArray();

        var urls = TextFinder.FindUrls(text.Text)
            .Concat(codes.Where(c => c.Kind == QrKind.Url).Select(c => c.Url!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new ScreenSearchResult(text, urls, codes, ocrFailed);
    }
}
