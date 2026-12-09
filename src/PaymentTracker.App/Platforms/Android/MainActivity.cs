using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using Plugin.Fingerprint;
#if ANDROID
using Plugin.MauiMtAdmob;
#endif

namespace PaymentTracker.App;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        try
        {
            CrossFingerprint.SetCurrentActivityResolver(() => this);
        }
        catch
        {
            // Keep app startup resilient if biometric resolver registration fails
        }
#if ANDROID
        try
        {
            CrossMauiMTAdmob.Current.Init(this, "ca-app-pub-3940256099942544~3347511713");
        }
        catch
        {
            // Keep app startup resilient when Play Services / AdMob is unavailable
        }
#endif
    }

    public void ApplySystemBarColors(string statusHex, string navHex, bool isDarkTheme)
    {
        if (Window is null)
        {
            return;
        }
        try
        {
            var statusColor = Android.Graphics.Color.ParseColor(statusHex);
            var navColor = Android.Graphics.Color.ParseColor(navHex);
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
#pragma warning disable CA1422
                Window.SetStatusBarColor(statusColor);
                Window.SetNavigationBarColor(navColor);
#pragma warning restore CA1422
            }
            if (Window.DecorView is not null)
            {
                var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
                if (controller is not null)
                {
                    controller.AppearanceLightStatusBars = !isDarkTheme;
                    controller.AppearanceLightNavigationBars = !isDarkTheme;
                }
            }
        }
        catch
        {
            // Ignore malformed color during early startup
        }
    }
}
