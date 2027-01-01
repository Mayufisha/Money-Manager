using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ExpenseTracker.Models;
using ExpenseTracker.Security;

namespace ExpenseTracker.Services;

public sealed class SupabaseService : ISupabaseService
{
    private const string EmailKey = "Supabase.Email";
    private const string AccessTokenKey = "Supabase.AccessToken";
    private const string RefreshTokenKey = "Supabase.RefreshToken";
    private const string UserIdKey = "Supabase.UserId";
    private const string ExpiresAtKey = "Supabase.ExpiresAtUtc";

    private readonly HttpClient _httpClient;
    private readonly bool _requireMfa;
    private bool _initialized;

    public AccountSession Session { get; } = new();

    public SupabaseService(SupabaseOptions options, HttpClient httpClient)
    {
        _httpClient = httpClient;
        _requireMfa = options.RequireMfa;
        Session.ProjectUrl = options.ProjectUrl.Trim().TrimEnd('/');
        Session.PublishableKey = options.PublishableKey.Trim();
        Session.Email = Preferences.Get(EmailKey, string.Empty);
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;

        Session.AccessToken = await GetSecureValueAsync(AccessTokenKey);
        Session.RefreshToken = await GetSecureValueAsync(RefreshTokenKey);
        Session.UserId = await GetSecureValueAsync(UserIdKey);

        var expiresAtValue = await GetSecureValueAsync(ExpiresAtKey);
        if (long.TryParse(expiresAtValue, out var expiresAtUnix))
        {
            Session.ExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(expiresAtUnix);
        }

        if (!Session.IsConfigured || string.IsNullOrWhiteSpace(Session.RefreshToken))
        {
            await ClearSessionAsync();
            return;
        }

        try
        {
            await RefreshSessionAsync();
        }
        catch
        {
            await ClearSessionAsync();
        }
    }

    public async Task SignUpAsync(string email, string password)
    {
        ValidateCredentials(email, password, enforceMinimumPasswordLength: true);
        EnsureConfigured();

        using var request = CreateRequest(HttpMethod.Post, "/auth/v1/signup", includeAuth: false);
        request.Content = CreateJsonContent(new { email = email.Trim(), password });
        using var response = await _httpClient.SendAsync(request);
        var auth = await ReadResponseAsync<AuthResponse>(response);

        if (!string.IsNullOrWhiteSpace(auth.AccessToken))
        {
            await SaveSessionAsync(auth, email.Trim());
        }
        else
        {
            Session.Email = email.Trim();
            Preferences.Set(EmailKey, Session.Email);
        }
    }

    public async Task SignInAsync(string email, string password)
    {
        ValidateCredentials(email, password, enforceMinimumPasswordLength: false);
        EnsureConfigured();

        using var request = CreateRequest(
            HttpMethod.Post,
            "/auth/v1/token?grant_type=password",
            includeAuth: false);
        request.Content = CreateJsonContent(new { email = email.Trim(), password });
        using var response = await _httpClient.SendAsync(request);
        var auth = await ReadResponseAsync<AuthResponse>(response);
        await SaveSessionAsync(auth, email.Trim());
    }

    public async Task SignOutAsync()
    {
        try
        {
            if (Session.IsConfigured && Session.IsSignedIn)
            {
                using var request = CreateRequest(HttpMethod.Post, "/auth/v1/logout", includeAuth: true);
                using var response = await _httpClient.SendAsync(request);
            }
        }
        finally
        {
            await ClearSessionAsync();
        }
    }

    public async Task DeleteAccountAsync()
    {
        await EnsureActiveSessionAsync();
        await InvokeFunctionAsync<JsonElement>("delete-account", new { confirm = true });
        await ClearSessionAsync();
    }

