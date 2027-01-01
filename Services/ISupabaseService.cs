using ExpenseTracker.Models;

namespace ExpenseTracker.Services;

public interface ISupabaseService
{
    AccountSession Session { get; }
    Task InitializeAsync();
    Task SignUpAsync(string email, string password);
    Task ResendSignUpConfirmationAsync(string email);
    Task SignInAsync(string email, string password);
    Task<bool> TryHandleAuthCallbackAsync(Uri callbackUri);
    Task SignOutAsync();
    Task DeleteAccountAsync();
    Task UpsertBackupAsync(DataBackup backup);
    Task<DataBackup?> GetBackupAsync();
    Task<CloudBackupEnvelope?> GetBackupEnvelopeAsync();
    Task<string> UploadStatementAsync(Stream content, string objectPath, string contentType);
    Task<TResponse> InvokeFunctionAsync<TResponse>(string functionName, object payload);
    Task<PaymentRequestResult?> GetPaymentRequestAsync(string paymentRequestId);
    Task<MfaStatus> GetMfaStatusAsync();
    Task<MfaEnrollment> EnrollTotpAsync();
    Task VerifyMfaAsync(string factorId, string code);
    Task UnenrollMfaAsync(string factorId);
}
