using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Data.Cloud;

/// <summary>
/// Dynamically delegates ICloudApi calls to FirebaseCloudinaryCloudApi, HttpCloudApi, or SimulatedCloudApi
/// based on CloudOptions.EffectiveMode.
/// </summary>
public sealed class CloudApiRouter : ICloudApi
{
    private readonly CloudOptions _options;
    private readonly SimulatedCloudApi _simulated;
    private readonly HttpCloudApi _http;
    private readonly FirebaseCloudinaryCloudApi _firebase;

    public CloudApiRouter(
        CloudOptions options,
        SimulatedCloudApi simulated,
        HttpCloudApi http,
        FirebaseCloudinaryCloudApi firebase)
    {
        _options = options;
        _simulated = simulated;
        _http = http;
        _firebase = firebase;
    }

    private ICloudApi Active => _options.EffectiveMode switch
    {
        CloudBackendMode.CustomServer => _http,
        CloudBackendMode.Firebase => _firebase,
        _ => _simulated
    };

    public bool IsSimulated => _options.IsSimulated;

    public Task<AuthResult> RegisterAsync(string fullName, string email, string password, CancellationToken ct = default) =>
        Active.RegisterAsync(fullName, email, password, ct);

    public Task<AuthResult> LoginAsync(string email, string password, CancellationToken ct = default) =>
        Active.LoginAsync(email, password, ct);

    public Task<AuthResult> RefreshTokenAsync(string refreshToken, CancellationToken ct = default) =>
        Active.RefreshTokenAsync(refreshToken, ct);

    public Task<bool> VerifyEmailAsync(string email, string code, CancellationToken ct = default) =>
        Active.VerifyEmailAsync(email, code, ct);

    public Task<bool> ResendVerificationEmailAsync(CancellationToken ct = default) =>
        Active.ResendVerificationEmailAsync(ct);

    public Task<bool> ForgotPasswordAsync(string email, CancellationToken ct = default) =>
        Active.ForgotPasswordAsync(email, ct);

    public Task<bool> UpdateProfileAsync(string fullName, CancellationToken ct = default) =>
        Active.UpdateProfileAsync(fullName, ct);

    public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default) =>
        Active.ChangePasswordAsync(currentPassword, newPassword, ct);

    public Task<bool> DeleteAccountAsync(string password, CancellationToken ct = default) =>
        Active.DeleteAccountAsync(password, ct);

    public Task<IReadOnlyList<(Room Room, RoomMember Membership, string SigningSecret)>> GetRoomsAsync(CancellationToken ct = default) =>
        Active.GetRoomsAsync(ct);

    public Task<CloudRoomJoinResult> CreateRoomAsync(Room room, string signingSecret, CancellationToken ct = default) =>
        Active.CreateRoomAsync(room, signingSecret, ct);

    public Task<bool> UpdateRoomAsync(Room room, CancellationToken ct = default) =>
        Active.UpdateRoomAsync(room, ct);

    public Task<bool> DeleteRoomAsync(string roomId, string password, CancellationToken ct = default) =>
        Active.DeleteRoomAsync(roomId, password, ct);

    public Task<CloudRoomJoinResult> JoinRoomAsync(string roomKey, string password, string deviceInfo, CancellationToken ct = default) =>
        Active.JoinRoomAsync(roomKey, password, deviceInfo, ct);

    public Task<bool> RotateRoomCredentialsAsync(string roomId, string? newKey, string? newPasswordHash, string? newSalt, string? newSigningSecret, long? keyExpiresAt, CancellationToken ct = default) =>
        Active.RotateRoomCredentialsAsync(roomId, newKey, newPasswordHash, newSalt, newSigningSecret, keyExpiresAt, ct);

    public Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId, CancellationToken ct = default) =>
        Active.GetMembersAsync(roomId, ct);

    public Task<bool> UpdateMemberAsync(string roomId, string userId, RoomRole role, MemberStatus status, CancellationToken ct = default) =>
        Active.UpdateMemberAsync(roomId, userId, role, status, ct);

    public Task<bool> RemoveMemberAsync(string roomId, string userId, CancellationToken ct = default) =>
        Active.RemoveMemberAsync(roomId, userId, ct);

    public Task<SyncPushResult> PushOutboxAsync(string roomId, IReadOnlyList<SyncOutboxItem> items, CancellationToken ct = default) =>
        Active.PushOutboxAsync(roomId, items, ct);

    public Task<SyncPullResult> PullChangesAsync(string roomId, string? sinceCursor, CancellationToken ct = default) =>
        Active.PullChangesAsync(roomId, sinceCursor, ct);

    public Task<MediaUploadUrlResult> RequestUploadUrlAsync(string roomId, string fileName, string contentType, CancellationToken ct = default) =>
        Active.RequestUploadUrlAsync(roomId, fileName, contentType, ct);

    public Task<bool> UploadMediaAsync(string uploadUrl, Stream content, string contentType, CancellationToken ct = default) =>
        Active.UploadMediaAsync(uploadUrl, content, contentType, ct);

    public Task<string?> UploadProofAsync(string roomId, string fileName, Stream content, string contentType, CancellationToken ct = default) =>
        Active.UploadProofAsync(roomId, fileName, content, contentType, ct);

    public Task<BillingVerifyResult> VerifyPurchaseAsync(BillingVerifyRequest request, CancellationToken ct = default) =>
        Active.VerifyPurchaseAsync(request, ct);

    public Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync(CancellationToken ct = default) =>
        Active.GetEntitlementsAsync(ct);

    public Task<IReadOnlyList<Org>> GetOrgsAsync(CancellationToken ct = default) => Active.GetOrgsAsync(ct);
    public Task<Org?> CreateOrUpdateOrgAsync(Org org, CancellationToken ct = default) => Active.CreateOrUpdateOrgAsync(org, ct);
    public Task<IReadOnlyList<OrgMember>> GetOrgMembersAsync(string orgId, CancellationToken ct = default) => Active.GetOrgMembersAsync(orgId, ct);
    public Task<OrgMember?> RequestJoinOrgAsync(string orgId, CancellationToken ct = default) => Active.RequestJoinOrgAsync(orgId, ct);
    public Task<bool> UpdateOrgMemberRoleAsync(string orgId, string userId, OrgRole role, CancellationToken ct = default) => Active.UpdateOrgMemberRoleAsync(orgId, userId, role, ct);
    public Task<IdentityFormatPolicy?> GetIdentityPolicyAsync(string orgId, CancellationToken ct = default) => Active.GetIdentityPolicyAsync(orgId, ct);
    public Task<bool> SaveIdentityPolicyAsync(string orgId, IdentityFormatPolicy policy, CancellationToken ct = default) => Active.SaveIdentityPolicyAsync(orgId, policy, ct);
    public Task<(IReadOnlyList<Category> Categories, IReadOnlyList<CatalogItem> Items)> GetCatalogAsync(string orgId, CancellationToken ct = default) => Active.GetCatalogAsync(orgId, ct);
    public Task<bool> SaveCatalogAsync(string orgId, IReadOnlyList<Category> categories, IReadOnlyList<CatalogItem> items, CancellationToken ct = default) => Active.SaveCatalogAsync(orgId, categories, items, ct);
}

