using ExpenseTracker.Services;
using Microsoft.Maui.Controls;

namespace ExpenseTracker;

public partial class App : Application
{
    private readonly IAccountService _accountService;
    private readonly IBackendBootstrapper _backendBootstrapper;
    private readonly ISupabaseService _supabaseService;

    public App(
        IAccountService accountService,
        IBackendBootstrapper backendBootstrapper,
        ISupabaseService supabaseService)
    {
        InitializeComponent();
        _accountService = accountService;
        _backendBootstrapper = backendBootstrapper;
        _supabaseService = supabaseService;
        ApplySavedTheme();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new Views.StartupPage(_accountService, _backendBootstrapper, _supabaseService));
        window.Destroying += (_, _) => _backendBootstrapper.Stop();
        return window;
    }

    public void NavigateToMainShell()
    {
        if (Windows.Count == 0) return;
        Windows[0].Page = new AppShell();
    }

    public void NavigateToAuth()
    {
        if (Windows.Count == 0) return;
        Windows[0].Page = new NavigationPage(new Views.AuthPage(_accountService, _supabaseService));
    }

    private void ApplySavedTheme()
    {
        var savedTheme = Preferences.Get("AppTheme", "System");
        UserAppTheme = savedTheme switch
        {
            "Light" => AppTheme.Light,
            "Dark" => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };
    }
}
