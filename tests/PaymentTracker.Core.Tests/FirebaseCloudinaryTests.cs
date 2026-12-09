using System.Net;
using System.Text;
using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using PaymentTracker.Data.Database;
using PaymentTracker.Data.Sync;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class FirebaseCloudinaryTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> RequestBodies { get; } = [];

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (request.Content is not null)
            {
                RequestBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            }
            else
            {
                RequestBodies.Add(string.Empty);
            }
            return _responder(request);
        }
    }

    private sealed class MemorySession : ISessionService
    {
        private string? _access;
        private string? _refresh;
        public UserSessionState Current { get; private set; } = new(ConnectivityState.Online, "", "", "", false, null, false);
        public event EventHandler<UserSessionState>? SessionChanged;

        public Task InitializeAsync() => Task.CompletedTask;

        public Task SetCloudSessionAsync(AuthResult auth, string? activeRoomId = null)
        {
            _access = auth.AccessToken;
            _refresh = auth.RefreshToken;
            Current = new UserSessionState(
                ConnectivityState.Online,
                auth.UserId ?? "",
                auth.DisplayName ?? "",
                auth.Email ?? "",
                auth.EmailVerified,
                activeRoomId ?? Current.ActiveRoomId,
                true);
            SessionChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public Task UpdateDisplayNameAsync(string newName) => Task.CompletedTask;
        public Task SetActiveRoomIdAsync(string? roomId)
        {
            Current = Current with { ActiveRoomId = roomId };
            return Task.CompletedTask;
        }
        public void SetConnectivity(ConnectivityState connectivity) => Current = Current with { Connectivity = connectivity };
        public void SetActiveOrg(string? orgId, OrgRole? role) => Current = Current with { ActiveOrgId = orgId, OrgRole = role };
        public Task<string?> GetAccessTokenAsync() => Task.FromResult(_access);
        public Task<string?> GetRefreshTokenAsync() => Task.FromResult(_refresh);
        public Task SignOutAsync() => Task.CompletedTask;
    }

    private static CloudOptions CreateFirebaseOptions() => new()
    {
        PreferredMode = CloudBackendMode.Firebase,
        FirebaseApiKey = "AIzaTestKey123",
        FirebaseProjectId = "payment-tracker-qr",
        FirebaseAuthDomain = "payment-tracker-qr.firebaseapp.com",
        CloudinaryCloudName = "mwl6kszh",
        CloudinaryUploadPreset = "payment_proofs_unsigned",
        CloudinaryFolder = "payment_tracker/proofs"
    };

    [Fact]
    public void CloudOptions_EffectiveMode_SwitchesCorrectly()
    {
        var def = new CloudOptions();
        Assert.Equal(CloudBackendMode.Simulated, def.EffectiveMode);
        Assert.True(def.IsSimulated);

        var fb = CreateFirebaseOptions();
        Assert.Equal(CloudBackendMode.Firebase, fb.EffectiveMode);
        Assert.True(fb.IsFirebase);
        Assert.False(fb.IsSimulated);

        fb.BaseUrl = "http://localhost:5180";
        Assert.Equal(CloudBackendMode.CustomServer, fb.EffectiveMode);
        Assert.False(fb.IsFirebase);
        Assert.False(fb.IsSimulated);
    }

    [Fact]
    public async Task RegisterAsync_CallsFirebaseEndpointsAndMapsDuplicateEmail()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pt_fb_test_{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqliteWorkspaceStore(dbPath);
            var session = new MemorySession();
            var handler = new StubHttpMessageHandler(req =>
            {
                var uri = req.RequestUri!.ToString();
                if (uri.Contains("accounts:signUp"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"idToken":"fb-id-1","refreshToken":"fb-ref-1","localId":"uid-1"}""", Encoding.UTF8, "application/json")
                    };
                }
                if (uri.Contains("accounts:update") || uri.Contains("accounts:sendOobCode"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"kind":"identitytoolkit#ok"}""", Encoding.UTF8, "application/json")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var api = new FirebaseCloudinaryCloudApi(new HttpClient(handler), session, store, CreateFirebaseOptions());
            var ok = await api.RegisterAsync("Maria Clara", "maria@sti.edu.ph", "StrongPass1!");
            Assert.True(ok.Success);
            Assert.Equal("uid-1", ok.UserId);
            Assert.Equal("Maria Clara", ok.DisplayName);
            Assert.False(ok.EmailVerified);
            Assert.Contains(handler.Requests, r => r.RequestUri!.ToString().Contains("accounts:signUp"));
            Assert.Contains(handler.Requests, r => r.RequestUri!.ToString().Contains("accounts:sendOobCode"));

            var dupHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"code":400,"message":"EMAIL_EXISTS"}}""", Encoding.UTF8, "application/json")
            });
            var dupApi = new FirebaseCloudinaryCloudApi(new HttpClient(dupHandler), session, store, CreateFirebaseOptions());
            var dupRes = await dupApi.RegisterAsync("Maria", "maria@sti.edu.ph", "StrongPass1!");
            Assert.False(dupRes.Success);
            Assert.Contains("already exists", dupRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);

            var badLoginHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"code":400,"message":"INVALID_LOGIN_CREDENTIALS"}}""", Encoding.UTF8, "application/json")
            });
            var badLoginApi = new FirebaseCloudinaryCloudApi(new HttpClient(badLoginHandler), session, store, CreateFirebaseOptions());
            var badLoginRes = await badLoginApi.LoginAsync("nonexistent@example.com", "WrongPass1!");
            Assert.False(badLoginRes.Success);
            Assert.Contains("no account exists", badLoginRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public async Task UploadProofAsync_PostsUnsignedPresetToCloudinaryAndParsesSecureUrl()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pt_cl_test_{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqliteWorkspaceStore(dbPath);
            var session = new MemorySession();
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"secure_url":"https://res.cloudinary.com/mwl6kszh/image/upload/v1/payment_tracker/proofs/room1/proof.jpg"}""", Encoding.UTF8, "application/json")
            });

            var api = new FirebaseCloudinaryCloudApi(new HttpClient(handler), session, store, CreateFirebaseOptions());
            await using var ms = new MemoryStream(Encoding.UTF8.GetBytes("jpeg-bytes"));
            var url = await api.UploadProofAsync("room-1", "proof.jpg", ms, "image/jpeg");

            Assert.Equal("https://res.cloudinary.com/mwl6kszh/image/upload/v1/payment_tracker/proofs/room1/proof.jpg", url);
            Assert.Single(handler.Requests);
            Assert.Equal("https://api.cloudinary.com/v1_1/mwl6kszh/image/upload", handler.Requests[0].RequestUri!.ToString());
            Assert.Contains("payment_proofs_unsigned", handler.RequestBodies[0]);
            Assert.Contains("payment_tracker/proofs/room-1", handler.RequestBodies[0]);
        }
        finally
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public async Task PushOutboxAsync_HoldsBackPaymentsMissingRemoteProofUrl()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pt_ob_test_{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqliteWorkspaceStore(dbPath);
            var session = new MemorySession();
            var api = new FirebaseCloudinaryCloudApi(new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))), session, store, CreateFirebaseOptions());

            var uploadedPayment = new Payment { Id = "p1", LocalProofPath = "C:\\local\\a.jpg", RemoteProofUrl = "https://res.cloudinary.com/mwl6kszh/a.jpg" };
            var pendingProofPayment = new Payment { Id = "p2", LocalProofPath = "C:\\local\\b.jpg", RemoteProofUrl = null };

            var items = new List<SyncOutboxItem>
            {
                new() { Id = "ob1", RoomId = "r1", EntityType = "Payment", EntityId = "p1", Operation = SyncOperation.Upsert, PayloadJson = JsonSerializer.Serialize(uploadedPayment) },
                new() { Id = "ob2", RoomId = "r1", EntityType = "Payment", EntityId = "p2", Operation = SyncOperation.Upsert, PayloadJson = JsonSerializer.Serialize(pendingProofPayment) }
            };

            var res = await api.PushOutboxAsync("r1", items);
            Assert.Equal(1, res.AcceptedCount);
            Assert.Equal(["ob2"], res.RejectedOutboxIds);
        }
        finally
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    private sealed class MemorySecretStore : ISecretStore
    {
        private readonly Dictionary<string, string> _items = new(StringComparer.Ordinal);
        public Task SetAsync(string key, string value) { _items[key] = value; return Task.CompletedTask; }
        public Task<string?> GetAsync(string key) => Task.FromResult(_items.TryGetValue(key, out var v) ? v : null);
        public Task RemoveAsync(string key) { _items.Remove(key); return Task.CompletedTask; }
    }

    private sealed class MemoryCursorStore : ISyncCursorStore
    {
        private readonly Dictionary<string, string> _cursors = new(StringComparer.Ordinal);
        public string? GetCursor(string roomId) => _cursors.TryGetValue(roomId, out var c) ? c : null;
        public void SetCursor(string roomId, string cursor) => _cursors[roomId] = cursor;
    }

    private sealed class StubSyncCloudApi : ICloudApi
    {
        public bool IsSimulated => false;
        public List<(Room Room, RoomMember Membership, string SigningSecret)> RemoteRooms { get; } = [];
        public List<Room> CreatedRooms { get; } = [];

        public Task<AuthResult> RegisterAsync(string fullName, string email, string password, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AuthResult> LoginAsync(string email, string password, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AuthResult> RefreshTokenAsync(string refreshToken, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> VerifyEmailAsync(string email, string code, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> ResendVerificationEmailAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> ForgotPasswordAsync(string email, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> UpdateProfileAsync(string fullName, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> DeleteAccountAsync(string password, CancellationToken ct = default) => throw new NotImplementedException();

        public Task<IReadOnlyList<(Room Room, RoomMember Membership, string SigningSecret)>> GetRoomsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<(Room, RoomMember, string)>>(RemoteRooms);

        public Task<CloudRoomJoinResult> CreateRoomAsync(Room room, string signingSecret, CancellationToken ct = default)
        {
            CreatedRooms.Add(room);
            return Task.FromResult(new CloudRoomJoinResult(true, room, null, signingSecret));
        }

        public Task<bool> UpdateRoomAsync(Room room, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> DeleteRoomAsync(string roomId, string password, CancellationToken ct = default) => Task.FromResult(true);
        public Task<CloudRoomJoinResult> JoinRoomAsync(string roomKey, string password, string deviceInfo, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> RotateRoomCredentialsAsync(string roomId, string? newKey, string? newPasswordHash, string? newSalt, string? newSigningSecret, long? keyExpiresAt, CancellationToken ct = default) => Task.FromResult(true);
        public Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<RoomMember>>([]);
        public Task<bool> UpdateMemberAsync(string roomId, string userId, RoomRole role, MemberStatus status, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> RemoveMemberAsync(string roomId, string userId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<SyncPushResult> PushOutboxAsync(string roomId, IReadOnlyList<SyncOutboxItem> items, CancellationToken ct = default) =>
            Task.FromResult(new SyncPushResult(items.Count, 0, "1", []));
        public Task<SyncPullResult> PullChangesAsync(string roomId, string? sinceCursor, CancellationToken ct = default) =>
            Task.FromResult(new SyncPullResult("1", [], [], [], [], [], [], [], [], []));
        public Task<MediaUploadUrlResult> RequestUploadUrlAsync(string roomId, string fileName, string contentType, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> UploadMediaAsync(string uploadUrl, Stream content, string contentType, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<string?> UploadProofAsync(string roomId, string fileName, Stream content, string contentType, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<BillingVerifyResult> VerifyPurchaseAsync(BillingVerifyRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Entitlement>>([]);
    }

    [Fact]
    public async Task SyncEngine_DeletesTombstonedRemoteRoomAndSkipsEmptyPersonalLedgerDuplicate()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pt_sync_tombstone_{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqliteWorkspaceStore(dbPath);
            var session = new MemorySession();
            await session.SetCloudSessionAsync(new AuthResult(true, "uid-1", "Officer", "o@example.com", true, "tok", "ref", null));

            var cloudApi = new StubSyncCloudApi();
            var secrets = new MemorySecretStore();
            var cursors = new MemoryCursorStore();

            var activeRemote = new Room { Id = "room-remote", Name = "Hakdog", RoomKey = "KEY-509C71", OwnerUserId = "uid-1" };
            var deletedRemote = new Room { Id = "room-deleted", Name = "Personal Ledger", RoomKey = "KEY-8875E1", OwnerUserId = "uid-1", IsDeleted = true };
            var localDuplicate = new Room { Id = "room-dup", Name = "Personal Ledger", RoomKey = "KEY-DUP123", OwnerUserId = "uid-1" };

            await store.UpsertRoomAsync(new Room { Id = "room-deleted", Name = "Personal Ledger", RoomKey = "KEY-8875E1", OwnerUserId = "uid-1", IsDeleted = false });
            await store.UpsertRoomAsync(localDuplicate);
            await session.SetActiveRoomIdAsync(localDuplicate.Id);

            cloudApi.RemoteRooms.Add((activeRemote, new RoomMember { RoomId = activeRemote.Id, UserId = "uid-1" }, "sec-1"));
            cloudApi.RemoteRooms.Add((deletedRemote, new RoomMember { RoomId = deletedRemote.Id, UserId = "uid-1" }, "sec-2"));

            var engine = new SyncEngine(store, cloudApi, session, secrets, cursors);
            await engine.SynchronizeAsync(true);

            var remainingRooms = await store.GetRoomsAsync();
            Assert.Single(remainingRooms);
            Assert.Equal("room-remote", remainingRooms[0].Id);
            Assert.Empty(cloudApi.CreatedRooms);
            Assert.Equal("room-remote", session.Current.ActiveRoomId);
        }
        finally
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }
}
