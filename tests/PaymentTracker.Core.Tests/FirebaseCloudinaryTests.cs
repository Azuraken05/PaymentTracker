using System.Net;
using System.Text;
using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using PaymentTracker.Data.Database;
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
        public Task SetActiveRoomIdAsync(string? roomId) => Task.CompletedTask;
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
            if (File.Exists(dbPath)) File.Delete(dbPath);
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
            if (File.Exists(dbPath)) File.Delete(dbPath);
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
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}
