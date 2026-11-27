using System.Collections.Concurrent;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.App.Services;

public sealed class MauiSecretStore : ISecretStore
{
    private const string FallbackPrefix = "sec_fallback_";
    private readonly ConcurrentDictionary<string, string?> _cache = new(StringComparer.Ordinal);

    public async Task SetAsync(string key, string value)
    {
        _cache[key] = value;
        try
        {
            await SecureStorage.Default.SetAsync(key, value);
        }
        catch
        {
            // Fallback on unpackaged Windows / simulators where SecureStorage keyring may be unavailable
            Preferences.Default.Set(FallbackPrefix + key, value);
        }
    }

    public async Task<string?> GetAsync(string key)
    {
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var val = await SecureStorage.Default.GetAsync(key);
            if (!string.IsNullOrEmpty(val))
            {
                _cache[key] = val;
                return val;
            }
        }
        catch
        {
            // Ignore and check Preferences fallback
        }
        var fallback = Preferences.Default.Get(FallbackPrefix + key, string.Empty);
        var resolved = string.IsNullOrEmpty(fallback) ? null : fallback;
        if (resolved is not null)
        {
            _cache[key] = resolved;
        }
        return resolved;
    }

    public Task RemoveAsync(string key)
    {
        _cache.TryRemove(key, out _);
        try
        {
            SecureStorage.Default.Remove(key);
        }
        catch
        {
            // Ignore
        }
        Preferences.Default.Remove(FallbackPrefix + key);
        return Task.CompletedTask;
    }
}

public sealed class MauiSessionService : ISessionService
{
    private const string KeyMode = "session_account_mode";
    private const string KeyUserId = "session_user_id";
    private const string KeyDisplayName = "session_display_name";
    private const string KeyEmail = "session_email";
    private const string KeyVerified = "session_email_verified";
    private const string KeyActiveRoomId = "session_active_room_id";
    private const string KeyHasAccessToken = "session_has_access_token";
    private const string KeyAccessToken = "session_access_token";
    private const string KeyRefreshToken = "session_refresh_token";

    private readonly ISecretStore _secrets;

    public UserSessionState Current { get; private set; } = new(
        AccountMode.Guest,
        "guest-local",
        "Treasurer",
        string.Empty,
        false,
        null,
        false);

    public event EventHandler<UserSessionState>? SessionChanged;

    public MauiSessionService(ISecretStore secrets)
    {
        _secrets = secrets;
    }

    public async Task InitializeAsync()
    {
        var hasSaved = Preferences.Default.ContainsKey(KeyMode);
        if (!hasSaved)
        {
            Current = new UserSessionState(AccountMode.Guest, string.Empty, "Treasurer", string.Empty, false, null, false);
            return;
        }

        var mode = (AccountMode)Preferences.Default.Get(KeyMode, (int)AccountMode.Guest);
        var uid = Preferences.Default.Get(KeyUserId, "guest-local");
        var name = Preferences.Default.Get(KeyDisplayName, "Treasurer");
        var email = Preferences.Default.Get(KeyEmail, string.Empty);
        var verified = Preferences.Default.Get(KeyVerified, false);
        var activeRoom = Preferences.Default.Get<string?>(KeyActiveRoomId, null);

        var isAuth = mode == AccountMode.Guest ||
                     (Preferences.Default.ContainsKey(KeyHasAccessToken)
                         ? Preferences.Default.Get(KeyHasAccessToken, false)
                         : !string.IsNullOrWhiteSpace(await _secrets.GetAsync(KeyAccessToken)));
        Current = new UserSessionState(mode, uid, name, email, verified, activeRoom, isAuth);
        SessionChanged?.Invoke(this, Current);
    }

