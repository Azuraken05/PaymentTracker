using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed record UserSessionState(
    ConnectivityState Connectivity,
    string UserId,
    string DisplayName,
    string Email,
    bool EmailVerified,
    string? ActiveRoomId,
    bool IsAuthenticated,
    string? ActiveOrgId = null,
    OrgRole? OrgRole = null,
    bool IsPlatformAdmin = false,
    bool IsCoAdmin = false,
    string? ActingOrgId = null);

public sealed record AuthResult(
    bool Success,
    string? UserId,
    string? DisplayName,
    string? Email,
    bool EmailVerified,
    string? AccessToken,
    string? RefreshToken,
    string? ErrorMessage = null);

public sealed record CloudRoomJoinResult(
    bool Success,
    Room? Room,
    RoomMember? Membership,
    string? SigningSecret,
    string? ErrorMessage = null);

public sealed record SyncPushResult(
    int AcceptedCount,
    int ConflictCount,
    string? NewCursor,
    IReadOnlyList<string> RejectedOutboxIds);

public sealed record SyncPullResult(
    string Cursor,
    IReadOnlyList<Room> Rooms,
    IReadOnlyList<RoomMember> Members,
    IReadOnlyList<Section> Sections,
    IReadOnlyList<Payment> Payments,
    IReadOnlyList<Expense> Expenses,
    IReadOnlyList<RosterStudent> RosterStudents,
    IReadOnlyList<CashTurnover> Turnovers,
    IReadOnlyList<AuditLog> AuditLogs,
    IReadOnlyList<string> RevokedRoomIds,
    IReadOnlyList<Disbursement>? Disbursements = null,
    IReadOnlyList<ChangeLogEntry>? ChangeLogs = null);

public sealed record MediaUploadUrlResult(
    string UploadUrl,
    string PublicUrl,
    string? HeadersJson = null);

public sealed record BillingVerifyRequest(
    string ProductId,
    string Platform,
    string PurchaseToken,
    string? RoomId);

public sealed record BillingVerifyResult(
    bool Success,
    Entitlement? Entitlement,
    string? ErrorMessage = null);

public enum CloudBackendMode
{
    Simulated = 0,
    CustomServer = 1,
    Firebase = 2
}

public sealed class CloudOptions
{
    public CloudBackendMode PreferredMode { get; set; } = CloudBackendMode.Simulated;
    public string BaseUrl { get; set; } = string.Empty;
    public string FirebaseApiKey { get; set; } = string.Empty;
    public string FirebaseProjectId { get; set; } = string.Empty;
    public string FirebaseAuthDomain { get; set; } = string.Empty;
    public string CloudinaryCloudName { get; set; } = string.Empty;
    public string CloudinaryUploadPreset { get; set; } = string.Empty;
    public string CloudinaryFolder { get; set; } = "payment_tracker/proofs";

    public CloudBackendMode EffectiveMode
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(BaseUrl))
            {
                return CloudBackendMode.CustomServer;
            }
            if (PreferredMode == CloudBackendMode.Firebase && !string.IsNullOrWhiteSpace(FirebaseApiKey))
            {
                return CloudBackendMode.Firebase;
            }
            return CloudBackendMode.Simulated;
        }
    }

    public bool IsSimulated => EffectiveMode == CloudBackendMode.Simulated;
    public bool IsFirebase => EffectiveMode == CloudBackendMode.Firebase;
}

public interface ISecretStore
{
    Task SetAsync(string key, string value);
    Task<string?> GetAsync(string key);
    Task RemoveAsync(string key);
}

public interface ISessionService
{
    UserSessionState Current { get; }
    event EventHandler<UserSessionState>? SessionChanged;

    Task InitializeAsync();
    Task SetCloudSessionAsync(AuthResult auth, string? activeRoomId = null);
    Task UpdateDisplayNameAsync(string newName);
    Task SetActiveRoomIdAsync(string? roomId);
    void SetConnectivity(ConnectivityState connectivity);
    void SetActiveOrg(string? orgId, OrgRole? role);
    Task<string?> GetAccessTokenAsync();
    Task<string?> GetRefreshTokenAsync();
    Task SignOutAsync();
}

public interface ICloudApi
{
    bool IsSimulated { get; }

