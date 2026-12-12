using ExpenseTracker.Models;

namespace ExpenseTracker.Services;

public interface IBackupService
{
    Task<DataBackup> CreateBackupAsync();
    Task<BackupImportResult> ImportBackupAsync(DataBackup backup, bool clearExistingData = true);
    Task<string> ExportBackupAsync(string outputDirectory, string password);
    Task<BackupImportResult> ImportBackupAsync(
        string backupFilePath,
        string password,
        bool clearExistingData = true);
    Task ClearAllDataAsync();
}
