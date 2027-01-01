using System.Text.Json.Serialization;

namespace ExpenseTracker.Models;

public sealed class CloudBackupEnvelope
{
    [JsonPropertyName("payload")]
    public DataBackup Payload { get; set; } = new();

    [JsonPropertyName("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum CloudSyncStatus
{
    Disabled,
    NoChanges,
    Uploaded,
    Downloaded,
    Conflict
}

public sealed class CloudSyncResult
{
    public CloudSyncStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
}