    public async Task UpsertBackupAsync(DataBackup backup)
    {
        await EnsureActiveSessionAsync();

        using var request = CreateRequest(
            HttpMethod.Post,
            "/rest/v1/user_backups?on_conflict=user_id",
            includeAuth: true);
        request.Headers.TryAddWithoutValidation("Prefer", "resolution=merge-duplicates,return=minimal");
        request.Content = CreateJsonContent(new[]
        {
            new BackupRow
            {
                UserId = Session.UserId,
                Payload = backup,
                UpdatedAt = DateTimeOffset.UtcNow
            }
        });

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);
    }

    public async Task<DataBackup?> GetBackupAsync()
    {
        return (await GetBackupEnvelopeAsync())?.Payload;
    }

    public async Task<CloudBackupEnvelope?> GetBackupEnvelopeAsync()
    {
        await EnsureActiveSessionAsync();

        var userId = Uri.EscapeDataString(Session.UserId);
        using var request = CreateRequest(
            HttpMethod.Get,
            $"/rest/v1/user_backups?select=payload,updated_at&user_id=eq.{userId}&limit=1",
            includeAuth: true);
        using var response = await _httpClient.SendAsync(request);
        var rows = await ReadResponseAsync<List<BackupRow>>(response);
        var row = rows.FirstOrDefault();
        if (row is null) return null;
        if (row.Payload is null)
            throw new InvalidDataException("Supabase returned a backup without a payload.");

        return new CloudBackupEnvelope
        {
            Payload = row.Payload,
            UpdatedAt = row.UpdatedAt
        };
    }

    public async Task<string> UploadStatementAsync(Stream content, string objectPath, string contentType)
    {
        await EnsureActiveSessionAsync();
        if (!Regex.IsMatch(objectPath, @"^[0-9a-f]{64}\.(csv|pdf)$", RegexOptions.IgnoreCase))
            throw new InvalidOperationException("Invalid statement storage path.");

        var storagePath = $"{Session.UserId}/{objectPath.ToLowerInvariant()}";
        using var request = CreateRequest(
            HttpMethod.Post,
            $"/storage/v1/object/statements/{storagePath}",
            includeAuth: true);
        request.Headers.TryAddWithoutValidation("x-upsert", "true");
        request.Content = new StreamContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);
        return storagePath;
    }

    public async Task<TResponse> InvokeFunctionAsync<TResponse>(string functionName, object payload)
    {
        await EnsureActiveSessionAsync();
        if (string.IsNullOrWhiteSpace(functionName)
            || functionName.Any(character => !char.IsLetterOrDigit(character) && character != '-'))
        {
            throw new InvalidOperationException("Invalid Supabase function name.");
        }

        using var request = CreateRequest(
            HttpMethod.Post,
            $"/functions/v1/{functionName}",
            includeAuth: true);
        request.Content = CreateJsonContent(payload);
        using var response = await _httpClient.SendAsync(request);
        return await ReadResponseAsync<TResponse>(response);
    }

    public async Task<PaymentRequestResult?> GetPaymentRequestAsync(string paymentRequestId)
    {
        await EnsureActiveSessionAsync();
        if (!Guid.TryParse(paymentRequestId, out _))
            throw new InvalidOperationException("Invalid payment request identifier.");

        var id = Uri.EscapeDataString(paymentRequestId);
        using var request = CreateRequest(
            HttpMethod.Get,
            $"/rest/v1/payment_requests?select=id,status,checkoutUrl:checkout_url,paidAt:paid_at,expiresAt:expires_at&id=eq.{id}&limit=1",
            includeAuth: true);
        using var response = await _httpClient.SendAsync(request);
        var rows = await ReadResponseAsync<List<PaymentRequestResult>>(response);
        return rows.FirstOrDefault();
    }

    public async Task<MfaStatus> GetMfaStatusAsync()
    {
        await EnsureActiveSessionAsync();

        using var request = CreateRequest(HttpMethod.Get, "/auth/v1/factors", includeAuth: true);
        using var response = await _httpClient.SendAsync(request);
        using var document = await ReadJsonDocumentAsync(response);
        var factors = ParseFactors(document.RootElement);
        var verifiedFactor = factors.FirstOrDefault(factor =>
            factor.Status.Equals("verified", StringComparison.OrdinalIgnoreCase));

        return new MfaStatus
        {
            RequiresEnrollment = _requireMfa && verifiedFactor is null,
            RequiresChallenge = verifiedFactor is not null && !Session.IsMfaVerified,
            VerifiedFactor = verifiedFactor
        };
    }

    public async Task<MfaEnrollment> EnrollTotpAsync()
    {
        await EnsureActiveSessionAsync();

        using var request = CreateRequest(HttpMethod.Post, "/auth/v1/factors", includeAuth: true);
        request.Content = CreateJsonContent(new
        {
            factor_type = "totp",
            friendly_name = "Money Manager"
        });
        using var response = await _httpClient.SendAsync(request);
        using var document = await ReadJsonDocumentAsync(response);
        var root = document.RootElement;
        var totp = root.TryGetProperty("totp", out var totpElement)
            ? totpElement
            : root;

        return new MfaEnrollment
        {
            FactorId = GetRequiredString(root, "id"),
            QrCode = GetOptionalString(totp, "qr_code"),
            Secret = GetOptionalString(totp, "secret"),
            Uri = GetOptionalString(totp, "uri")
        };
    }

    public async Task VerifyMfaAsync(string factorId, string code)
    {
        await EnsureActiveSessionAsync();
        ValidateFactorId(factorId);
        if (!Regex.IsMatch(code ?? string.Empty, "^\\d{6}$"))
            throw new InvalidOperationException("Enter the six-digit authenticator code.");

        using var challengeRequest = CreateRequest(
            HttpMethod.Post,
            $"/auth/v1/factors/{factorId}/challenge",
            includeAuth: true);
        using var challengeResponse = await _httpClient.SendAsync(challengeRequest);
        using var challengeDocument = await ReadJsonDocumentAsync(challengeResponse);
        var challengeId = GetRequiredString(challengeDocument.RootElement, "id");

        using var verifyRequest = CreateRequest(
            HttpMethod.Post,
            $"/auth/v1/factors/{factorId}/verify",
            includeAuth: true);
        verifyRequest.Content = CreateJsonContent(new
        {
            code,
            challenge_id = challengeId
        });
        using var verifyResponse = await _httpClient.SendAsync(verifyRequest);
        var auth = await ReadResponseAsync<AuthResponse>(verifyResponse);
        // Verification returns the upgraded AAL2 session; retain it for RLS requests.
        await SaveSessionAsync(auth, Session.Email);
    }

    public async Task UnenrollMfaAsync(string factorId)
    {
        if (_requireMfa)
            throw new InvalidOperationException("Authenticator security is required for this release.");

        await EnsureActiveSessionAsync();
        ValidateFactorId(factorId);

        using var request = CreateRequest(
            HttpMethod.Delete,
            $"/auth/v1/factors/{factorId}",
            includeAuth: true);
        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);
        await RefreshSessionAsync();
    }

    private async Task EnsureActiveSessionAsync()
    {
        EnsureConfigured();
        if (string.IsNullOrWhiteSpace(Session.RefreshToken))
        {
            throw new InvalidOperationException("Sign in before using cloud sync.");
        }

        if (!Session.IsSignedIn || Session.ExpiresAtUtc <= DateTimeOffset.UtcNow.AddMinutes(1))
        {
            await RefreshSessionAsync();
        }
    }

    private async Task RefreshSessionAsync()
    {
        using var request = CreateRequest(
            HttpMethod.Post,
            "/auth/v1/token?grant_type=refresh_token",
            includeAuth: false);
        request.Content = CreateJsonContent(new { refresh_token = Session.RefreshToken });
        using var response = await _httpClient.SendAsync(request);
        var auth = await ReadResponseAsync<AuthResponse>(response);
        await SaveSessionAsync(auth, Session.Email);
    }

    private async Task SaveSessionAsync(AuthResponse auth, string fallbackEmail)
    {
        if (string.IsNullOrWhiteSpace(auth.AccessToken)
            || string.IsNullOrWhiteSpace(auth.RefreshToken)
            || string.IsNullOrWhiteSpace(auth.User?.Id))
        {
            throw new InvalidOperationException("Supabase returned an incomplete session.");
        }

        Session.AccessToken = auth.AccessToken;
        Session.RefreshToken = auth.RefreshToken;
        Session.UserId = auth.User.Id;
        Session.Email = auth.User.Email ?? fallbackEmail;
        Session.AssuranceLevel = ReadAssuranceLevel(Session.AccessToken);
        Session.ExpiresAtUtc = auth.ExpiresAt > 0
            ? DateTimeOffset.FromUnixTimeSeconds(auth.ExpiresAt)
            : DateTimeOffset.UtcNow.AddSeconds(auth.ExpiresIn);

        Preferences.Set(EmailKey, Session.Email);
        await SecureStorage.Default.SetAsync(AccessTokenKey, Session.AccessToken);
        await SecureStorage.Default.SetAsync(RefreshTokenKey, Session.RefreshToken);
        await SecureStorage.Default.SetAsync(UserIdKey, Session.UserId);
        await SecureStorage.Default.SetAsync(
            ExpiresAtKey,
            Session.ExpiresAtUtc.ToUnixTimeSeconds().ToString());
    }

    private async Task ClearSessionAsync()
    {
        Session.AccessToken = string.Empty;
        Session.RefreshToken = string.Empty;
        Session.UserId = string.Empty;
        Session.AssuranceLevel = "aal1";
        Session.ExpiresAtUtc = default;
        SecureStorage.Default.Remove(AccessTokenKey);
        SecureStorage.Default.Remove(RefreshTokenKey);
        SecureStorage.Default.Remove(UserIdKey);
        SecureStorage.Default.Remove(ExpiresAtKey);
        await Task.CompletedTask;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, bool includeAuth)
    {
        EnsureConfigured();
        var request = new HttpRequestMessage(method, $"{Session.ProjectUrl}{path}");
        request.Headers.TryAddWithoutValidation("apikey", Session.PublishableKey);
        if (includeAuth)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Session.AccessToken);
        }

        return request;
    }

    private static StringContent CreateJsonContent(object value) =>
        new(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json");

    private static async Task<T> ReadResponseAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(GetErrorMessage(json, response));
        }

        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidOperationException("Supabase returned an invalid response.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        var json = await response.Content.ReadAsStringAsync();
        throw new InvalidOperationException(GetErrorMessage(json, response));
    }

    private static async Task<JsonDocument> ReadJsonDocumentAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(GetErrorMessage(json, response));

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Supabase returned an invalid response.");
        }
    }

    private static IReadOnlyList<MfaFactor> ParseFactors(JsonElement root)
    {
        var values = root.ValueKind == JsonValueKind.Array
            ? root.EnumerateArray().ToArray()
            : EnumerateFactorContainers(root).ToArray();

        return values
            .Where(element => element.ValueKind == JsonValueKind.Object)
            .Select(element => new MfaFactor
            {
                Id = GetOptionalString(element, "id"),
                Type = GetOptionalString(element, "factor_type", "type"),
                Status = GetOptionalString(element, "status"),
                FriendlyName = GetOptionalString(element, "friendly_name")
            })
            .Where(factor => !string.IsNullOrWhiteSpace(factor.Id))
            .ToArray();
    }

    private static IEnumerable<JsonElement> EnumerateFactorContainers(JsonElement root)
    {
        foreach (var property in new[] { "factors", "all", "totp" })
        {
            if (!root.TryGetProperty(property, out var value)) continue;
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in value.EnumerateArray()) yield return element;
            }
        }
    }

    private static string GetRequiredString(JsonElement element, string propertyName)
    {
        var value = GetOptionalString(element, propertyName);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"Supabase response is missing {propertyName}.")
            : value;
    }

    private static string GetOptionalString(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            if (element.TryGetProperty(propertyName, out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static void ValidateFactorId(string factorId)
    {
        if (!Guid.TryParse(factorId, out _))
            throw new InvalidOperationException("Invalid authenticator factor identifier.");
    }

    private static string ReadAssuranceLevel(string accessToken)
    {
        try
        {
            var parts = accessToken.Split('.');
            if (parts.Length < 2) return "aal1";
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - payload.Length % 4) % 4), '=');
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            return GetOptionalString(document.RootElement, "aal") is { Length: > 0 } aal
                ? aal
                : "aal1";
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return "aal1";
        }
    }

    private static string GetErrorMessage(string json, HttpResponseMessage response)
    {
        if ((int)response.StatusCode >= 500)
            return $"The hosted service is unavailable ({(int)response.StatusCode}).";

        try
        {
            var error = JsonSerializer.Deserialize<SupabaseError>(json, JsonOptions);
            return error?.Message
                ?? error?.ErrorDescription
                ?? error?.Error
                ?? $"Supabase request failed ({(int)response.StatusCode}).";
        }
        catch (JsonException)
        {
            return $"Supabase request failed ({(int)response.StatusCode}).";
        }
    }

    private void EnsureConfigured()
    {
        if (!Session.IsConfigured)
        {
            throw new InvalidOperationException("Configure the Supabase project URL and publishable key first.");
        }
    }

    private static void ValidateCredentials(
        string email,
        string password,
        bool enforceMinimumPasswordLength)
    {
        if (!CredentialPolicy.IsValidEmail(email))
        {
            throw new InvalidOperationException("Enter a valid email.");
        }

        var passwordError = CredentialPolicy.GetPasswordError(password, enforceMinimumPasswordLength);
        if (passwordError != null) throw new InvalidOperationException(passwordError);
    }

    private static async Task<string> GetSecureValueAsync(string key)
    {
        try
        {
            return await SecureStorage.Default.GetAsync(key) ?? string.Empty;
        }
        catch
        {
            SecureStorage.Default.Remove(key);
            return string.Empty;
        }
    }

    private sealed class AuthResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = string.Empty;

        [JsonPropertyName("refresh_token")]
        public string RefreshToken { get; set; } = string.Empty;

        [JsonPropertyName("expires_in")]
        public long ExpiresIn { get; set; }

        [JsonPropertyName("expires_at")]
        public long ExpiresAt { get; set; }

        [JsonPropertyName("user")]
        public AuthUser? User { get; set; }
    }

    private sealed class AuthUser
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("email")]
        public string? Email { get; set; }
    }

    private sealed class BackupRow
    {
        [JsonPropertyName("user_id")]
        public string UserId { get; set; } = string.Empty;

        [JsonPropertyName("payload")]
        public DataBackup Payload { get; set; } = new();

        [JsonPropertyName("updated_at")]
        public DateTimeOffset UpdatedAt { get; set; }
    }

    private sealed class SupabaseError
    {
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("msg")]
        public string? Msg
        {
            set => Message ??= value;
        }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("error_description")]
        public string? ErrorDescription { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
}
