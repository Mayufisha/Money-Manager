using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Models;

namespace ExpenseTracker.Services;

public sealed class AccountService : IAccountService
{
    private readonly IBackupService _backupService;
    private readonly ISupabaseService _supabase;
    private readonly ICloudStatementSyncService _statementSyncService;
    private readonly IUserDataContext _userContext;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private const string LocalFingerprintKey = "CloudSync.LocalFingerprint";
    private const string CloudFingerprintKey = "CloudSync.CloudFingerprint";

    public AccountSession Session => _supabase.Session;
    public string BackendName => "Supabase";

    public AccountService(
        IBackupService backupService,
        ISupabaseService supabase,
        ICloudStatementSyncService statementSyncService,
        IUserDataContext userContext)
    {
        _backupService = backupService;
        _supabase = supabase;
        _statementSyncService = statementSyncService;
        _userContext = userContext;
    }

    public async Task InitializeAsync()
    {
        await _supabase.InitializeAsync();
        SetUserContextFromSession();
    }

    public async Task RegisterAsync(string email, string password)
    {
        await _supabase.SignUpAsync(email, password);
        SetUserContextFromSession();
    }

    public async Task SignInAsync(string email, string password)
    {
        await _supabase.SignInAsync(email, password);
        SetUserContextFromSession();
    }

