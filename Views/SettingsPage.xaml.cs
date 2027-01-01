using ExpenseTracker.Services;

using ExpenseTracker.Models;

namespace ExpenseTracker.Views;

public partial class SettingsPage : ContentPage
{
    private readonly IBackupService _backupService;
    private readonly IAccountService _accountService;
    private readonly IPaymentGatewayService _paymentGatewayService;
    private readonly IPaymentRequestService _paymentRequestService;
    private readonly ISupabaseService _supabaseService;
    private readonly ICloudSyncCoordinator _cloudSyncCoordinator;

    public SettingsPage(
        IBackupService backupService,
        IAccountService accountService,
        IPaymentGatewayService paymentGatewayService,
        IPaymentRequestService paymentRequestService,
        ISupabaseService supabaseService,
        ICloudSyncCoordinator cloudSyncCoordinator)
    {
        InitializeComponent();
        _backupService = backupService;
        _accountService = accountService;
        _paymentGatewayService = paymentGatewayService;
        _paymentRequestService = paymentRequestService;
        _supabaseService = supabaseService;
        _cloudSyncCoordinator = cloudSyncCoordinator;

        LoadThemePreference();
        LoadAccountState();
        CloudSyncStatusLabel.Text = _cloudSyncCoordinator.LastResult.Message;
        ETransferRecipientEntry.Text = _paymentRequestService.ETransferRecipient;
        OnlineBankingUrlEntry.Text = _paymentRequestService.OnlineBankingUrl;
        _ = LoadMfaStateAsync();
    }

    private async Task LoadMfaStateAsync()
    {
        if (!_supabaseService.Session.IsConfigured || !_supabaseService.Session.IsSignedIn)
            return;

        MfaSection.IsVisible = true;
        try
        {
            await RefreshMfaStateAsync();
        }
        catch (Exception ex)
        {
            MfaStatusLabel.Text = $"Authenticator status unavailable: {ex.Message}";
        }
    }

    private async Task RefreshMfaStateAsync()
    {
        var status = await _supabaseService.GetMfaStatusAsync();
        MfaStatusLabel.Text = status.VerifiedFactor is null
            ? "Not configured"
            : status.RequiresChallenge ? "Configured; sign-in verification is pending" : "Configured and verified";
        MfaSetupButton.IsVisible = status.VerifiedFactor is null;
        MfaRemoveButton.IsVisible = status.VerifiedFactor is not null;
    }

    void LoadThemePreference()
    {
        try
        {
            if (Preferences.ContainsKey("AppTheme"))
            {
                var savedTheme = Preferences.Get("AppTheme", "System");
                ThemePicker.SelectedIndex = savedTheme switch
                {
                    "Light" => 1,
                    "Dark" => 2,
                    _ => 0
                };
            }
            else
            {
                ThemePicker.SelectedIndex = App.Current?.UserAppTheme switch
                {
                    AppTheme.Light => 1,
                    AppTheme.Dark => 2,
                    _ => 0
                };
            }
        }
        catch (Exception)
        {
            ThemePicker.SelectedIndex = 0;
        }
    }

    void OnThemeChanged(object sender, EventArgs e)
    {
        if (App.Current == null) return;

        try
        {
            switch (ThemePicker.SelectedIndex)
            {
                case 1:
                    App.Current.UserAppTheme = AppTheme.Light;
                    Preferences.Set("AppTheme", "Light");
                    break;
                case 2:
                    App.Current.UserAppTheme = AppTheme.Dark;
                    Preferences.Set("AppTheme", "Dark");
                    break;
                default:
                    App.Current.UserAppTheme = AppTheme.Unspecified;
                    Preferences.Set("AppTheme", "System");
                    break;
            }
        }
        catch (Exception)
        {
        }
    }