    // Auth
    Task<AuthResult> RegisterAsync(string fullName, string email, string password, CancellationToken ct = default);
    Task<AuthResult> LoginAsync(string email, string password, CancellationToken ct = default);
    Task<AuthResult> RefreshTokenAsync(string refreshToken, CancellationToken ct = default);
    Task<bool> VerifyEmailAsync(string email, string code, CancellationToken ct = default);
    Task<bool> ResendVerificationEmailAsync(CancellationToken ct = default);
    Task<bool> ForgotPasswordAsync(string email, CancellationToken ct = default);
    Task<bool> UpdateProfileAsync(string fullName, CancellationToken ct = default);
    Task<bool> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default);
    Task<bool> DeleteAccountAsync(string password, CancellationToken ct = default);

    // Rooms
    Task<IReadOnlyList<(Room Room, RoomMember Membership, string SigningSecret)>> GetRoomsAsync(CancellationToken ct = default);
    Task<CloudRoomJoinResult> CreateRoomAsync(Room room, string signingSecret, CancellationToken ct = default);
    Task<bool> UpdateRoomAsync(Room room, CancellationToken ct = default);
    Task<bool> DeleteRoomAsync(string roomId, string password, CancellationToken ct = default);
    Task<CloudRoomJoinResult> JoinRoomAsync(string roomKey, string password, string deviceInfo, CancellationToken ct = default);
    Task<bool> RotateRoomCredentialsAsync(string roomId, string? newKey, string? newPasswordHash, string? newSalt, string? newSigningSecret, long? keyExpiresAt, CancellationToken ct = default);

    // Members
    Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId, CancellationToken ct = default);
    Task<bool> UpdateMemberAsync(string roomId, string userId, RoomRole role, MemberStatus status, CancellationToken ct = default);
    Task<bool> RemoveMemberAsync(string roomId, string userId, CancellationToken ct = default);

    // Sync
    Task<SyncPushResult> PushOutboxAsync(string roomId, IReadOnlyList<SyncOutboxItem> items, CancellationToken ct = default);
    Task<SyncPullResult> PullChangesAsync(string roomId, string? sinceCursor, CancellationToken ct = default);

    // Media
    Task<MediaUploadUrlResult> RequestUploadUrlAsync(string roomId, string fileName, string contentType, CancellationToken ct = default);
    Task<bool> UploadMediaAsync(string uploadUrl, Stream content, string contentType, CancellationToken ct = default);
    Task<string?> UploadProofAsync(string roomId, string fileName, Stream content, string contentType, CancellationToken ct = default);

    // Billing
    Task<BillingVerifyResult> VerifyPurchaseAsync(BillingVerifyRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync(CancellationToken ct = default);

    // Co-Admin Orgs, Policy & Catalog (Revision 2)
    Task<IReadOnlyList<Org>> GetOrgsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Org>>([]);
    Task<Org?> CreateOrUpdateOrgAsync(Org org, CancellationToken ct = default) => Task.FromResult<Org?>(org);
    Task<IReadOnlyList<OrgMember>> GetOrgMembersAsync(string orgId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OrgMember>>([]);
    Task<OrgMember?> RequestJoinOrgAsync(string orgId, CancellationToken ct = default) => Task.FromResult<OrgMember?>(null);
    Task<bool> UpdateOrgMemberRoleAsync(string orgId, string userId, OrgRole role, CancellationToken ct = default) => Task.FromResult(false);
    Task<IdentityFormatPolicy?> GetIdentityPolicyAsync(string orgId, CancellationToken ct = default) => Task.FromResult<IdentityFormatPolicy?>(null);
    Task<bool> SaveIdentityPolicyAsync(string orgId, IdentityFormatPolicy policy, CancellationToken ct = default) => Task.FromResult(false);
    Task<(IReadOnlyList<Category> Categories, IReadOnlyList<CatalogItem> Items)> GetCatalogAsync(string orgId, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<Category>, IReadOnlyList<CatalogItem>)>(([], []));
    Task<bool> SaveCatalogAsync(string orgId, IReadOnlyList<Category> categories, IReadOnlyList<CatalogItem> items, CancellationToken ct = default) =>
        Task.FromResult(false);
}

public interface IRoomRealtimeClient
{
    event EventHandler<string>? RoomChanged;
    event EventHandler<string>? MemberRevoked;
    event EventHandler<string>? RoomDeleted;

    Task ConnectAsync(string? accessToken, IEnumerable<string> roomIds, CancellationToken ct = default);
    Task DisconnectAsync();
}

public interface IBillingService
{
    bool IsFakeBilling { get; }
    Task<BillingVerifyResult> PurchaseAsync(string productId, string? roomId = null, CancellationToken ct = default);
    Task<IReadOnlyList<Entitlement>> RestorePurchasesAsync(CancellationToken ct = default);
}

public interface IAdService
{
    bool ShouldShowBanner(IReadOnlyList<Entitlement> entitlements, Room? activeRoom);
    string BannerUnitId { get; }
}

public interface IThemeService
{
    ThemePaletteId CurrentPalette { get; }
    ThemeMode CurrentMode { get; }
    bool IsAmoledBlack { get; }
    string CustomAccentHex { get; }

    event EventHandler? ThemeChanged;
    void ApplySavedTheme();
    void SetTheme(ThemePaletteId palette, ThemeMode mode, bool isAmoledBlack, string? customAccentHex = null);
}

public interface IAppLockService
{
    bool IsEnabled { get; set; }
    bool IsLocked { get; }
    void OnAppSleep();
    bool ShouldRequireUnlockOnResume();
    Task<bool> AuthenticateAsync(string reason = "Unlock QR Payment Tracker");
    void MarkUnlocked();
}

public interface IGallerySaveService
{
    Task<string> SavePngAsync(byte[] pngBytes, string fileName);
}

public interface IReceiptRendererService
{
    byte[] RenderPaymentReceiptPng(Payment payment, Room room);
    byte[] RenderTurnoverSlipPng(CashTurnover turnover, Room room);
    string? DecodeQrFromImageBytes(byte[] imageBytes);
}

public interface IQrScanner
{
    Task<string?> DecodeFromImageBytesAsync(byte[] imageBytes, CancellationToken ct = default);
}

public interface IProofImageService
{
    Task<string> SaveCompressedProofAsync(Stream sourceStream, string folderName, string prefix);
}

public interface IDeviceInfoService
{
    string GetDeviceSummary();
}
