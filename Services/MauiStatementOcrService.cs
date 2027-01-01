using Plugin.Maui.OCR;

namespace ExpenseTracker.Services;

public sealed class MauiStatementOcrService : IStatementOcrService
{
    private readonly IOcrService _ocrService;

    public MauiStatementOcrService(IOcrService ocrService)
    {
        _ocrService = ocrService;
    }

    public async Task<string> RecognizeTextAsync(
        byte[] imageBytes,
        CancellationToken cancellationToken = default)
    {
        if (imageBytes.Length == 0) return string.Empty;

        var result = await _ocrService.RecognizeTextAsync(
            imageBytes,
            tryHard: true,
            cancellationToken);

        if (!result.Success) return string.Empty;
        return string.IsNullOrWhiteSpace(result.AllText)
            ? string.Join(Environment.NewLine, result.Lines)
            : result.AllText;
    }
}
