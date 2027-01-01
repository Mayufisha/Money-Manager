using ExpenseTracker.Models;

namespace ExpenseTracker.Services;

public sealed class CloudSyncCoordinator : ICloudSyncCoordinator, IDisposable
{
    private static readonly TimeSpan SyncInterval = TimeSpan.FromMinutes(5);
    private readonly IAccountService _accountService;
    private readonly SemaphoreSlim _runLock = new(1, 1);
    private CancellationTokenSource? _cancellationTokenSource;
    private Task? _worker;

    public CloudSyncCoordinator(IAccountService accountService)
    {
        _accountService = accountService;
        LastResult = new CloudSyncResult
        {
            Status = CloudSyncStatus.Disabled,
            Message = "Automatic sync has not started."
        };
    }

    public CloudSyncResult LastResult { get; private set; }

    public void Start()
    {
        if (!_accountService.BackendName.Equals("Supabase", StringComparison.OrdinalIgnoreCase)
            || !_accountService.Session.IsSignedIn
            || _worker is { IsCompleted: false })
            return;

        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = new CancellationTokenSource();
        _worker = RunAsync(_cancellationTokenSource.Token);
    }

    public void Stop()
    {
        _cancellationTokenSource?.Cancel();
        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = null;
        _worker = null;
    }

    public async Task<CloudSyncResult> SyncNowAsync()
    {
        await _runLock.WaitAsync();
        try
        {
            LastResult = await _accountService.AutoSyncAsync();
            return LastResult;
        }
        finally
        {
            _runLock.Release();
        }
    }

    public void Dispose()
    {
        Stop();
        _runLock.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await SyncNowAsync();
                await Task.Delay(SyncInterval, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                try
                {
                    await Task.Delay(SyncInterval, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }
}