    public Task StartGuestAsync()
    {
        var uid = Preferences.Default.Get(KeyUserId, string.Empty);
        if (string.IsNullOrWhiteSpace(uid) || !uid.StartsWith("guest-", StringComparison.Ordinal))
        {
            uid = "guest-" + Guid.NewGuid().ToString("N")[..8];
        }

        Preferences.Default.Set(KeyMode, (int)AccountMode.Guest);
        Preferences.Default.Set(KeyUserId, uid);
        Preferences.Default.Set(KeyDisplayName, "Local Owner");
        Preferences.Default.Set(KeyEmail, string.Empty);
        Preferences.Default.Set(KeyVerified, false);

        var activeRoom = Preferences.Default.Get<string?>(KeyActiveRoomId, null);
        Current = new UserSessionState(AccountMode.Guest, uid, "Local Owner", string.Empty, false, activeRoom, true);
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public async Task SetCloudSessionAsync(AuthResult auth, string? activeRoomId = null)
    {
        var uid = auth.UserId ?? Guid.NewGuid().ToString("D");
        var name = string.IsNullOrWhiteSpace(auth.DisplayName) ? "Officer" : auth.DisplayName;
        var email = auth.Email ?? string.Empty;

        Preferences.Default.Set(KeyMode, (int)AccountMode.Cloud);
        Preferences.Default.Set(KeyUserId, uid);
        Preferences.Default.Set(KeyDisplayName, name);
        Preferences.Default.Set(KeyEmail, email);
        Preferences.Default.Set(KeyVerified, auth.EmailVerified);
        if (activeRoomId is not null)
        {
            Preferences.Default.Set(KeyActiveRoomId, activeRoomId);
        }

        if (!string.IsNullOrWhiteSpace(auth.AccessToken))
        {
            Preferences.Default.Set(KeyHasAccessToken, true);
            await _secrets.SetAsync(KeyAccessToken, auth.AccessToken);
        }
        if (!string.IsNullOrWhiteSpace(auth.RefreshToken))
        {
            await _secrets.SetAsync(KeyRefreshToken, auth.RefreshToken);
        }

        Current = new UserSessionState(
            AccountMode.Cloud,
            uid,
            name,
            email,
            auth.EmailVerified,
            activeRoomId ?? Current.ActiveRoomId,
            true);
        SessionChanged?.Invoke(this, Current);
    }

    public Task UpdateDisplayNameAsync(string newName)
    {
        var clean = string.IsNullOrWhiteSpace(newName) ? Current.DisplayName : newName.Trim();
        Preferences.Default.Set(KeyDisplayName, clean);
        Current = Current with { DisplayName = clean };
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public Task SetActiveRoomIdAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            Preferences.Default.Remove(KeyActiveRoomId);
            Current = Current with { ActiveRoomId = null };
        }
        else
        {
            Preferences.Default.Set(KeyActiveRoomId, roomId);
            Current = Current with { ActiveRoomId = roomId };
        }
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public Task<string?> GetAccessTokenAsync() => _secrets.GetAsync(KeyAccessToken);
    public Task<string?> GetRefreshTokenAsync() => _secrets.GetAsync(KeyRefreshToken);

    public async Task SignOutAsync()
    {
        await _secrets.RemoveAsync(KeyAccessToken);
        await _secrets.RemoveAsync(KeyRefreshToken);
        Preferences.Default.Remove(KeyMode);
        Preferences.Default.Remove(KeyUserId);
        Preferences.Default.Remove(KeyDisplayName);
        Preferences.Default.Remove(KeyEmail);
        Preferences.Default.Remove(KeyVerified);
        Preferences.Default.Remove(KeyActiveRoomId);
        Preferences.Default.Remove(KeyHasAccessToken);

        Current = new UserSessionState(AccountMode.Guest, string.Empty, "Treasurer", string.Empty, false, null, false);
        SessionChanged?.Invoke(this, Current);
    }
}

public sealed class MauiSyncCursorStore : ISyncCursorStore
{
    public string? GetCursor(string roomId)
    {
        var val = Preferences.Default.Get($"sync_cursor_{roomId}", string.Empty);
        return string.IsNullOrEmpty(val) ? null : val;
    }

    public void SetCursor(string roomId, string cursor) =>
        Preferences.Default.Set($"sync_cursor_{roomId}", cursor);
}

public sealed class MauiDeviceInfoService : IDeviceInfoService
{
    public string GetDeviceSummary() =>
        $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim();
}
