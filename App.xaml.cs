using ExpenseTracker.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;

namespace ExpenseTracker;

public partial class App : Application
{
    private readonly IAccountService _accountService;
    private readonly IBackendBootstrapper _backendBootstrapper;
    private readonly ISupabaseService _supabaseService;
    private readonly ICloudSyncCoordinator _cloudSyncCoordinator;
    private Uri? _pendingAuthCallback;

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
        MainThread.BeginInvokeOnMainThread(() => _ = ProcessPendingAuthCallbackAsync());
        window.Destroying += (_, _) =>
        {
            _cloudSyncCoordinator.Stop();
            _backendBootstrapper.Stop();
        };
        return window;
    }

    public async Task HandleAuthCallbackAsync(Uri callbackUri)
    {
        if (Windows.Count == 0)
        {
            _pendingAuthCallback = callbackUri;
            return;
        }

        try
        {
            if (!await _supabaseService.TryHandleAuthCallbackAsync(callbackUri)) return;
            await _accountService.InitializeAsync();
            NavigateToAuth();
        }
        catch (Exception exception)
        {
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var page = Current?.Windows.FirstOrDefault()?.Page;
                if (page is not null)
                    await page.DisplayAlertAsync("Email Confirmation", exception.Message, "OK");
            });
        }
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

    private async Task ProcessPendingAuthCallbackAsync()
    {
        if (_pendingAuthCallback is null || Windows.Count == 0) return;
        var callback = _pendingAuthCallback;
        _pendingAuthCallback = null;
        await HandleAuthCallbackAsync(callback);
    }
}