    async void OnExportBackupClicked(object sender, EventArgs e)
    {
        try
        {
            if (sender is Button button)
            {
                button.IsEnabled = false;
                button.Text = "Exporting...";
            }

            var password = await DisplayPromptAsync(
                "Protect Backup",
                "Enter a 12-128 character password. You will need it to import this backup.",
                "Export",
                "Cancel",
                "Backup password",
                maxLength: 128,
                keyboard: Keyboard.Default);
            if (string.IsNullOrWhiteSpace(password)) return;

            var confirmation = await DisplayPromptAsync(
                "Confirm Backup Password",
                "Re-enter the backup password.",
                "Confirm",
                "Cancel",
                "Backup password",
                maxLength: 128,
                keyboard: Keyboard.Default);
            if (!string.Equals(password, confirmation, StringComparison.Ordinal))
                throw new InvalidOperationException("The backup passwords do not match.");

            var path = await _backupService.ExportBackupAsync(FileSystem.CacheDirectory, password);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Money Manager Backup",
                File = new ShareFile(path)
            });
        }
        catch (Exception)
        {
            await DisplayAlert("Error", "Failed to export backup.", "OK");
        }
        finally
        {
            if (sender is Button button)
            {
                button.IsEnabled = true;
                button.Text = "Export Backup";
            }
        }
    }

    async void OnImportBackupClicked(object sender, EventArgs e)
    {
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Choose backup file",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.WinUI, new[] { ".mmbackup", ".json" } },
                    { DevicePlatform.Android, new[] { "application/octet-stream", "application/json", "text/json" } },
                    { DevicePlatform.iOS, new[] { "public.data", "public.json" } },
                    { DevicePlatform.MacCatalyst, new[] { "public.data", "public.json" } }
                })
            });

            if (file == null)
            {
                return;
            }

            var password = await DisplayPromptAsync(
                "Backup Password",
                "Enter the password used to protect this backup. Leave blank only for an older plaintext JSON backup.",
                "Continue",
                "Cancel",
                "Password (optional for legacy JSON)",
                maxLength: 128,
                keyboard: Keyboard.Default);
            if (password == null) return;

            var confirm = await DisplayAlert(
                "Import Backup",
                "Importing a backup will replace your existing transactions, goals, and scheduled items. Continue?",
                "Import",
                "Cancel");

            if (!confirm)
            {
                return;
            }

            if (sender is Button button)
            {
                button.IsEnabled = false;
                button.Text = "Importing...";
            }

            var result = await _backupService.ImportBackupAsync(file.FullPath, password, clearExistingData: true);
            await DisplayAlert(
                "Import Complete",
                $"Transactions: {result.ImportedTransactions}\nSplits: {result.ImportedSplits}\nStatements: {result.ImportedStatements}\nGoals: {result.ImportedGoals}\nScheduled items: {result.ImportedScheduledItems}",
                "OK");
        }
        catch (Exception)
        {
            await DisplayAlert("Error", "Failed to import backup file.", "OK");
        }
        finally
        {
            if (sender is Button button)
            {
                button.IsEnabled = true;
                button.Text = "Import Backup";
            }
        }
    }

    async void OnUploadSyncClicked(object sender, EventArgs e)
    {
        try
        {
            await _accountService.PushToCloudAsync();
            await DisplayAlert("Account Backup", "Your local data was uploaded successfully.", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Backup Error", ex.Message, "OK");
        }
    }

    async void OnDownloadSyncClicked(object sender, EventArgs e)
    {
        try
        {
            var result = await _accountService.PullFromCloudAsync();
            await DisplayAlert(
                "Account Backup",
                $"Downloaded data.\nTransactions: {result.ImportedTransactions}\nSplits: {result.ImportedSplits}\nStatements: {result.ImportedStatements}\nGoals: {result.ImportedGoals}\nScheduled: {result.ImportedScheduledItems}",
                "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Backup Error", ex.Message, "OK");
        }
    }

    async void OnSyncNowClicked(object sender, EventArgs e)
    {
        try
        {
            if (sender is Button button) button.IsEnabled = false;
            var result = await _cloudSyncCoordinator.SyncNowAsync();
            CloudSyncStatusLabel.Text = result.Message;
            if (result.Status == CloudSyncStatus.Conflict)
            {
                await DisplayAlert("Cloud Sync Conflict", result.Message, "OK");
            }
        }
        catch (Exception ex)
        {
            CloudSyncStatusLabel.Text = $"Automatic sync unavailable: {ex.Message}";
        }
        finally
        {
            if (sender is Button button) button.IsEnabled = true;
        }
    }

    async void OnSignOutClicked(object sender, EventArgs e)
    {
        await _accountService.SignOutAsync();
        LoadAccountState();
        if (Application.Current is App app)
        {
            app.NavigateToAuth();
        }
    }

    async void OnDeleteAccountClicked(object sender, EventArgs e)
    {
        try
        {
            var confirmed = await DisplayAlert(
                "Delete Account",
                "This permanently deletes your hosted account and cloud data, then clears this device. This cannot be undone.",
                "Continue",
                "Cancel");
            if (!confirmed) return;

            var confirmation = await DisplayPromptAsync(
                "Confirm Deletion",
                "Type DELETE to permanently delete the account.",
                "Delete",
                "Cancel",
                "DELETE",
                maxLength: 6,
                keyboard: Keyboard.Default);
            if (!string.Equals(confirmation, "DELETE", StringComparison.Ordinal)) return;

            DeleteAccountButton.IsEnabled = false;
            await _accountService.DeleteAccountAsync();
            await DisplayAlert("Account Deleted", "Your account and local financial data were deleted.", "OK");
            if (Application.Current is App app) app.NavigateToAuth();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Account Deletion", ex.Message, "OK");
        }
        finally
        {
            DeleteAccountButton.IsEnabled = true;
        }
    }

    async void OnSetupCardPaymentsClicked(object sender, EventArgs e)
    {
        try
        {
            if (sender is Button button) button.IsEnabled = false;
            var result = await _paymentGatewayService.StartCardRecipientOnboardingAsync();
            PaymentStatusLabel.Text = result.ChargesEnabled && result.PayoutsEnabled
                ? $"Card test requests enabled ({result.Mode} mode). Live money movement remains disabled."
                : $"Complete the test provider onboarding page ({result.Mode} mode). Live money movement remains disabled.";
        }
        catch (Exception ex)
        {
            await DisplayAlert("Payment Setup", ex.Message, "OK");
        }
        finally
        {
            if (sender is Button button) button.IsEnabled = true;
        }
    }

    async void OnSavePaymentPreferencesClicked(object sender, EventArgs e)
    {
        try
        {
            _paymentRequestService.SavePreferences(
                ETransferRecipientEntry.Text ?? string.Empty,
                OnlineBankingUrlEntry.Text ?? string.Empty);
            PaymentStatusLabel.Text = "Payment preferences saved on this device.";
        }
        catch (Exception ex)
        {
            await DisplayAlert("Payment Preferences", ex.Message, "OK");
        }
    }

    async void OnMfaSetupClicked(object sender, EventArgs e)
    {
        try
        {
            MfaSetupButton.IsEnabled = false;
            var enrollment = await _supabaseService.EnrollTotpAsync();
            await DisplayAlert(
                "Set Up Authenticator",
                "Add this account to your authenticator app using the QR code from the enrollment response, or enter this secret manually:\n\n"
                + enrollment.Secret
                + "\n\nURI:\n"
                + enrollment.Uri,
                "Continue");
            var code = await DisplayPromptAsync(
                "Verify Authenticator",
                "Enter the six-digit code from your authenticator app.",
                "Verify",
                "Cancel",
                "6-digit code",
                maxLength: 6,
                keyboard: Keyboard.Numeric);
            if (string.IsNullOrWhiteSpace(code)) return;

            await _supabaseService.VerifyMfaAsync(enrollment.FactorId, code);
            await RefreshMfaStateAsync();
            await DisplayAlert("Authenticator", "Authenticator security is enabled.", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Authenticator Setup", ex.Message, "OK");
        }
        finally
        {
            MfaSetupButton.IsEnabled = true;
        }
    }

    async void OnMfaRemoveClicked(object sender, EventArgs e)
    {
        try
        {
            var confirmed = await DisplayAlert(
                "Remove Authenticator",
                "This reduces account protection. Continue?",
                "Remove",
                "Cancel");
            if (!confirmed) return;

            var status = await _supabaseService.GetMfaStatusAsync();
            if (status.VerifiedFactor is null) return;
            await _supabaseService.UnenrollMfaAsync(status.VerifiedFactor.Id);
            await RefreshMfaStateAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Authenticator", ex.Message, "OK");
        }
    }

    private void LoadAccountState()
    {
        var session = _accountService.Session;
        ProjectStatusLabel.Text = _accountService.BackendName;
        BackendDescriptionLabel.Text = _accountService.BackendName.Equals("Supabase", StringComparison.OrdinalIgnoreCase)
            ? "Encrypted network sessions and per-user cloud backups use the configured Supabase project."
            : "Local development accounts are bound to this computer and are not for internet deployment.";
        AccountStatusLabel.Text = session.IsSignedIn
            ? $"Signed in as {session.Email}"
            : "Not signed in";
    }
}
