using ExpenseTracker.Services;

namespace ExpenseTracker.Views;

public partial class SettingsPage : ContentPage
{
    private readonly IBackupService _backupService;
    private readonly IAccountService _accountService;
    private readonly IPaymentGatewayService _paymentGatewayService;
    private readonly IPaymentRequestService _paymentRequestService;

    public SettingsPage(
        IBackupService backupService,
        IAccountService accountService,
        IPaymentGatewayService paymentGatewayService,
        IPaymentRequestService paymentRequestService)
    {
        InitializeComponent();
        _backupService = backupService;
        _accountService = accountService;
        _paymentGatewayService = paymentGatewayService;
        _paymentRequestService = paymentRequestService;

        LoadThemePreference();
        LoadAccountState();
        ETransferRecipientEntry.Text = _paymentRequestService.ETransferRecipient;
        OnlineBankingUrlEntry.Text = _paymentRequestService.OnlineBankingUrl;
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

    async void OnSignOutClicked(object sender, EventArgs e)
    {
        await _accountService.SignOutAsync();
        LoadAccountState();
        if (Application.Current is App app)
        {
            app.NavigateToAuth();
        }
    }

    async void OnSetupCardPaymentsClicked(object sender, EventArgs e)
    {
        try
        {
            if (sender is Button button) button.IsEnabled = false;
            var result = await _paymentGatewayService.StartCardRecipientOnboardingAsync();
            PaymentStatusLabel.Text = result.ChargesEnabled && result.PayoutsEnabled
                ? $"Card collection enabled ({result.Mode} mode)."
                : $"Complete the provider onboarding page ({result.Mode} mode).";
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
