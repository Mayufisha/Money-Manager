namespace ExpenseTracker.Services;

public interface IStatementOcrService
{
    Task<string> RecognizeTextAsync(byte[] imageBytes, CancellationToken cancellationToken = default);
}
