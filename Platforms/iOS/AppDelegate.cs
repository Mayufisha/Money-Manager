using Foundation;

namespace ExpenseTracker
{
    [Register("AppDelegate")]
    public class AppDelegate : MauiUIApplicationDelegate
    {
        protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

        public override bool OpenUrl(UIKit.UIApplication application, Foundation.NSUrl url, Foundation.NSDictionary options)
        {
            if (Uri.TryCreate(url.AbsoluteString, UriKind.Absolute, out var callback)
                && Microsoft.Maui.Controls.Application.Current is App app)
            {
                _ = app.HandleAuthCallbackAsync(callback);
                return true;
            }

            return false;
        }
    }
}