public sealed class RoomRealtimeRouter : IRoomRealtimeClient
{
    private readonly CloudOptions _options;
    private readonly SimulatedRealtimeBus _sim;
    private readonly SignalRRoomRealtimeClient _signalR;

    public event EventHandler<string>? RoomChanged;
    public event EventHandler<string>? MemberRevoked;
    public event EventHandler<string>? RoomDeleted;

    public RoomRealtimeRouter(CloudOptions options, SimulatedRealtimeBus sim, SignalRRoomRealtimeClient signalR)
    {
        _options = options;
        _sim = sim;
        _signalR = signalR;

        _sim.RoomChanged += (_, id) => { if (_options.EffectiveMode == CloudBackendMode.Simulated) RoomChanged?.Invoke(this, id); };
        _sim.MemberRevoked += (_, id) => { if (_options.EffectiveMode == CloudBackendMode.Simulated) MemberRevoked?.Invoke(this, id); };
        _sim.RoomDeleted += (_, id) => { if (_options.EffectiveMode == CloudBackendMode.Simulated) RoomDeleted?.Invoke(this, id); };

        _signalR.RoomChanged += (_, id) => { if (_options.EffectiveMode == CloudBackendMode.CustomServer) RoomChanged?.Invoke(this, id); };
        _signalR.MemberRevoked += (_, id) => { if (_options.EffectiveMode == CloudBackendMode.CustomServer) MemberRevoked?.Invoke(this, id); };
        _signalR.RoomDeleted += (_, id) => { if (_options.EffectiveMode == CloudBackendMode.CustomServer) RoomDeleted?.Invoke(this, id); };
    }

    public Task ConnectAsync(string? accessToken, IEnumerable<string> roomIds, CancellationToken ct = default) =>
        _options.EffectiveMode switch
        {
            CloudBackendMode.Simulated => _sim.ConnectAsync(accessToken, roomIds, ct),
            CloudBackendMode.CustomServer => _signalR.ConnectAsync(accessToken, roomIds, ct),
            _ => Task.CompletedTask
        };

    public async Task DisconnectAsync()
    {
        await _sim.DisconnectAsync();
        await _signalR.DisconnectAsync();
    }
}
