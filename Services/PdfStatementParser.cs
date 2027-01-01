using System.Globalization;
using System.Text.RegularExpressions;
using ExpenseTracker.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace ExpenseTracker.Services;

public static partial class PdfStatementParser
{
    private const int MaximumPageCount = 500;
    private const int MaximumExtractedCharacters = 5_000_000;
    private const int MaximumOcrImagesPerPage = 4;
    private const int MaximumOcrImageBytes = 20 * 1024 * 1024;

    public static async Task<IReadOnlyList<ParsedStatementTransaction>> ParseAsync(
        string filePath,
        StatementAmountConvention amountConvention,
        IStatementOcrService? ocrService = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run<IReadOnlyList<ParsedStatementTransaction>>(async () =>
        {
            using var document = PdfDocument.Open(filePath);
            if (document.NumberOfPages > MaximumPageCount)
                throw new InvalidDataException("PDF statements cannot exceed 500 pages.");

            var extractedPages = new List<string>(document.NumberOfPages);
            var extractedCharacterCount = 0;
            foreach (var page in document.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pageText = ContentOrderTextExtractor.GetText(page);
                if (string.IsNullOrWhiteSpace(pageText) && ocrService is not null)
                    pageText = await RecognizePageImagesAsync(page, ocrService, cancellationToken);

                extractedCharacterCount += pageText.Length;
                if (extractedCharacterCount > MaximumExtractedCharacters)
                    throw new InvalidDataException("The PDF contains too much extracted text to process safely.");
                extractedPages.Add(pageText);
            }

            var extractedText = string.Join(Environment.NewLine, extractedPages);

            if (string.IsNullOrWhiteSpace(extractedText))
            {
                throw new InvalidDataException(
                    ocrService is null
                        ? "This PDF has no selectable text. Use a build with on-device OCR or export a CSV statement."
                        : "This PDF has no selectable text and on-device OCR did not recognize a usable statement. Export a CSV statement or a text-based PDF.");
            }

            var transactions = ParseExtractedText(extractedText, amountConvention);
            if (transactions.Count == 0)
            {
                throw new InvalidDataException(
                    "Text was read from the PDF, but no transaction rows were recognized. Use CSV for this statement layout.");
            }

            return transactions;
        }, cancellationToken);
    }

    private static async Task<string> RecognizePageImagesAsync(
        UglyToad.PdfPig.Content.Page page,
        IStatementOcrService ocrService,
        CancellationToken cancellationToken)
    {
        var recognizedText = new List<string>();
        foreach (var image in page.GetImages().Take(MaximumOcrImagesPerPage))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGetRecognizableImageBytes(image, out var imageBytes)
                || imageBytes.Length > MaximumOcrImageBytes)
                continue;

