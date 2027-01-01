namespace ExpenseTracker.Services;

public sealed class UnsupportedStatementOcrService : IStatementOcrService
{
    public Task<string> RecognizeTextAsync(
        byte[] imageBytes,
        CancellationToken cancellationToken = default)
        => Task.FromResult(string.Empty);
}
