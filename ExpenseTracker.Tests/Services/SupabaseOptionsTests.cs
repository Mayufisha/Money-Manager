using ExpenseTracker.Services;

namespace ExpenseTracker.Tests.Services;

public sealed class SupabaseOptionsTests
{
    [Fact]
    public void IsConfigured_RequiresCredentialFreeHttpsOriginAndPublishableKey()
    {
        Assert.True(new SupabaseOptions
        {
            ProjectUrl = "https://money-manager.supabase.co",
            PublishableKey = "sb_publishable_test"
        }.IsConfigured);

        Assert.False(new SupabaseOptions
        {
            ProjectUrl = "http://money-manager.supabase.co",
            PublishableKey = "sb_publishable_test"
        }.IsConfigured);
        Assert.False(new SupabaseOptions
        {
            ProjectUrl = "https://money-manager.supabase.co?redirect=elsewhere",
            PublishableKey = "sb_publishable_test"
        }.IsConfigured);
        Assert.False(new SupabaseOptions
        {
            ProjectUrl = "https://money-manager.supabase.co",
            PublishableKey = "service_role_test"
        }.IsConfigured);
    }

    [Fact]
    public void AuthCallbackUri_OnlyAcceptsTheMoneyManagerCallback()
    {
        Assert.True(SupabaseOptions.IsAuthCallbackUri(new Uri(SupabaseOptions.AuthCallbackUri)));
        Assert.False(SupabaseOptions.IsAuthCallbackUri(new Uri("https://localhost:3000/#access_token=test")));
        Assert.False(SupabaseOptions.IsAuthCallbackUri(new Uri("dev.samuelmolla.moneymanager://other/callback")));
    }
}
