using PaymentTracker.Core.Services;
#if ANDROID || IOS
using Plugin.MauiMtAdmob.Controls;
#endif

namespace PaymentTracker.App.Controls;

/// <summary>
/// Adaptive AdMob banner placed ONLY on HomePage.
/// Hidden automatically for Pro / Remove Ads users and no-op on Windows / MacCatalyst.
/// </summary>
public sealed class AdBannerView : ContentView
{
    public static readonly BindableProperty ShowAdsProperty =
        BindableProperty.Create(nameof(ShowAds), typeof(bool), typeof(AdBannerView), false, propertyChanged: OnShowAdsChanged);

    public static readonly BindableProperty AdUnitIdProperty =
        BindableProperty.Create(nameof(AdUnitId), typeof(string), typeof(AdBannerView), string.Empty);

    public bool ShowAds
    {
        get => (bool)GetValue(ShowAdsProperty);
        set => SetValue(ShowAdsProperty, value);
    }

    public string AdUnitId
    {
        get => (string)GetValue(AdUnitIdProperty);
        set => SetValue(AdUnitIdProperty, value);
    }

    public AdBannerView()
    {
        IsVisible = false;
        HeightRequest = 0;
    }

    private static void OnShowAdsChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is AdBannerView view)
        {
            view.UpdateAdContent((bool)newValue);
        }
    }

    private void UpdateAdContent(bool show)
    {
#if ANDROID || IOS
        if (!show || string.IsNullOrWhiteSpace(AdUnitId))
        {
            Content = null;
            IsVisible = false;
            HeightRequest = 0;
            return;
        }

        try
        {
            if (Content is null)
            {
                var ad = new MTAdView
                {
                    AdsId = AdUnitId,
                    IsVisible = true,
                    HorizontalOptions = LayoutOptions.Fill
                };
                Content = ad;
            }
            IsVisible = true;
            HeightRequest = 60;
        }
        catch
        {
            Content = null;
            IsVisible = false;
            HeightRequest = 0;
        }
#else
        Content = null;
        IsVisible = false;
        HeightRequest = 0;
#endif
    }
}