    public async Task SignOutAsync()
    {
        await _syncLock.WaitAsync();
        try
        {
            await _supabase.SignOutAsync();
            _userContext.Clear();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task DeleteAccountAsync()
    {
        await _syncLock.WaitAsync();
        try
        {
            var userId = _supabase.Session.UserId;
            await _supabase.DeleteAccountAsync();
            await _backupService.ClearAllDataAsync();
            ClearSyncMarkers(userId);
            _userContext.Clear();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task PushToCloudAsync()
    {
        await _syncLock.WaitAsync();
        try
        {
            await PushToCloudCoreAsync();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<BackupImportResult> PullFromCloudAsync()
    {
        await _syncLock.WaitAsync();
        try
        {
            var envelope = await _supabase.GetBackupEnvelopeAsync()
                ?? throw new InvalidOperationException("No cloud backup exists for this account yet.");
            var result = await _backupService.ImportBackupAsync(envelope.Payload, clearExistingData: true);
            SetSyncMarkers(envelope.Payload, envelope.Payload);
            return result;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<CloudSyncResult> AutoSyncAsync()
    {
        if (!_supabase.Session.IsSignedIn)
        {
            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Disabled,
                Message = "Sign in to enable automatic cloud sync."
            };
        }

        await _syncLock.WaitAsync();
        try
        {
            await _statementSyncService.SyncPendingAsync();
            var localBackup = await _backupService.CreateBackupAsync();
            var localFingerprint = GetFingerprint(localBackup);
            var cloudEnvelope = await _supabase.GetBackupEnvelopeAsync();

            if (cloudEnvelope is null)
            {
                await _supabase.UpsertBackupAsync(localBackup);
                SetSyncMarkers(localBackup, localBackup);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Uploaded,
                    Message = "Created the first hosted backup."
                };
            }

            if (cloudEnvelope.Payload is null)
                throw new InvalidDataException("The hosted backup payload is missing.");
            DataBackupValidator.Validate(cloudEnvelope.Payload);
            var cloudFingerprint = GetFingerprint(cloudEnvelope.Payload);
            var previousLocalFingerprint = GetSyncMarker(LocalFingerprintKey);
            var previousCloudFingerprint = GetSyncMarker(CloudFingerprintKey);

            if (string.IsNullOrWhiteSpace(previousLocalFingerprint)
                || string.IsNullOrWhiteSpace(previousCloudFingerprint))
            {
                return await ResolveFirstAutomaticSyncAsync(
                    localBackup,
                    localFingerprint,
                    cloudEnvelope.Payload,
                    cloudFingerprint);
            }

            if (localFingerprint == cloudFingerprint)
            {
                SetSyncMarkers(localBackup, cloudEnvelope.Payload);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.NoChanges,
                    Message = "Your devices are already in sync."
                };
            }

            var localChanged = !localFingerprint.Equals(
                previousLocalFingerprint,
                StringComparison.OrdinalIgnoreCase);
            var cloudChanged = !cloudFingerprint.Equals(
                previousCloudFingerprint,
                StringComparison.OrdinalIgnoreCase);

            if (localChanged && cloudChanged)
            {
                return ConflictResult();
            }

            if (localChanged)
            {
                await _supabase.UpsertBackupAsync(localBackup);
                SetSyncMarkers(localBackup, localBackup);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Uploaded,
                    Message = "Uploaded local changes to the hosted backup."
                };
            }

            if (cloudChanged)
            {
                await _backupService.ImportBackupAsync(cloudEnvelope.Payload, clearExistingData: true);
                var refreshedLocalBackup = await _backupService.CreateBackupAsync();
                SetSyncMarkers(refreshedLocalBackup, cloudEnvelope.Payload);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Downloaded,
                    Message = "Downloaded the latest hosted changes."
                };
            }

            return ConflictResult();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private void SetUserContextFromSession()
    {
        if (_supabase.Session.IsSignedIn)
            _userContext.SetCurrentUser(_supabase.Session.UserId);
        else
            _userContext.Clear();
    }

    private async Task PushToCloudCoreAsync()
    {
        await _statementSyncService.SyncPendingAsync();
        var backup = await _backupService.CreateBackupAsync();
        await _supabase.UpsertBackupAsync(backup);
        SetSyncMarkers(backup, backup);
    }

    private async Task<CloudSyncResult> ResolveFirstAutomaticSyncAsync(
        DataBackup localBackup,
        string localFingerprint,
        DataBackup cloudBackup,
        string cloudFingerprint)
    {
        if (localFingerprint.Equals(cloudFingerprint, StringComparison.OrdinalIgnoreCase))
        {
            SetSyncMarkers(localBackup, cloudBackup);
            return new CloudSyncResult
            {
                Status = CloudSyncStatus.NoChanges,
                Message = "Your devices are already in sync."
            };
        }

        if (IsEmpty(localBackup) && !IsEmpty(cloudBackup))
        {
            await _backupService.ImportBackupAsync(cloudBackup, clearExistingData: true);
            var refreshedLocalBackup = await _backupService.CreateBackupAsync();
            SetSyncMarkers(refreshedLocalBackup, cloudBackup);
            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Downloaded,
                Message = "Downloaded the existing hosted backup to this empty device."
            };
        }

        if (!IsEmpty(localBackup) && IsEmpty(cloudBackup))
        {
            await _supabase.UpsertBackupAsync(localBackup);
            SetSyncMarkers(localBackup, localBackup);
            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Uploaded,
                Message = "Uploaded the existing local data to the empty hosted backup."
            };
        }

        return ConflictResult();
    }

    private CloudSyncResult ConflictResult() => new()
    {
        Status = CloudSyncStatus.Conflict,
        Message = "Both local and hosted data changed. Automatic sync stopped to prevent overwriting data; use Upload or Download Backup explicitly."
    };

    private void SetSyncMarkers(DataBackup localBackup, DataBackup cloudBackup)
    {
        Preferences.Set(GetUserKey(LocalFingerprintKey), GetFingerprint(localBackup));
        Preferences.Set(GetUserKey(CloudFingerprintKey), GetFingerprint(cloudBackup));
    }

    private string GetSyncMarker(string key) => Preferences.Get(GetUserKey(key), string.Empty);

    private void ClearSyncMarkers(string? userId = null)
    {
        userId = string.IsNullOrWhiteSpace(userId) ? _supabase.Session.UserId : userId;
        if (string.IsNullOrWhiteSpace(userId)) return;
        Preferences.Remove(GetUserKey(LocalFingerprintKey, userId));
        Preferences.Remove(GetUserKey(CloudFingerprintKey, userId));
    }

    private string GetUserKey(string key) => GetUserKey(key, _supabase.Session.UserId);

    private static string GetUserKey(string key, string userId) => $"{key}.{userId}";

    private static bool IsEmpty(DataBackup backup) =>
        backup.Transactions.Count == 0
        && backup.FinancialAccounts.Count == 0
        && backup.Statements.Count == 0
        && backup.Goals.Count == 0
        && backup.ScheduledItems.Count == 0
        && backup.ExpenseSplits.Count == 0;

    private static string GetFingerprint(DataBackup backup)
    {
        var canonical = new
        {
            backup.Version,
            Transactions = backup.Transactions
                .OrderBy(item => item.SyncId, StringComparer.OrdinalIgnoreCase),
            FinancialAccounts = backup.FinancialAccounts
                .OrderBy(item => item.InstitutionName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.AccountName, StringComparer.OrdinalIgnoreCase),
            Statements = backup.Statements
                .OrderBy(item => item.FileHash, StringComparer.OrdinalIgnoreCase),
            Goals = backup.Goals
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Deadline)
                .Select(item => new
                {
                    item.Name,
                    item.TargetAmount,
                    item.CurrentAmount,
                    item.Deadline,
                    item.IsCompleted
                }),
            ScheduledItems = backup.ScheduledItems
                .OrderBy(item => item.ScheduledDate)
                .ThenBy(item => item.Note, StringComparer.OrdinalIgnoreCase)
                .Select(item => new
                {
                    item.Amount,
                    item.IsIncome,
                    item.CategoryId,
                    item.ScheduledDate,
                    item.Note,
                    item.Frequency
                }),
            ExpenseSplits = backup.ExpenseSplits
                .OrderBy(item => item.SyncId, StringComparer.OrdinalIgnoreCase)
                .Select(item => new
                {
                    item.SyncId,
                    item.TransactionSyncId,
                    item.Title,
                    item.TotalAmount,
                    item.UserShare,
                    item.Currency,
                    item.SplitMethod,
                    item.CreatedAt,
                    item.UpdatedAt,
                    Participants = item.Participants
                        .OrderBy(participant => participant.SyncId, StringComparer.OrdinalIgnoreCase)
                })
        };
        var json = JsonSerializer.Serialize(canonical, JsonOptions);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };
}
