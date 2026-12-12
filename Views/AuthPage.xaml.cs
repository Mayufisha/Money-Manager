using ExpenseTracker.Services;

namespace ExpenseTracker.Views;

public partial class AuthPage : ContentPage
{
    private readonly IAccountService _accountService;

    public AuthPage(IAccountService accountService)
    {
        InitializeComponent();
        _accountService = accountService;
        EmailEntry.Text = _accountService.Session.Email;
        var isHosted = _accountService.BackendName.Equals("Supabase", StringComparison.OrdinalIgnoreCase);
        BackendTitleLabel.Text = isHosted ? "Secure hosted account" : "Local development account";
        BackendDescriptionLabel.Text = isHosted
            ? "Authentication and cross-device backups use the configured Supabase project."
            : "This loopback server is for development only and is not an internet deployment.";
    }

    private async void OnSignUpClicked(object sender, EventArgs e)
    {
        try
        {
            await _accountService.RegisterAsync(EmailEntry.Text ?? string.Empty, PasswordEntry.Text ?? string.Empty);
            if (_accountService.Session.IsSignedIn)
            {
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
            NavigateToMain();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Login Error", ex.Message, "OK");
        }
    }

    private void NavigateToMain()
    {
        if (Application.Current is App app)
        {
            app.NavigateToMainShell();
        }
    }
}
