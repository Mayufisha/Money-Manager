namespace ExpenseTracker.Models;

public sealed class MfaFactor
{
    public string Id { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
}

public sealed class MfaEnrollment
{
    public string FactorId { get; init; } = string.Empty;
    public string QrCode { get; init; } = string.Empty;
    public string Secret { get; init; } = string.Empty;
    public string Uri { get; init; } = string.Empty;
}

public sealed class MfaStatus
{
    public bool RequiresEnrollment { get; init; }
    public bool RequiresChallenge { get; init; }
    public MfaFactor? VerifiedFactor { get; init; }
}
