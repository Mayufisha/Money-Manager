using ExpenseTracker.Models;

namespace ExpenseTracker.Services;

public interface ICloudSyncCoordinator
{
    CloudSyncResult LastResult { get; }
    void Start();
    void Stop();
    Task<CloudSyncResult> SyncNowAsync();
}
