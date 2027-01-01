using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace ExpenseTracker
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    [IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable }, DataScheme = "dev.samuelmolla.moneymanager", DataHost = "auth", DataPath = "/callback")]
    public class MainActivity : MauiAppCompatActivity
    {
        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            HandleAuthIntent(Intent);
        }

        protected override void OnNewIntent(Intent? intent)
        {
            base.OnNewIntent(intent);
            if (intent is not null) HandleAuthIntent(intent);
        }

        private static void HandleAuthIntent(Intent? intent)
        {
            if (intent?.Data is null
                || !Uri.TryCreate(intent.Data.ToString(), UriKind.Absolute, out var callback)
                || Microsoft.Maui.Controls.Application.Current is not App app) return;

            _ = app.HandleAuthCallbackAsync(callback);
        }
    }
}