            try
            {
                var text = await ocrService.RecognizeTextAsync(imageBytes, cancellationToken);
                if (!string.IsNullOrWhiteSpace(text)) recognizedText.Add(text);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                              or IOException
                                              or NotSupportedException)
            {
                // A page may contain an unsupported image encoding. Continue with any
                // other page images so a valid OCR result is still useful.
            }
        }

        return string.Join(Environment.NewLine, recognizedText);
    }

    private static bool TryGetRecognizableImageBytes(IPdfImage image, out byte[] bytes)
    {
        if (image.TryGetPng(out var png) && png.Length > 0)
        {
            bytes = png;
            return true;
        }

        var raw = image.RawMemory.ToArray();
        if (IsPng(raw) || IsJpeg(raw))
        {
            bytes = raw;
            return true;
        }

        bytes = Array.Empty<byte>();
        return false;
    }

    private static bool IsPng(IReadOnlyList<byte> bytes) =>
        bytes.Count >= 8
        && bytes[0] == 0x89
        && bytes[1] == 0x50
        && bytes[2] == 0x4E
        && bytes[3] == 0x47
        && bytes[4] == 0x0D
        && bytes[5] == 0x0A
        && bytes[6] == 0x1A
        && bytes[7] == 0x0A;

    private static bool IsJpeg(IReadOnlyList<byte> bytes) =>
        bytes.Count >= 3
        && bytes[0] == 0xFF
        && bytes[1] == 0xD8
        && bytes[2] == 0xFF;

    public static IReadOnlyList<ParsedStatementTransaction> ParseExtractedText(
        string extractedText,
        StatementAmountConvention amountConvention)
    {
        var parsedRows = new List<(DateTime Date, string Description, decimal SignedAmount)>();
        var lines = extractedText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var line = string.Join(' ', rawLine.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var dateMatch = TransactionDateRegex().Match(line);
            if (!dateMatch.Success || !TryParseDate(dateMatch.Groups["date"].Value, out var date))
                continue;

            var amountMatches = TransactionAmountRegex().Matches(line[dateMatch.Length..]);
            if (amountMatches.Count == 0) continue;

            var amountMatch = amountMatches[0];
            if (!TryParseAmount(amountMatch.Groups["amount"].Value, out var signedAmount)
                || signedAmount == 0)
                continue;

            var descriptionStart = dateMatch.Length;
            var descriptionLength = amountMatch.Index;
            var description = line.Substring(descriptionStart, descriptionLength).Trim(' ', '-', '|');
            if (string.IsNullOrWhiteSpace(description))
                description = "PDF statement transaction";

            parsedRows.Add((date, description, signedAmount));
        }

        var detectedConvention = StatementTransactionClassifier.DetectAmountConvention(
            parsedRows.Select(row => (
                row.SignedAmount,
                StatementTransactionClassifier.ClassifyExplicit(row.Description))),
            amountConvention);

        return parsedRows.Select(row =>
            {
                var decision = StatementTransactionClassifier.ClassifySignedAmountWithEvidence(
                    row.Description,
                    row.SignedAmount,
                    detectedConvention);
                return new ParsedStatementTransaction
                {
                    Date = row.Date,
                    Description = row.Description,
                    Amount = Math.Abs(row.SignedAmount),
                    Type = decision.Type,
                    RequiresReview = decision.RequiresReview,
                    ClassificationReason = decision.Reason
                };
            })
            .ToList();
    }

    private static bool TryParseDate(string value, out DateTime date)
    {
        var formats = new[]
        {
            "yyyy-MM-dd", "yyyy/MM/dd", "MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "M-d-yyyy",
            "MMM d yyyy", "MMM dd yyyy", "MMMM d yyyy", "MMMM dd yyyy"
        };
        var normalized = value.Replace(",", string.Empty).Trim();
        if (DateTime.TryParseExact(
                normalized,
                formats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out date))
            return true;

        var formatsWithoutYear = new[] { "MMM d", "MMM dd", "MMMM d", "MMMM dd", "MM/dd", "M/d" };
        if (DateTime.TryParseExact(
                normalized,
                formatsWithoutYear,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out var partialDate))
        {
            date = new DateTime(DateTime.Today.Year, partialDate.Month, partialDate.Day);
            return true;
        }

        return DateTime.TryParse(normalized, CultureInfo.CurrentCulture, DateTimeStyles.None, out date);
    }

    private static bool TryParseAmount(string value, out decimal amount)
    {
        var normalized = value.Trim();
        var isNegativeParentheses = normalized.StartsWith('(') && normalized.EndsWith(')');
        normalized = normalized
            .Trim('(', ')')
            .Replace("CAD", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("$", string.Empty)
            .Replace(" ", string.Empty);

        var parsed = decimal.TryParse(
            normalized,
            NumberStyles.Number | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out amount);
        if (parsed && isNegativeParentheses) amount = -Math.Abs(amount);
        return parsed;
    }

    [GeneratedRegex(
        @"^\s*(?<date>(?:\d{4}[-/]\d{1,2}[-/]\d{1,2})|(?:\d{1,2}[-/]\d{1,2}(?:[-/]\d{2,4})?)|(?:[A-Za-z]{3,9}\s+\d{1,2}(?:,?\s+\d{4})?))\s+",
        RegexOptions.CultureInvariant)]
    private static partial Regex TransactionDateRegex();

    [GeneratedRegex(
        @"(?<![\d.])(?<amount>\(?\s*(?:CAD\s*)?\$?\s*-?(?:\d{1,3}(?:,\d{3})+|\d+)\.\d{2}\s*\)?)(?![\d.])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TransactionAmountRegex();
}
