using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Data.Cloud;

/// <summary>
/// Cloud adapter backed by Firebase Auth REST API + Cloudinary Unsigned Upload preset,
/// plus Firestore workspace sync in userWorkspaces/{uid}/items.
/// </summary>
public sealed class FirebaseCloudinaryCloudApi : ICloudApi
{
    private const string IdentityBaseUrl = "https://identitytoolkit.googleapis.com/v1/";
    private const string SecureTokenUrl = "https://securetoken.googleapis.com/v1/token";
    private static readonly JsonSerializerOptions WorkspaceJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private readonly HttpClient _http;
    private readonly ISessionService _session;
    private readonly ILocalWorkspaceStore _store;
    private readonly CloudOptions _options;

    public bool IsSimulated => false;

    public FirebaseCloudinaryCloudApi(
        HttpClient http,
        ISessionService session,
        ILocalWorkspaceStore store,
        CloudOptions options)
    {
        _http = http;
        _session = session;
        _store = store;
        _options = options;
    }

    public async Task<AuthResult> RegisterAsync(string fullName, string email, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseApiKey))
        {
            return new AuthResult(false, null, null, null, false, null, null, "Firebase API key is not configured.");
        }

        var cleanName = fullName.Trim();
        var cleanEmail = email.Trim().ToLowerInvariant();

        using var signUpResp = await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:signUp?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { email = cleanEmail, password, returnSecureToken = true },
            ct);

        var signUpRaw = await signUpResp.Content.ReadAsStringAsync(ct);
        if (!signUpResp.IsSuccessStatusCode)
        {
            return new AuthResult(false, null, null, null, false, null, null, MapFirebaseError(signUpRaw));
        }

        var signUpJson = JsonNode.Parse(signUpRaw);
        var idToken = signUpJson?["idToken"]?.GetValue<string>();
        var refreshToken = signUpJson?["refreshToken"]?.GetValue<string>();
        var localId = signUpJson?["localId"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(idToken) || string.IsNullOrWhiteSpace(localId))
        {
            return new AuthResult(false, null, null, null, false, null, null, "Invalid Firebase registration response.");
        }

        if (!string.IsNullOrWhiteSpace(cleanName))
        {
            await _http.PostAsJsonAsync(
                $"{IdentityBaseUrl}accounts:update?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
                new { idToken, displayName = cleanName, returnSecureToken = false },
                ct);
        }

        await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:sendOobCode?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { requestType = "VERIFY_EMAIL", idToken },
            ct);

        await TryUpsertFirestoreUserAsync(localId, cleanName, cleanEmail, false, idToken, ct);

        return new AuthResult(true, localId, cleanName, cleanEmail, false, idToken, refreshToken);
    }

    public async Task<AuthResult> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseApiKey))
        {
            return new AuthResult(false, null, null, null, false, null, null, "Firebase API key is not configured.");
        }

        var cleanEmail = email.Trim().ToLowerInvariant();
        using var resp = await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:signInWithPassword?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { email = cleanEmail, password, returnSecureToken = true },
            ct);

        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new AuthResult(false, null, null, null, false, null, null, MapFirebaseError(raw));
        }

        var json = JsonNode.Parse(raw);
        var idToken = json?["idToken"]?.GetValue<string>();
        var refreshToken = json?["refreshToken"]?.GetValue<string>();
        var localId = json?["localId"]?.GetValue<string>();
        var displayName = json?["displayName"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(idToken) || string.IsNullOrWhiteSpace(localId))
        {
            return new AuthResult(false, null, null, null, false, null, null, "Invalid Firebase sign-in response.");
        }

        var (verified, lookupName) = await LookupAccountStateAsync(idToken, ct);
        var effectiveName = !string.IsNullOrWhiteSpace(lookupName)
            ? lookupName
            : (!string.IsNullOrWhiteSpace(displayName) ? displayName : cleanEmail.Split('@')[0]);

        var suspended = await TryCheckFirestoreSuspendedAsync(localId, idToken, ct);
        if (suspended)
        {
            return new AuthResult(false, null, null, null, false, null, null, "Account suspended by administrator.");
        }

        await TryUpsertFirestoreUserAsync(localId, effectiveName, cleanEmail, verified, idToken, ct);

        return new AuthResult(true, localId, effectiveName, cleanEmail, verified, idToken, refreshToken);
    }

    public async Task<AuthResult> RefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseApiKey) || string.IsNullOrWhiteSpace(refreshToken))
        {
            return new AuthResult(false, null, null, null, false, null, null, "Missing refresh token.");
        }

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        });
        using var resp = await _http.PostAsync(
            $"{SecureTokenUrl}?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            content,
            ct);

        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new AuthResult(false, null, null, null, false, null, null, MapFirebaseError(raw));
        }

        var json = JsonNode.Parse(raw);
        var idToken = json?["id_token"]?.GetValue<string>();
        var nextRefresh = json?["refresh_token"]?.GetValue<string>() ?? refreshToken;
        var uid = json?["user_id"]?.GetValue<string>() ?? _session.Current.UserId;
        if (string.IsNullOrWhiteSpace(idToken))
        {
            return new AuthResult(false, null, null, null, false, null, null, "Token refresh returned no token.");
        }

        var (verified, name) = await LookupAccountStateAsync(idToken, ct);
        return new AuthResult(
            true,
            uid,
            string.IsNullOrWhiteSpace(name) ? _session.Current.DisplayName : name,
            _session.Current.Email,
            verified,
            idToken,
            nextRefresh);
    }

    public async Task<bool> VerifyEmailAsync(string email, string code, CancellationToken ct = default)
    {
        var token = await _session.GetAccessTokenAsync();
        var refresh = await _session.GetRefreshTokenAsync();

        if (!string.IsNullOrWhiteSpace(refresh))
        {
            var refreshed = await RefreshTokenAsync(refresh, ct);
            if (refreshed.Success && !string.IsNullOrWhiteSpace(refreshed.AccessToken))
            {
                token = refreshed.AccessToken;
                await _session.SetCloudSessionAsync(refreshed, _session.Current.ActiveRoomId);
                if (refreshed.EmailVerified)
                {
                    await TryUpsertFirestoreUserAsync(
                        refreshed.UserId ?? _session.Current.UserId,
                        refreshed.DisplayName ?? _session.Current.DisplayName,
                        email.Trim().ToLowerInvariant(),
                        true,
                        token,
                        ct);
                    return true;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var (verified, _) = await LookupAccountStateAsync(token, ct);
        if (verified && !string.IsNullOrWhiteSpace(_session.Current.UserId))
        {
            await TryUpsertFirestoreUserAsync(
                _session.Current.UserId,
                _session.Current.DisplayName,
                email.Trim().ToLowerInvariant(),
                true,
                token,
                ct);
        }
        return verified;
    }

    public async Task<bool> ResendVerificationEmailAsync(CancellationToken ct = default)
    {
        var token = await EnsureIdTokenAsync(ct);
        if (string.IsNullOrWhiteSpace(token)) return false;

        using var resp = await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:sendOobCode?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { requestType = "VERIFY_EMAIL", idToken = token },
            ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> ForgotPasswordAsync(string email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseApiKey)) return false;
        using var resp = await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:sendOobCode?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { requestType = "PASSWORD_RESET", email = email.Trim().ToLowerInvariant() },
            ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateProfileAsync(string fullName, CancellationToken ct = default)
    {
        var token = await EnsureIdTokenAsync(ct);
        if (string.IsNullOrWhiteSpace(token)) return false;

        var cleanName = fullName.Trim();
        using var resp = await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:update?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { idToken = token, displayName = cleanName, returnSecureToken = false },
            ct);
        if (!resp.IsSuccessStatusCode) return false;

        if (!string.IsNullOrWhiteSpace(_session.Current.UserId))
        {
            await TryUpsertFirestoreUserAsync(
                _session.Current.UserId,
                cleanName,
                _session.Current.Email,
                _session.Current.EmailVerified,
                token,
                ct);
        }
        return true;
    }

    public async Task<bool> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var check = await LoginAsync(_session.Current.Email, currentPassword, ct);
        if (!check.Success || string.IsNullOrWhiteSpace(check.AccessToken))
        {
            return false;
        }

        using var resp = await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:update?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { idToken = check.AccessToken, password = newPassword, returnSecureToken = true },
            ct);
        if (!resp.IsSuccessStatusCode) return false;

        var json = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
        var nextId = json?["idToken"]?.GetValue<string>() ?? check.AccessToken;
        var nextRefresh = json?["refreshToken"]?.GetValue<string>() ?? check.RefreshToken;
        await _session.SetCloudSessionAsync(new AuthResult(
            true,
            _session.Current.UserId,
            _session.Current.DisplayName,
            _session.Current.Email,
            _session.Current.EmailVerified,
            nextId,
            nextRefresh), _session.Current.ActiveRoomId);
        return true;
    }

    public async Task<bool> DeleteAccountAsync(string password, CancellationToken ct = default)
    {
        var check = await LoginAsync(_session.Current.Email, password, ct);
        if (!check.Success || string.IsNullOrWhiteSpace(check.AccessToken))
        {
            return false;
        }

        using var resp = await _http.PostAsJsonAsync(
            $"{IdentityBaseUrl}accounts:delete?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
            new { idToken = check.AccessToken },
            ct);
        return resp.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<(Room Room, RoomMember Membership, string SigningSecret)>> GetRoomsAsync(CancellationToken ct = default)
    {
        var result = new List<(Room, RoomMember, string)>();
        var uid = _session.Current.UserId;
        if (string.IsNullOrWhiteSpace(_options.FirebaseProjectId) || string.IsNullOrWhiteSpace(uid))
            return result;

        var token = await EnsureIdTokenAsync(ct);
        if (string.IsNullOrWhiteSpace(token)) return result;

        try
        {
            var docs = await ListWorkspaceDocsAsync(uid, token, ct);
            foreach (var fields in docs)
            {
                if (!string.Equals(ReadStringField(fields, "entityType"), "Room", StringComparison.Ordinal))
                    continue;
                var json = ReadStringField(fields, "payloadJson");
                if (string.IsNullOrWhiteSpace(json)) continue;

                Room? room;
                try
                {
                    room = JsonSerializer.Deserialize<Room>(json, WorkspaceJsonOptions);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Room deserialize skipped: {ex.Message}");
                    continue;
                }
                if (room is null) continue;

                var secret = ReadStringField(fields, "signingSecret") ?? string.Empty;
                var member = new RoomMember
                {
                    RoomId = room.Id,
                    UserId = uid,
                    UserName = _session.Current.DisplayName,
                    UserEmail = _session.Current.Email,
                    Role = RoomRole.Owner,
                    Status = MemberStatus.Active,
                    JoinedAt = room.CreatedAt,
                    CreatedAt = room.CreatedAt,
                    UpdatedAt = room.UpdatedAt,
                    SyncState = SyncState.Synced
                };
                result.Add((room, member, secret));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"GetRoomsAsync error: {ex}");
        }
        return result;
    }

    public async Task<CloudRoomJoinResult> CreateRoomAsync(Room room, string signingSecret, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow.Ticks;
        if (string.IsNullOrWhiteSpace(room.Id)) room.Id = Guid.NewGuid().ToString("D");
        if (string.IsNullOrWhiteSpace(room.RoomKey)) room.RoomKey = RoomSecurityService.GenerateRoomKey();
        room.OwnerUserId = _session.Current.UserId;
        room.OwnerName = _session.Current.DisplayName;
        room.IsLocalWorkspace = false;
        room.SyncState = SyncState.Synced;
        room.UpdatedAt = now;

        var member = new RoomMember
        {
            RoomId = room.Id,
            UserId = _session.Current.UserId,
            UserName = _session.Current.DisplayName,
            UserEmail = _session.Current.Email,
            Role = RoomRole.Owner,
            Status = MemberStatus.Active,
            JoinedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = SyncState.Synced
        };

        var token = await EnsureIdTokenAsync(ct);
        if (!string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(_session.Current.UserId))
        {
            await UpsertWorkspaceDocAsync(_session.Current.UserId, "Room", room.Id, room.Id, room.UpdatedAt, JsonSerializer.Serialize(room), signingSecret, token, ct);
        }

        return new CloudRoomJoinResult(true, room, member, signingSecret);
    }

    public async Task<bool> UpdateRoomAsync(Room room, CancellationToken ct = default)
    {
        var token = await EnsureIdTokenAsync(ct);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(_session.Current.UserId)) return true;
        await UpsertWorkspaceDocAsync(_session.Current.UserId, "Room", room.Id, room.Id, room.UpdatedAt, JsonSerializer.Serialize(room), null, token, ct);
        return true;
    }

    public async Task<bool> DeleteRoomAsync(string roomId, string password, CancellationToken ct = default)
    {
        var room = await _store.GetRoomAsync(roomId);
        if (room is null) return false;
        if (!string.IsNullOrEmpty(room.PasswordHash) &&
            !string.IsNullOrEmpty(password) &&
            !RoomSecurityService.VerifyPassword(password, room.PasswordHash, room.PasswordSalt))
        {
            return false;
        }
        if (!string.IsNullOrEmpty(room.PasswordHash) && string.IsNullOrEmpty(password))
        {
            return false;
        }

        room.IsDeleted = true;
        room.UpdatedAt = DateTime.UtcNow.Ticks;
        room.SyncState = SyncState.Synced;

        var token = await EnsureIdTokenAsync(ct);
        if (!string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(_session.Current.UserId))
        {
            await UpsertWorkspaceDocAsync(_session.Current.UserId, "Room", room.Id, room.Id, room.UpdatedAt, JsonSerializer.Serialize(room), null, token, ct);
        }
        return true;
    }

    public Task<CloudRoomJoinResult> JoinRoomAsync(string roomKey, string password, string deviceInfo, CancellationToken ct = default) =>
        Task.FromResult(new CloudRoomJoinResult(
            false,
            null,
            null,
            null,
            "Multi-device room sharing across different accounts requires an online room server. Your own rooms sync across Phone & Web automatically."));

    public Task<bool> RotateRoomCredentialsAsync(string roomId, string? newKey, string? newPasswordHash, string? newSalt, string? newSigningSecret, long? keyExpiresAt, CancellationToken ct = default) =>
        Task.FromResult(true);

    public Task<IReadOnlyList<RoomMember>> GetMembersAsync(string roomId, CancellationToken ct = default) =>
        _store.GetMembersAsync(roomId);

    public Task<bool> UpdateMemberAsync(string roomId, string userId, RoomRole role, MemberStatus status, CancellationToken ct = default) =>
        Task.FromResult(true);

    public Task<bool> RemoveMemberAsync(string roomId, string userId, CancellationToken ct = default) =>
        Task.FromResult(true);

    public async Task<SyncPushResult> PushOutboxAsync(string roomId, IReadOnlyList<SyncOutboxItem> items, CancellationToken ct = default)
    {
        var rejected = new List<string>();
        var uid = _session.Current.UserId;
        var token = await EnsureIdTokenAsync(ct);

        foreach (var item in items)
        {
            if (string.Equals(item.EntityType, "Payment", StringComparison.Ordinal))
            {
                var p = JsonSerializer.Deserialize<Payment>(item.PayloadJson);
                if (p is not null && !string.IsNullOrWhiteSpace(p.LocalProofPath) && string.IsNullOrWhiteSpace(p.RemoteProofUrl))
                {
                    rejected.Add(item.Id);
                    continue;
                }
            }
            else if (string.Equals(item.EntityType, "Expense", StringComparison.Ordinal))
            {
                var e = JsonSerializer.Deserialize<Expense>(item.PayloadJson);
                if (e is not null && !string.IsNullOrWhiteSpace(e.LocalProofPath) && string.IsNullOrWhiteSpace(e.RemoteProofUrl))
                {
                    rejected.Add(item.Id);
                    continue;
                }
            }

            if (!string.IsNullOrWhiteSpace(uid))
            {
                if (string.IsNullOrWhiteSpace(token))
                {
                    rejected.Add(item.Id);
                    continue;
                }
                var ok = await UpsertWorkspaceDocAsync(uid, item.EntityType, item.EntityId, item.RoomId, item.CreatedAt, item.PayloadJson, null, token, ct);
                if (!ok) rejected.Add(item.Id);
            }
        }

        return new SyncPushResult(items.Count - rejected.Count, 0, DateTime.UtcNow.Ticks.ToString(), rejected);
    }

    public async Task<SyncPullResult> PullChangesAsync(string roomId, string? sinceCursor, CancellationToken ct = default)
    {
        var sections = new List<Section>();
        var payments = new List<Payment>();
        var expenses = new List<Expense>();
        var roster = new List<RosterStudent>();
        var turnovers = new List<CashTurnover>();
        var audits = new List<AuditLog>();
        var disbursements = new List<Disbursement>();
        var rooms = new List<Room>();

        var uid = _session.Current.UserId;
        var token = await EnsureIdTokenAsync(ct);
        if (!string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(uid))
        {
            try
            {
                var docs = await ListWorkspaceDocsAsync(uid, token, ct);
                foreach (var fields in docs)
                {
                    if (!string.Equals(ReadStringField(fields, "roomId"), roomId, StringComparison.Ordinal)) continue;
                    var type = ReadStringField(fields, "entityType");
                    var json = ReadStringField(fields, "payloadJson");
                    if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(json)) continue;

                    try
                    {
                        switch (type)
                        {
                            case "Room":
                                if (JsonSerializer.Deserialize<Room>(json, WorkspaceJsonOptions) is { } r) rooms.Add(r);
                                break;
                            case "Section":
                                if (JsonSerializer.Deserialize<Section>(json, WorkspaceJsonOptions) is { } s) sections.Add(s);
                                break;
                            case "Payment":
                                if (JsonSerializer.Deserialize<Payment>(json, WorkspaceJsonOptions) is { } p) payments.Add(p);
                                break;
                            case "Expense":
                                if (JsonSerializer.Deserialize<Expense>(json, WorkspaceJsonOptions) is { } ex) expenses.Add(ex);
                                break;
                            case "RosterStudent":
                                if (JsonSerializer.Deserialize<RosterStudent>(json, WorkspaceJsonOptions) is { } rs) roster.Add(rs);
                                break;
                            case "CashTurnover":
                                if (JsonSerializer.Deserialize<CashTurnover>(json, WorkspaceJsonOptions) is { } trn) turnovers.Add(trn);
                                break;
                            case "AuditLog":
                                if (JsonSerializer.Deserialize<AuditLog>(json, WorkspaceJsonOptions) is { } aud) audits.Add(aud);
                                break;
                            case "Disbursement":
                                if (JsonSerializer.Deserialize<Disbursement>(json, WorkspaceJsonOptions) is { } d) disbursements.Add(d);
                                break;
                        }
                    }
                    catch (Exception parseEx)
                    {
                        System.Diagnostics.Debug.WriteLine($"Workspace item parse skipped ({type}): {parseEx.Message}");
                    }
                }
            }
            catch
            {
                // Ignore transient pull error
            }
        }

        return new SyncPullResult(
            DateTime.UtcNow.Ticks.ToString(),
            rooms,
            Array.Empty<RoomMember>(),
            sections,
            payments,
            expenses,
            roster,
            turnovers,
            audits,
            Array.Empty<string>(),
            disbursements);
    }

    private async Task<List<JsonNode>> ListWorkspaceDocsAsync(string uid, string token, CancellationToken ct)
    {
        var list = new List<JsonNode>();
        if (string.IsNullOrWhiteSpace(_options.FirebaseProjectId)) return list;

        var activeToken = token;
        string? pageToken = null;
        var retriedAuth = false;

        while (true)
        {
            var url = $"https://firestore.googleapis.com/v1/projects/{_options.FirebaseProjectId}/databases/(default)/documents/userWorkspaces/{Uri.EscapeDataString(uid)}/items?pageSize=300";
            if (!string.IsNullOrWhiteSpace(pageToken))
            {
                url += $"&pageToken={Uri.EscapeDataString(pageToken)}";
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
            using var resp = await _http.SendAsync(req, ct);

            if (resp.StatusCode == HttpStatusCode.Unauthorized && !retriedAuth)
            {
                retriedAuth = true;
                var refreshed = await TryRefreshIdTokenAsync(ct);
                if (!string.IsNullOrWhiteSpace(refreshed))
                {
                    activeToken = refreshed;
                    continue;
                }
            }

            if (!resp.IsSuccessStatusCode)
            {
                System.Diagnostics.Debug.WriteLine($"ListWorkspaceDocsAsync failed: HTTP {(int)resp.StatusCode}");
                return list;
            }

            var root = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (root?["documents"] is JsonArray docs)
            {
                foreach (var d in docs)
                {
                    if (d?["fields"] is { } fields) list.Add(fields);
                }
            }

            pageToken = root?["nextPageToken"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(pageToken))
            {
                break;
            }
        }
        return list;
    }

    private async Task<bool> UpsertWorkspaceDocAsync(
        string uid,
        string entityType,
        string entityId,
        string roomId,
        long updatedAt,
        string payloadJson,
        string? signingSecret,
        string token,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseProjectId)) return false;
        try
        {
            var docId = $"{entityType}_{entityId}";
            var url = $"https://firestore.googleapis.com/v1/projects/{_options.FirebaseProjectId}/databases/(default)/documents/userWorkspaces/{Uri.EscapeDataString(uid)}/items/{Uri.EscapeDataString(docId)}";
            var fields = new Dictionary<string, object>
            {
                ["roomId"] = new { stringValue = roomId },
                ["entityType"] = new { stringValue = entityType },
                ["entityId"] = new { stringValue = entityId },
                ["updatedAt"] = new { integerValue = updatedAt.ToString() },
                ["payloadJson"] = new { stringValue = payloadJson }
            };
            if (!string.IsNullOrWhiteSpace(signingSecret))
            {
                fields["signingSecret"] = new { stringValue = signingSecret };
            }

            var activeToken = token;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Patch, url)
                {
                    Content = JsonContent.Create(new { fields })
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
                using var resp = await _http.SendAsync(req, ct);
                if (resp.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                {
                    var refreshed = await TryRefreshIdTokenAsync(ct);
                    if (!string.IsNullOrWhiteSpace(refreshed))
                    {
                        activeToken = refreshed;
                        continue;
                    }
                }
                if (!resp.IsSuccessStatusCode)
                {
                    System.Diagnostics.Debug.WriteLine($"UpsertWorkspaceDocAsync ({docId}) failed: HTTP {(int)resp.StatusCode}");
                }
                return resp.IsSuccessStatusCode;
            }
            return false;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"UpsertWorkspaceDocAsync error: {ex.Message}");
            return false;
        }
    }

    public Task<MediaUploadUrlResult> RequestUploadUrlAsync(string roomId, string fileName, string contentType, CancellationToken ct = default)
    {
        var url = $"https://api.cloudinary.com/v1_1/{_options.CloudinaryCloudName}/image/upload";
        return Task.FromResult(new MediaUploadUrlResult(url, url));
    }

    public Task<bool> UploadMediaAsync(string uploadUrl, Stream content, string contentType, CancellationToken ct = default) =>
        Task.FromResult(false);

    public async Task<string?> UploadProofAsync(string roomId, string fileName, Stream content, string contentType, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.CloudinaryCloudName) ||
            string.IsNullOrWhiteSpace(_options.CloudinaryUploadPreset))
        {
            return null;
        }

        var safeRoom = new string(roomId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        var folderBase = string.IsNullOrWhiteSpace(_options.CloudinaryFolder)
            ? "payment_tracker/proofs"
            : _options.CloudinaryFolder.Trim('/');
        var folder = string.IsNullOrWhiteSpace(safeRoom) ? folderBase : $"{folderBase}/{safeRoom}";

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(_options.CloudinaryUploadPreset), "upload_preset");
        form.Add(new StringContent(folder), "folder");

        var fileContent = new StreamContent(content);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(fileContent, "file", string.IsNullOrWhiteSpace(fileName) ? "proof.jpg" : fileName);

        var endpoint = $"https://api.cloudinary.com/v1_1/{Uri.EscapeDataString(_options.CloudinaryCloudName)}/image/upload";
        using var resp = await _http.PostAsync(endpoint, form, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var raw = await resp.Content.ReadAsStringAsync(ct);
        var json = JsonNode.Parse(raw);
        return json?["secure_url"]?.GetValue<string>() ?? json?["url"]?.GetValue<string>();
    }

    public Task<BillingVerifyResult> VerifyPurchaseAsync(BillingVerifyRequest request, CancellationToken ct = default)
    {
        return Task.FromResult(new BillingVerifyResult(
            false,
            null,
            "Server receipt verification requires an online backend. Promos and Campus Licenses can be synced via Firebase Admin Console."));
    }

    public async Task<IReadOnlyList<Entitlement>> GetEntitlementsAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseProjectId))
        {
            return Array.Empty<Entitlement>();
        }

        var token = await EnsureIdTokenAsync(ct);
        if (string.IsNullOrWhiteSpace(token))
        {
            return Array.Empty<Entitlement>();
        }

        var result = new List<Entitlement>();
        var uid = _session.Current.UserId;
        var email = _session.Current.Email.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow.Ticks;

        try
        {
            // Check user-level Firestore grants (/entitlements where userId == uid)
            var queryPayload = new
            {
                structuredQuery = new
                {
                    from = new[] { new { collectionId = "entitlements" } },
                    where = new
                    {
                        fieldFilter = new
                        {
                            field = new { fieldPath = "userId" },
                            op = "EQUAL",
                            value = new { stringValue = uid }
                        }
                    }
                }
            };
            using var entReq = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://firestore.googleapis.com/v1/projects/{_options.FirebaseProjectId}/databases/(default)/documents:runQuery")
            {
                Content = JsonContent.Create(queryPayload)
            };
            entReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var entResp = await _http.SendAsync(entReq, ct);
            if (entResp.IsSuccessStatusCode)
            {
                var root = JsonNode.Parse(await entResp.Content.ReadAsStringAsync(ct));
                if (root is JsonArray rows)
                {
                    foreach (var row in rows)
                    {
                        var doc = row?["document"];
                        var fields = doc?["fields"];
                        if (fields is null) continue;
                        var userId = ReadStringField(fields, "userId");
                        var targetEmail = ReadStringField(fields, "userEmail")?.ToLowerInvariant();
                        if (!string.Equals(userId, uid, StringComparison.Ordinal) &&
                            !string.Equals(targetEmail, email, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var expiresTicks = ReadLongField(fields, "expiresAtTicks");
                        if (expiresTicks.HasValue && expiresTicks.Value <= now) continue;

                        var planStr = ReadStringField(fields, "plan") ?? "ProMonthly";
                        var sourceStr = ReadStringField(fields, "source") ?? "Promo";
                        Enum.TryParse<PlanTier>(planStr, true, out var plan);
                        Enum.TryParse<EntitlementSource>(sourceStr, true, out var source);

                        result.Add(new Entitlement
                        {
                            Id = Path.GetFileName(doc?["name"]?.GetValue<string>() ?? Guid.NewGuid().ToString("D")),
                            Scope = ReadStringField(fields, "scope") ?? "User",
                            Plan = plan,
                            Source = source,
                            ExpiresAt = expiresTicks,
                            LastVerifiedAt = now
                        });
                    }
                }
            }

            // Check Campus / Org email-domain licenses (/orgLicenses)
            if (email.Contains('@'))
            {
                var domain = email[(email.IndexOf('@') + 1)..];
                using var licReq = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"https://firestore.googleapis.com/v1/projects/{_options.FirebaseProjectId}/databases/(default)/documents/orgLicenses");
                licReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var licResp = await _http.SendAsync(licReq, ct);
                if (licResp.IsSuccessStatusCode)
                {
                    var root = JsonNode.Parse(await licResp.Content.ReadAsStringAsync(ct));
                    if (root?["documents"] is JsonArray docs)
                    {
                        foreach (var doc in docs)
                        {
                            var fields = doc?["fields"];
                            if (fields is null) continue;
                            var isActive = ReadBoolField(fields, "isActive");
                            var licDomain = ReadStringField(fields, "emailDomain")?.Trim().TrimStart('@').ToLowerInvariant();
                            if (!isActive || !string.Equals(licDomain, domain, StringComparison.Ordinal)) continue;

                            var expiresTicks = ReadLongField(fields, "expiresAtTicks");
                            if (expiresTicks.HasValue && expiresTicks.Value <= now) continue;

                            result.Add(new Entitlement
                            {
                                Id = "ORG-" + domain.ToUpperInvariant(),
                                Scope = "User",
                                Plan = PlanTier.OrgLicense,
                                Source = EntitlementSource.OrgLicense,
                                OrganizationName = ReadStringField(fields, "organizationName"),
                                ExpiresAt = expiresTicks,
                                LastVerifiedAt = now
                            });
                        }
                    }
                }
            }
        }
        catch
        {
            // Firestore is optional when running without an online database
        }

        return result;
    }

    private async Task<string?> EnsureIdTokenAsync(CancellationToken ct)
    {
        var token = await _session.GetAccessTokenAsync();
        if (!string.IsNullOrWhiteSpace(token)) return token;
        return await TryRefreshIdTokenAsync(ct);
    }

    private async Task<string?> TryRefreshIdTokenAsync(CancellationToken ct)
    {
        var refresh = await _session.GetRefreshTokenAsync();
        if (string.IsNullOrWhiteSpace(refresh)) return null;
        var res = await RefreshTokenAsync(refresh, ct);
        if (!res.Success || string.IsNullOrWhiteSpace(res.AccessToken)) return null;
        await _session.SetCloudSessionAsync(res, _session.Current.ActiveRoomId);
        return res.AccessToken;
    }

    private async Task<(bool EmailVerified, string? DisplayName)> LookupAccountStateAsync(string idToken, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.PostAsJsonAsync(
                $"{IdentityBaseUrl}accounts:lookup?key={Uri.EscapeDataString(_options.FirebaseApiKey)}",
                new { idToken },
                ct);
            if (!resp.IsSuccessStatusCode) return (false, null);
            var json = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
            var first = (json?["users"] as JsonArray)?[0];
            var verified = first?["emailVerified"]?.GetValue<bool>() ?? false;
            var name = first?["displayName"]?.GetValue<string>();
            return (verified, name);
        }
        catch
        {
            return (false, null);
        }
    }

    private async Task TryUpsertFirestoreUserAsync(string uid, string fullName, string email, bool emailVerified, string idToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseProjectId)) return;
        try
        {
            var url = $"https://firestore.googleapis.com/v1/projects/{_options.FirebaseProjectId}/databases/(default)/documents/users/{Uri.EscapeDataString(uid)}" +
                      "?updateMask.fieldPaths=fullName&updateMask.fieldPaths=email&updateMask.fieldPaths=emailVerified&updateMask.fieldPaths=updatedAt";
            var payload = new
            {
                fields = new
                {
                    fullName = new { stringValue = fullName },
                    email = new { stringValue = email },
                    emailVerified = new { booleanValue = emailVerified },
                    updatedAt = new { integerValue = DateTime.UtcNow.Ticks.ToString() }
                }
            };
            using var req = new HttpRequestMessage(HttpMethod.Patch, url)
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", idToken);
            using var _ = await _http.SendAsync(req, ct);
        }
        catch
        {
            // Firestore is optional when online DB is disabled
        }
    }

    private async Task<bool> TryCheckFirestoreSuspendedAsync(string uid, string idToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.FirebaseProjectId)) return false;
        try
        {
            var url = $"https://firestore.googleapis.com/v1/projects/{_options.FirebaseProjectId}/databases/(default)/documents/users/{Uri.EscapeDataString(uid)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", idToken);
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return false;
            var json = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
            return ReadBoolField(json?["fields"], "isSuspended");
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadStringField(JsonNode? fields, string name) =>
        fields?[name]?["stringValue"]?.GetValue<string>();

    private static bool ReadBoolField(JsonNode? fields, string name) =>
        fields?[name]?["booleanValue"]?.GetValue<bool>() ?? false;

    private static long? ReadLongField(JsonNode? fields, string name)
    {
        var raw = fields?[name]?["integerValue"]?.GetValue<string>();
        return long.TryParse(raw, out var val) ? val : null;
    }

    private static string MapFirebaseError(string rawJson)
    {
        try
        {
            var code = JsonNode.Parse(rawJson)?["error"]?["message"]?.GetValue<string>() ?? rawJson;
            return code switch
            {
                var s when s.Contains("EMAIL_EXISTS", StringComparison.OrdinalIgnoreCase) => "An account with this email already exists.",
                var s when s.Contains("INVALID_LOGIN_CREDENTIALS", StringComparison.OrdinalIgnoreCase)
                        || s.Contains("INVALID_PASSWORD", StringComparison.OrdinalIgnoreCase)
                        || s.Contains("EMAIL_NOT_FOUND", StringComparison.OrdinalIgnoreCase) => "Incorrect email or password, or no account exists for this email.",
                var s when s.Contains("USER_DISABLED", StringComparison.OrdinalIgnoreCase) => "This account has been disabled in Firebase.",
                var s when s.Contains("WEAK_PASSWORD", StringComparison.OrdinalIgnoreCase) => "Password is too weak.",
                var s when s.Contains("INVALID_EMAIL", StringComparison.OrdinalIgnoreCase) => "Enter a valid email address.",
                var s when s.Contains("OPERATION_NOT_ALLOWED", StringComparison.OrdinalIgnoreCase) => "Enable Email/Password sign-in in Firebase Console -> Authentication -> Sign-in method.",
                var s when s.Contains("TOO_MANY_ATTEMPTS", StringComparison.OrdinalIgnoreCase) => "Too many attempts. Wait a moment and try again.",
                _ => $"Firebase error: {code}"
            };
        }
        catch
        {
            return "Authentication request failed.";
        }
    }
}
