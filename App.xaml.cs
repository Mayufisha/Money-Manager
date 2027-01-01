using ExpenseTracker.Services;
using Microsoft.Maui.Controls;

namespace ExpenseTracker;

public partial class App : Application
{
    private readonly IAccountService _accountService;
    private readonly IBackendBootstrapper _backendBootstrapper;
    private readonly ISupabaseService _supabaseService;
    private readonly ICloudSyncCoordinator _cloudSyncCoordinator;

    public App(
        IAccountService accountService,
        IBackendBootstrapper backendBootstrapper,
        ISupabaseService supabaseService,
        ICloudSyncCoordinator cloudSyncCoordinator)
    {
        InitializeComponent();
        _accountService = accountService;
        _backendBootstrapper = backendBootstrapper;
        _supabaseService = supabaseService;
        _cloudSyncCoordinator = cloudSyncCoordinator;
        ApplySavedTheme();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new Views.StartupPage(_accountService, _backendBootstrapper, _supabaseService));
        window.Destroying += (_, _) =>
        {
            _cloudSyncCoordinator.Stop();
            _backendBootstrapper.Stop();
        };
        return window;
    }

    public void NavigateToMainShell()
    {
        if (Windows.Count == 0) return;
        _cloudSyncCoordinator.Start();
        Windows[0].Page = new AppShell();
    }

    public void NavigateToAuth()
    {
        if (Windows.Count == 0) return;
        _cloudSyncCoordinator.Stop();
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
