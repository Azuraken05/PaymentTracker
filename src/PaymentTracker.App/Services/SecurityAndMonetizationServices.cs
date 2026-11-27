using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using Plugin.Fingerprint;
using Plugin.Fingerprint.Abstractions;
using Plugin.InAppBilling;

namespace PaymentTracker.App.Services;

public sealed class AppLockService : IAppLockService
{
    private const string KeyEnabled = "app_lock_enabled";
    private long _backgroundedAtTicks;

    public bool IsEnabled
    {
        get => Preferences.Default.Get(KeyEnabled, false);
        set => Preferences.Default.Set(KeyEnabled, value);
    }

    public bool IsLocked { get; private set; }

    public AppLockService()
    {
        IsLocked = IsEnabled;
    }

    public void OnAppSleep()
    {
        _backgroundedAtTicks = DateTime.UtcNow.Ticks;
    }

    public bool ShouldRequireUnlockOnResume()
    {
        if (!IsEnabled) return false;
        if (IsLocked) return true;
        if (_backgroundedAtTicks <= 0) return false;

        var elapsed = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - _backgroundedAtTicks);
        if (elapsed.TotalSeconds >= 60)
        {
            IsLocked = true;
            return true;
        }
        return false;
    }

    public async Task<bool> AuthenticateAsync(string reason = "Unlock QR Payment Tracker")
    {
        if (!IsEnabled)
        {
            IsLocked = false;
            return true;
        }

        try
        {
            var available = await CrossFingerprint.Current.IsAvailableAsync(allowAlternativeAuthentication: true);
            if (!available)
            {
                // Device has no biometric or PIN configured
                IsLocked = false;
                return true;
            }

            var request = new AuthenticationRequestConfiguration("App Lock", reason)
            {
                AllowAlternativeAuthentication = true,
                CancelTitle = "Cancel",
                FallbackTitle = "Use Device PIN"
            };
            var res = await CrossFingerprint.Current.AuthenticateAsync(request);
            if (res.Authenticated)
            {
                IsLocked = false;
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    public void MarkUnlocked() => IsLocked = false;
}

public sealed class StoreBillingService : IBillingService
{
    private readonly ICloudApi _cloudApi;
    private readonly ILocalWorkspaceStore _store;

    public bool IsFakeBilling => false;

    public StoreBillingService(ICloudApi cloudApi, ILocalWorkspaceStore store)
    {
        _cloudApi = cloudApi;
        _store = store;
    }

    public async Task<BillingVerifyResult> PurchaseAsync(string productId, string? roomId = null, CancellationToken ct = default)
    {
        var billing = CrossInAppBilling.Current;
        try
        {
            if (!await billing.ConnectAsync())
            {
                return new BillingVerifyResult(false, null, "Unable to connect to the app store billing service.");
            }

            var itemType = productId == MonetizationOptions.ProductProMonthly
                ? ItemType.Subscription
                : ItemType.InAppPurchase;

            var purchase = await billing.PurchaseAsync(productId, itemType);
            if (purchase is null)
            {
                return new BillingVerifyResult(false, null, "Purchase was cancelled.");
            }

            var verifyReq = new BillingVerifyRequest(
                productId,
                DeviceInfo.Current.Platform.ToString(),
                purchase.PurchaseToken,
                roomId);

            var verified = await _cloudApi.VerifyPurchaseAsync(verifyReq, ct);
            if (verified.Success && verified.Entitlement is not null)
            {
                await _store.UpsertEntitlementAsync(verified.Entitlement);
                await billing.FinalizePurchaseAsync([purchase.TransactionIdentifier]);
            }
            return verified;
        }
        catch (Exception ex)
        {
            return new BillingVerifyResult(false, null, ex.Message);
        }
        finally
        {
            await billing.DisconnectAsync();
        }
    }

    public async Task<IReadOnlyList<Entitlement>> RestorePurchasesAsync(CancellationToken ct = default)
    {
        var entitlements = await _cloudApi.GetEntitlementsAsync(ct);
        await _store.ReplaceEntitlementsAsync(entitlements);
        return entitlements;
    }
}

#if DEBUG
public sealed class FakeBillingService : IBillingService
{
    private readonly ICloudApi _cloudApi;
    private readonly ILocalWorkspaceStore _store;

    public bool IsFakeBilling => true;

    public FakeBillingService(ICloudApi cloudApi, ILocalWorkspaceStore store)
    {
        _cloudApi = cloudApi;
        _store = store;
    }

    public async Task<BillingVerifyResult> PurchaseAsync(string productId, string? roomId = null, CancellationToken ct = default)
    {
        var token = $"debug-test-token-{Guid.NewGuid():N}";
        var result = await _cloudApi.VerifyPurchaseAsync(
            new BillingVerifyRequest(productId, "DebugTest", token, roomId), ct);

        if (result.Success && result.Entitlement is not null)
        {
            await _store.UpsertEntitlementAsync(result.Entitlement);
        }
        return result;
    }

    public async Task<IReadOnlyList<Entitlement>> RestorePurchasesAsync(CancellationToken ct = default)
    {
        var entitlements = await _cloudApi.GetEntitlementsAsync(ct);
        await _store.ReplaceEntitlementsAsync(entitlements);
        return entitlements;
    }
}
#endif

public sealed class MauiAdService : IAdService
{
    private readonly IFeatureGate _featureGate;

    public MauiAdService(IFeatureGate featureGate)
    {
        _featureGate = featureGate;
    }

    public bool ShouldShowBanner(IReadOnlyList<Entitlement> entitlements, Room? activeRoom)
    {
#if ANDROID || IOS
        return _featureGate.ShouldShowAds(entitlements, activeRoom);
#else
        return false;
#endif
    }

    public string BannerUnitId
    {
        get
        {
#if ANDROID
            return "ca-app-pub-3940256099942544/9214589741"; // Google AdMob Android Adaptive Banner Test ID
#elif IOS
            return "ca-app-pub-3940256099942544/2435281174"; // Google AdMob iOS Adaptive Banner Test ID
#else
            return string.Empty;
#endif
        }
    }
}
