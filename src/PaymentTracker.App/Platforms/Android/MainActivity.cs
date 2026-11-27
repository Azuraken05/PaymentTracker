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
        CrossFingerprint.SetCurrentActivityResolver(() => this);
#if ANDROID
        CrossMauiMTAdmob.Current.Init(this, "ca-app-pub-3940256099942544~3347511713");
#endif
    }

    public void ApplySystemBarColors(string heroSurfaceHex, bool lightIcons)
    {
        if (Window is null)
        {
            return;
        }
        try
        {
            var color = Android.Graphics.Color.ParseColor(heroSurfaceHex);
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
#pragma warning disable CA1422
                Window.SetStatusBarColor(color);
                Window.SetNavigationBarColor(color);
#pragma warning restore CA1422
            }
            if (Window.DecorView is not null)
            {
                var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
                if (controller is not null)
                {
                    controller.AppearanceLightStatusBars = !lightIcons;
                    controller.AppearanceLightNavigationBars = !lightIcons;
                }
            }
        }
        catch
        {
            // Ignore malformed color during early startup
        }
    }
}
