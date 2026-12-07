using System.Collections.Concurrent;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.Web.Services;

public sealed class WebSecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _map = new(StringComparer.Ordinal);
    public Task SetAsync(string key, string value) { _map[key] = value; return Task.CompletedTask; }
    public Task<string?> GetAsync(string key) => Task.FromResult(_map.TryGetValue(key, out var v) ? v : null);
    public Task RemoveAsync(string key) { _map.TryRemove(key, out _); return Task.CompletedTask; }
}

public sealed class WebSessionService : ISessionService
{
    private readonly ISecretStore _secrets;

    public UserSessionState Current { get; private set; } = new(
        ConnectivityState.Online,
        string.Empty,
        "Officer",
        string.Empty,
        false,
        null,
        false);

    public event EventHandler<UserSessionState>? SessionChanged;

    public WebSessionService(ISecretStore secrets)
    {
        _secrets = secrets;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task SetCloudSessionAsync(AuthResult auth, string? activeRoomId = null)
    {
        if (!string.IsNullOrWhiteSpace(auth.AccessToken))
        {
            await _secrets.SetAsync("web_access_token", auth.AccessToken);
        }
        if (!string.IsNullOrWhiteSpace(auth.RefreshToken))
        {
            await _secrets.SetAsync("web_refresh_token", auth.RefreshToken);
        }

        Current = new UserSessionState(
            ConnectivityState.Online,
            auth.UserId ?? Guid.NewGuid().ToString("D"),
            string.IsNullOrWhiteSpace(auth.DisplayName) ? "Officer" : auth.DisplayName,
            auth.Email ?? string.Empty,
            auth.EmailVerified,
            activeRoomId ?? Current.ActiveRoomId,
            true,
            Current.ActiveOrgId,
            Current.OrgRole);
        SessionChanged?.Invoke(this, Current);
    }

    public Task UpdateDisplayNameAsync(string newName)
    {
        Current = Current with { DisplayName = string.IsNullOrWhiteSpace(newName) ? Current.DisplayName : newName.Trim() };
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public Task SetActiveRoomIdAsync(string? roomId)
    {
        Current = Current with { ActiveRoomId = roomId };
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public void SetConnectivity(ConnectivityState connectivity)
    {
        if (Current.Connectivity == connectivity) return;
        Current = Current with { Connectivity = connectivity };
        SessionChanged?.Invoke(this, Current);
    }

    public void SetActiveOrg(string? orgId, OrgRole? role)
    {
        Current = Current with { ActiveOrgId = orgId, OrgRole = role };
        SessionChanged?.Invoke(this, Current);
    }

    public Task<string?> GetAccessTokenAsync() => _secrets.GetAsync("web_access_token");
    public Task<string?> GetRefreshTokenAsync() => _secrets.GetAsync("web_refresh_token");

    public async Task SignOutAsync()
    {
        await _secrets.RemoveAsync("web_access_token");
        await _secrets.RemoveAsync("web_refresh_token");
        Current = new UserSessionState(ConnectivityState.Online, string.Empty, "Officer", string.Empty, false, null, false);
        SessionChanged?.Invoke(this, Current);
    }
}

public sealed class WebSyncCursorStore : ISyncCursorStore
{
    private readonly ConcurrentDictionary<string, string> _cursors = new(StringComparer.Ordinal);
    public string? GetCursor(string roomId) => _cursors.TryGetValue(roomId, out var c) ? c : null;
    public void SetCursor(string roomId, string cursor) => _cursors[roomId] = cursor;
}

public sealed class WebDeviceInfoService : IDeviceInfoService
{
    public string GetDeviceSummary() => "Blazor Web Browser";
}

public sealed class WebQrScanner : IQrScanner
{
    public Task<string?> DecodeFromImageBytesAsync(byte[] imageBytes, CancellationToken ct = default)
    {
        // Browser decodes QR frames via JS getUserMedia + canvas/jsQR and posts payload string to LedgerWorkspaceService.
        return Task.FromResult<string?>(null);
    }
}
