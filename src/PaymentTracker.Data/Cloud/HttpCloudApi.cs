using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Data.Cloud;

/// <summary>
/// Typed HTTP client targeting the Phase 2 REST API contract documented in docs/API_CONTRACT.md.
/// </summary>
public sealed class HttpCloudApi : ICloudApi
{
    private readonly HttpClient _http;
    private readonly ISessionService _session;
    private readonly CloudOptions _options;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public bool IsSimulated => false;

    public HttpCloudApi(HttpClient http, ISessionService session, CloudOptions options)
    {
        _http = http;
        _session = session;
        _options = options;
    }

    private Uri BuildUri(string relativePath)
    {
        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl)
            ? (_http.BaseAddress?.ToString() ?? "http://localhost:5180/")
            : _options.BaseUrl.TrimEnd('/') + "/";
        return new Uri(new Uri(baseUrl), relativePath.TrimStart('/'));
    }

    public async Task<AuthResult> RegisterAsync(string fullName, string email, string password, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUri("auth/register"), new { fullName, email, password }, ct);
        return (await resp.Content.ReadFromJsonAsync<AuthResult>(ct))
               ?? new AuthResult(false, null, null, null, false, null, null, "Invalid server response.");
    }

    public async Task<AuthResult> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUri("auth/login"), new { email, password }, ct);
        return (await resp.Content.ReadFromJsonAsync<AuthResult>(ct))
               ?? new AuthResult(false, null, null, null, false, null, null, "Invalid server response.");
    }

    public async Task<AuthResult> RefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUri("auth/refresh"), new { refreshToken }, ct);
        return (await resp.Content.ReadFromJsonAsync<AuthResult>(ct))
               ?? new AuthResult(false, null, null, null, false, null, null, "Token refresh failed.");
    }

    public async Task<bool> VerifyEmailAsync(string email, string code, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUri("auth/verify-email"), new { email, code }, ct);
        return resp.IsSuccessStatusCode;
    }

    public Task<bool> ResendVerificationEmailAsync(CancellationToken ct = default) =>
        Task.FromResult(true);

    public async Task<bool> ForgotPasswordAsync(string email, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUri("auth/forgot-password"), new { email }, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateProfileAsync(string fullName, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Patch, "auth/profile")
            {
                Content = JsonContent.Create(new { fullName })
            }, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, "auth/change-password")
            {
                Content = JsonContent.Create(new { currentPassword, newPassword })
            }, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteAccountAsync(string password, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Delete, "auth/account")
            {
                Content = JsonContent.Create(new { password })
            }, ct);
        return resp.IsSuccessStatusCode;
    }

    private sealed record RemoteRoomEnvelope(Room Room, RoomMember Membership, string SigningSecret);

    public async Task<IReadOnlyList<(Room Room, RoomMember Membership, string SigningSecret)>> GetRoomsAsync(CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() => new HttpRequestMessage(HttpMethod.Get, "rooms"), ct);
        if (!resp.IsSuccessStatusCode) return Array.Empty<(Room, RoomMember, string)>();
        var list = await resp.Content.ReadFromJsonAsync<List<RemoteRoomEnvelope>>(ct) ?? [];
        return list.Select(x => (x.Room, x.Membership, x.SigningSecret)).ToList();
    }

    public async Task<CloudRoomJoinResult> CreateRoomAsync(Room room, string signingSecret, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, "rooms")
            {
                Content = JsonContent.Create(new { room, signingSecret })
            }, ct);
        return (await resp.Content.ReadFromJsonAsync<CloudRoomJoinResult>(ct))
               ?? new CloudRoomJoinResult(false, null, null, null, "Failed to create room.");
    }

    public async Task<bool> UpdateRoomAsync(Room room, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Patch, $"rooms/{room.Id}")
            {
                Content = JsonContent.Create(room)
            }, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteRoomAsync(string roomId, string password, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Delete, $"rooms/{roomId}")
            {
                Content = JsonContent.Create(new { password })
            }, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<CloudRoomJoinResult> JoinRoomAsync(string roomKey, string password, string deviceInfo, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, "rooms/join")
            {
                Content = JsonContent.Create(new { roomKey, password, deviceInfo })
            }, ct);
        return (await resp.Content.ReadFromJsonAsync<CloudRoomJoinResult>(ct))
               ?? new CloudRoomJoinResult(false, null, null, null, "Failed to join room.");
    }

    public async Task<bool> RotateRoomCredentialsAsync(
        string roomId,
        string? newKey,
        string? newPasswordHash,
        string? newSalt,
        string? newSigningSecret,
        long? keyExpiresAt,
        CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, $"rooms/{roomId}/rotate")
            {
                Content = JsonContent.Create(new { newKey, newPasswordHash, newSalt, newSigningSecret, keyExpiresAt })
            }, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() => new HttpRequestMessage(HttpMethod.Get, $"rooms/{roomId}/members"), ct);
        if (!resp.IsSuccessStatusCode) return Array.Empty<RoomMember>();
        return (await resp.Content.ReadFromJsonAsync<List<RoomMember>>(ct)) ?? [];
    }

    public async Task<bool> UpdateMemberAsync(string roomId, string userId, RoomRole role, MemberStatus status, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Patch, $"rooms/{roomId}/members/{userId}")
            {
                Content = JsonContent.Create(new { role, status })
            }, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> RemoveMemberAsync(string roomId, string userId, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Delete, $"rooms/{roomId}/members/{userId}"), ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<SyncPushResult> PushOutboxAsync(string roomId, IReadOnlyList<SyncOutboxItem> items, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, $"rooms/{roomId}/sync/push")
            {
                Content = JsonContent.Create(new { items })
            }, ct);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<SyncPushResult>(ct))!;
    }

    public async Task<SyncPullResult> PullChangesAsync(string roomId, string? sinceCursor, CancellationToken ct = default)
    {
        var cursor = Uri.EscapeDataString(sinceCursor ?? string.Empty);
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, $"rooms/{roomId}/sync/pull?since={cursor}"), ct);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<SyncPullResult>(ct))!;
    }

    public async Task<MediaUploadUrlResult> RequestUploadUrlAsync(string roomId, string fileName, string contentType, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, "media/upload-url")
            {
                Content = JsonContent.Create(new { roomId, fileName, contentType })
            }, ct);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<MediaUploadUrlResult>(ct))!;
    }

    public async Task<bool> UploadMediaAsync(string uploadUrl, Stream content, string contentType, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, uploadUrl)
        {
            Content = new StreamContent(content)
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var resp = await _http.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<string?> UploadProofAsync(string roomId, string fileName, Stream content, string contentType, CancellationToken ct = default)
    {
        var upload = await RequestUploadUrlAsync(roomId, fileName, contentType, ct);
        return await UploadMediaAsync(upload.UploadUrl, content, contentType, ct)
            ? upload.PublicUrl
            : null;
    }

    public async Task<BillingVerifyResult> VerifyPurchaseAsync(BillingVerifyRequest request, CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, "billing/verify")
            {
                Content = JsonContent.Create(request)
            }, ct);
        return (await resp.Content.ReadFromJsonAsync<BillingVerifyResult>(ct))
               ?? new BillingVerifyResult(false, null, "Billing verification failed.");
    }

    public async Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync(CancellationToken ct = default)
    {
        var resp = await SendAuthorizedAsync(() => new HttpRequestMessage(HttpMethod.Get, "me/entitlements"), ct);
        if (!resp.IsSuccessStatusCode) return Array.Empty<Entitlement>();
        return (await resp.Content.ReadFromJsonAsync<List<Entitlement>>(ct)) ?? [];
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(Func<HttpRequestMessage> buildRequest, CancellationToken ct)
    {
        var token = await _session.GetAccessTokenAsync();
        using var req = buildRequest();
        if (req.RequestUri is not null && !req.RequestUri.IsAbsoluteUri)
        {
            req.RequestUri = BuildUri(req.RequestUri.ToString());
        }
        if (!string.IsNullOrWhiteSpace(token))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var response = await _http.SendAsync(req, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        var refresh = await _session.GetRefreshTokenAsync();
        if (string.IsNullOrWhiteSpace(refresh))
        {
            return response;
        }

        await _refreshLock.WaitAsync(ct);
        try
        {
            var refreshed = await RefreshTokenAsync(refresh, ct);
            if (!refreshed.Success || string.IsNullOrWhiteSpace(refreshed.AccessToken))
            {
                return response;
            }
            await _session.SetCloudSessionAsync(refreshed, _session.Current.ActiveRoomId);
        }
        finally
        {
            _refreshLock.Release();
        }

        response.Dispose();
        var newToken = await _session.GetAccessTokenAsync();
        using var retryReq = buildRequest();
        if (retryReq.RequestUri is not null && !retryReq.RequestUri.IsAbsoluteUri)
        {
            retryReq.RequestUri = BuildUri(retryReq.RequestUri.ToString());
        }
        if (!string.IsNullOrWhiteSpace(newToken))
        {
            retryReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", newToken);
        }
        return await _http.SendAsync(retryReq, ct);
    }
}

public sealed class SignalRRoomRealtimeClient : IRoomRealtimeClient
{
    private readonly CloudOptions _options;
    private HubConnection? _hub;

    public event EventHandler<string>? RoomChanged;
    public event EventHandler<string>? MemberRevoked;
    public event EventHandler<string>? RoomDeleted;

    public SignalRRoomRealtimeClient(CloudOptions options)
    {
        _options = options;
    }

    public async Task ConnectAsync(string? accessToken, IEnumerable<string> roomIds, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return;
        }

        await DisconnectAsync();

        var hubUrl = new Uri(new Uri(_options.BaseUrl.TrimEnd('/') + "/"), "hubs/rooms");
        _hub = new HubConnectionBuilder()
            .WithUrl(hubUrl, opts =>
            {
                if (!string.IsNullOrWhiteSpace(accessToken))
                {
                    opts.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                }
            })
            .WithAutomaticReconnect()
            .Build();

        _hub.On<string>("RoomChanged", id => RoomChanged?.Invoke(this, id));
        _hub.On<string>("MemberRevoked", id => MemberRevoked?.Invoke(this, id));
        _hub.On<string>("RoomDeleted", id => RoomDeleted?.Invoke(this, id));

        await _hub.StartAsync(ct);
        foreach (var roomId in roomIds)
        {
            await _hub.InvokeAsync("SubscribeRoom", roomId, ct);
        }
    }

    public async Task DisconnectAsync()
    {
        if (_hub is not null)
        {
            await _hub.DisposeAsync();
            _hub = null;
        }
    }
}
