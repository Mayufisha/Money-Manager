using ExpenseTracker.Services;

namespace ExpenseTracker.Views;

public partial class AuthPage : ContentPage
{
    private readonly IAccountService _accountService;
    private readonly ISupabaseService _supabaseService;
    private bool _restoredSessionChecked;

    public AuthPage(IAccountService accountService, ISupabaseService supabaseService)
    {
        InitializeComponent();
        _accountService = accountService;
        _supabaseService = supabaseService;
        EmailEntry.Text = _accountService.Session.Email;
        var isHosted = _accountService.BackendName.Equals("Supabase", StringComparison.OrdinalIgnoreCase);
        BackendTitleLabel.Text = isHosted ? "Secure hosted account" : "Local development account";
        BackendDescriptionLabel.Text = isHosted
            ? "Authentication and cross-device backups use the configured Supabase project."
            : "This loopback server is for development only and is not an internet deployment.";
        ResendConfirmationButton.IsVisible = isHosted;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_restoredSessionChecked || !_accountService.Session.IsSignedIn) return;
        _restoredSessionChecked = true;

        try
        {
            await EnsureMfaAsync();
            NavigateToMain();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Authenticator Verification", ex.Message, "OK");
        }
    }

    private async void OnSignUpClicked(object sender, EventArgs e)
    {
        try
        {
            await _accountService.RegisterAsync(EmailEntry.Text ?? string.Empty, PasswordEntry.Text ?? string.Empty);
            if (_accountService.Session.IsSignedIn)
            {
                await EnsureMfaAsync();
                NavigateToMain();
                return;
            }

            await DisplayAlert(
                "Confirm Your Email",
                "Your account was created. Check your email, confirm the address, then sign in.",
                "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Account Error", ex.Message, "OK");
        }
    }

    private async void OnLoginClicked(object sender, EventArgs e)
    {
        try
        {
            await _accountService.SignInAsync(EmailEntry.Text ?? string.Empty, PasswordEntry.Text ?? string.Empty);
            await EnsureMfaAsync();
            NavigateToMain();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Login Error", ex.Message, "OK");
        }
    }

    private async void OnResendConfirmationClicked(object sender, EventArgs e)
    {
        try
        {
            await _supabaseService.ResendSignUpConfirmationAsync(EmailEntry.Text ?? string.Empty);
            await DisplayAlert(
                "Confirmation Email Sent",
                "Check your inbox and use the newest email. It will return to Money Manager automatically.",
                "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Confirmation Error", ex.Message, "OK");
        }
    }

    private async Task EnsureMfaAsync()
    {
        if (!_supabaseService.Session.IsConfigured || !_supabaseService.Session.IsSignedIn)
            return;

        var status = await _supabaseService.GetMfaStatusAsync();
        if (status.RequiresEnrollment)
        {
            var enrollment = await _supabaseService.EnrollTotpAsync();
            await DisplayAlert(
                "Set Up Authenticator",
                "Scan the QR code from the Supabase enrollment response with an authenticator app. If it cannot be displayed, add the account manually using this secret:\n\n"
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
            if (string.IsNullOrWhiteSpace(code))
                throw new InvalidOperationException("Authenticator setup was cancelled.");

            await _supabaseService.VerifyMfaAsync(enrollment.FactorId, code);
        }
        else if (status.RequiresChallenge && status.VerifiedFactor is not null)
        {
            var code = await DisplayPromptAsync(
                "Authenticator Code",
                "Enter the six-digit code from your authenticator app.",
                "Verify",
                "Cancel",
                "6-digit code",
                maxLength: 6,
                keyboard: Keyboard.Numeric);
            if (string.IsNullOrWhiteSpace(code))
                throw new InvalidOperationException("Authenticator verification was cancelled.");

            await _supabaseService.VerifyMfaAsync(status.VerifiedFactor.Id, code);
        }

        var finalStatus = await _supabaseService.GetMfaStatusAsync();
        if (finalStatus.RequiresEnrollment || finalStatus.RequiresChallenge)
            throw new InvalidOperationException("Authenticator verification is required before continuing.");
    }

    private void NavigateToMain()
    {
        if (Application.Current is App app)
        {
            app.NavigateToMainShell();
        }
    }
}
