using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Server.Data;

namespace PaymentTracker.Server.Services;

public sealed record AssistantScopeContext(
    string UserId,
    string UserName,
    string UserEmail,
    string EffectiveOrgId,
    string EffectiveRole,
    IReadOnlyList<string> AllowedRoomIds,
    string PlanLabel,
    int MonthlyLimit,
    int UsedThisMonth,
    long ResetsAtTicks,
    bool IsPaidTier,
    bool IsOrgPooled,
    bool ConsentAccepted);

public sealed record AssistantCallOutcome(
    int StatusCode,
    AssistantAskResponse? Response = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed class LedgerAssistantService
{
    private sealed record CachedAnswer(AssistantAskResponse Response, DateTime ExpiresUtc);
    private sealed record FirestoreWorkspaceSnapshot(
        List<Room> Rooms,
        List<Section> Sections,
        List<Payment> Payments,
        List<Expense> Expenses,
        List<Disbursement> Disbursements,
        List<RosterStudent> Roster);

    private readonly ServerDatabase _db;
    private readonly AssistantOptions _options;
    private readonly ILlmProvider _llm;
    private readonly IEmbeddingProvider _embedder;
    private readonly IFeatureGate _featureGate;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ConcurrentDictionary<string, CachedAnswer> _cache = new(StringComparer.Ordinal);

    public LedgerAssistantService(
        ServerDatabase db,
        IOptions<AssistantOptions> options,
        ILlmProvider llm,
        IEmbeddingProvider embedder,
        IFeatureGate featureGate,
        IHttpClientFactory httpFactory)
    {
        _db = db;
        _options = options.Value;
        _llm = llm;
        _embedder = embedder;
        _featureGate = featureGate;
        _httpFactory = httpFactory;
    }

    public async Task<(int StatusCode, AssistantQuotaInfo Quota, string? ErrorMessage)> GetQuotaAsync(
        ClaimsPrincipal caller,
        string? roomId,
        string? orgId,
        CancellationToken ct = default)
    {
        var (status, ctx, err, disabledReason) = await ResolveAndAuthorizeAsync(caller, roomId, orgId, checkQuota: false, ct);
        if (ctx is null)
        {
            var blocked = new AssistantQuotaInfo(0, _options.FreeMonthlyQueries, NextMonthStartTicks(), "Free", false, err ?? disabledReason, false);
            return (status, blocked, err);
        }

        var enabled = status == 200 && string.IsNullOrWhiteSpace(disabledReason);
        return (200, new AssistantQuotaInfo(
            ctx.UsedThisMonth,
            ctx.MonthlyLimit,
            ctx.ResetsAtTicks,
            ctx.PlanLabel,
            enabled,
            disabledReason,
            ctx.ConsentAccepted), null);
    }

    public async Task<bool> AcceptConsentAsync(ClaimsPrincipal caller, string? orgId, CancellationToken ct = default)
    {
        var (_, ctx, _, _) = await ResolveAndAuthorizeAsync(caller, null, orgId, checkQuota: false, ct);
        var targetOrg = !string.IsNullOrWhiteSpace(ctx?.EffectiveOrgId)
            ? ctx!.EffectiveOrgId
            : $"USER:{JwtTokenService.GetUserId(caller)}";

        if (string.IsNullOrWhiteSpace(targetOrg)) return false;

        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO OrgAssistantConfigs (OrgId, AssistantEnabled, AllowedRoles, ConsentAccepted, UpdatedAt)
            VALUES ($orgId, 1, 'Owner,Collector,Auditor,CoAdmin,PlatformAdmin', 1, $now)
            ON CONFLICT(OrgId) DO UPDATE SET ConsentAccepted = 1, UpdatedAt = excluded.UpdatedAt;
            """;
        cmd.Parameters.AddWithValue("$orgId", targetOrg);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
        await cmd.ExecuteNonQueryAsync(ct);
        return true;
    }

    public async Task<AssistantCallOutcome> AskAsync(ClaimsPrincipal caller, AssistantAskRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Question))
        {
            return new AssistantCallOutcome(400, ErrorCode: "EMPTY_QUESTION", ErrorMessage: "Please enter a question.");
        }

        var (status, ctx, err, disabledReason) = await ResolveAndAuthorizeAsync(caller, req.RoomId, req.OrgId, checkQuota: true, ct);
        if (status != 200 || ctx is null)
        {
            return new AssistantCallOutcome(
                status,
                ErrorCode: status == 429 ? "QUOTA_EXCEEDED" : "FORBIDDEN",
                ErrorMessage: err ?? disabledReason ?? "Ledger Assistant access denied.");
        }

        // Enforce single-room scope on Free tier
        var effectiveRoomIds = ctx.AllowedRoomIds.ToList();
        if (!string.IsNullOrWhiteSpace(req.RoomId))
        {
            effectiveRoomIds = effectiveRoomIds.Where(r => string.Equals(r, req.RoomId, StringComparison.Ordinal)).ToList();
        }
        else if (!ctx.IsPaidTier && effectiveRoomIds.Count > 1)
        {
            effectiveRoomIds = [effectiveRoomIds[0]];
        }
        else if (!req.CrossRoom && !string.IsNullOrWhiteSpace(req.RoomId))
        {
            effectiveRoomIds = effectiveRoomIds.Take(1).ToList();
        }

        var route = ClassifyRoute(req.Question);
        var scopeKey = string.Join(",", effectiveRoomIds.OrderBy(x => x, StringComparer.Ordinal));
        var cacheKey = $"{ctx.UserId}|{ctx.EffectiveOrgId}|{scopeKey}|{req.Question.Trim().ToLowerInvariant()}";
        if (_cache.TryGetValue(cacheKey, out var cached) && cached.ExpiresUtc > DateTime.UtcNow)
        {
            return new AssistantCallOutcome(200, cached.Response with { FromCache = true });
        }

        var fbSnap = await LoadFirestoreWorkspaceAsync(caller, ct);
        var aggregates = await ComputeAggregatesAsync(effectiveRoomIds, fbSnap, ct);
        var citations = new List<AssistantCitation>(aggregates.Citations);
        var contextBuilder = new StringBuilder();
        contextBuilder.AppendLine("=== EXACT DETERMINISTIC LEDGER AGGREGATES ===");
        contextBuilder.AppendLine(aggregates.SummaryText);

        if (route != AssistantRouteType.Aggregate)
        {
            var retrieved = await RetrieveRelevantRowsAsync(req.Question, ctx.EffectiveOrgId, effectiveRoomIds, fbSnap, ct);
            if (retrieved.RowsText.Count > 0)
            {
                contextBuilder.AppendLine();
                contextBuilder.AppendLine("=== RELEVANT MATCHED RECORDS (MINIMIZED PII) ===");
                foreach (var rowLine in retrieved.RowsText)
                {
                    contextBuilder.AppendLine(rowLine);
                }
            }
            foreach (var c in retrieved.Citations)
            {
                if (!citations.Any(x => x.EntityType == c.EntityType && x.Id == c.Id))
                {
                    citations.Add(c);
                }
            }
        }

        var model = ctx.IsPaidTier ? _options.Groq.ProModel : _options.Groq.FreeModel;
        var systemPrompt = """
            You are Ledger Assistant, a grounded financial assistant for a school/organization treasury ledger.
            STRICT GROUNDING RULES:
            1. Use ONLY the exact monetary amounts, counts, folder names, and records provided in the context.
            2. NEVER calculate, estimate, extrapolate, or invent any ₱ amount, student name, or receipt number.
            3. Always format Philippine Peso figures clearly as ₱#,##0.00 using the exact values supplied.
            4. Cite the exact ReceiptNo, Expense, Disbursement, or Folder labels from the supplied context when referencing records.
            5. If the supplied context does not contain enough information to answer, state clearly that those records were not found in the active scope.
            6. Keep responses concise, factual, and easy to read.
            """;

        var userPrompt = $"Caller Scope Role: {ctx.EffectiveRole}\nQuestion: {req.Question.Trim()}\n\n{contextBuilder}";

        LlmCompletionResult llmResult;
        try
        {
            llmResult = await _llm.CompleteAsync(
                systemPrompt,
                userPrompt,
                new LlmCompletionOptions(model, _options.Groq.MaxTokens, _options.Groq.Temperature),
                ct);
        }
        catch (ProviderRateLimitException ex)
        {
            // Never burn user's quota on provider-side 429
            return new AssistantCallOutcome(503, ErrorCode: "PROVIDER_RATE_LIMIT", ErrorMessage: ex.Message);
        }
        catch (Exception)
        {
            return new AssistantCallOutcome(503, ErrorCode: "PROVIDER_UNAVAILABLE", ErrorMessage: "Ledger Assistant is temporarily unavailable. Please try again.");
        }

        var finalCitations = citations.Take(8).ToList();
        var newUsed = ctx.UsedThisMonth + 1;
        var updatedQuota = new AssistantQuotaInfo(
            newUsed,
            ctx.MonthlyLimit,
            ctx.ResetsAtTicks,
            ctx.PlanLabel,
            true,
            null,
            ctx.ConsentAccepted);

        var response = new AssistantAskResponse(
            llmResult.Content,
            finalCitations,
            route.ToString(),
            new AssistantUsage(llmResult.TokensIn, llmResult.TokensOut),
            updatedQuota,
            llmResult.ModelId,
            false);

        await LogQueryAndAuditAsync(ctx, effectiveRoomIds.FirstOrDefault(), req.Question.Trim(), response, ct);

        if (_options.CacheTtlSeconds > 0)
        {
            _cache[cacheKey] = new CachedAnswer(response, DateTime.UtcNow.AddSeconds(_options.CacheTtlSeconds));
        }

        return new AssistantCallOutcome(200, response);
    }

    private async Task<(int StatusCode, AssistantScopeContext? Context, string? ErrorMessage, string? DisabledReason)> ResolveAndAuthorizeAsync(
        ClaimsPrincipal caller,
        string? requestedRoomId,
        string? requestedOrgId,
        bool checkQuota,
        CancellationToken ct)
    {
        var userId = JwtTokenService.GetUserId(caller);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return (401, null, "Authentication required.", "Sign in required.");
        }

        var userName = JwtTokenService.GetUserName(caller) ?? "User";
        var userEmail = JwtTokenService.GetEmail(caller) ?? string.Empty;
        var isPlatformAdmin = JwtTokenService.IsPlatformAdmin(caller);
        var isCoAdmin = JwtTokenService.IsCoAdmin(caller);
        var claimOrgId = caller.FindFirst(AdminTierPolicy.OrgIdClaimType)?.Value ?? string.Empty;

        await using var conn = await _db.OpenConnectionAsync(ct);

        string memberOrgId = claimOrgId;
        string memberRole = isPlatformAdmin ? "PlatformAdmin" : (isCoAdmin ? "CoAdmin" : "Owner");

        await using (var orgMemCmd = conn.CreateCommand())
        {
            orgMemCmd.CommandText = """
                SELECT OrgId, Role, IsSuspended
                FROM OrgMembers
                WHERE (UserId = $uid OR ($email != '' AND LOWER(UserEmail) = LOWER($email)))
                  AND IsDeleted = 0
                LIMIT 1;
                """;
            orgMemCmd.Parameters.AddWithValue("$uid", userId);
            orgMemCmd.Parameters.AddWithValue("$email", userEmail);
            await using var r = await orgMemCmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                if (r.GetInt32(2) == 1 && !isPlatformAdmin)
                {
                    return (403, null, "Your organization membership is suspended.", "Suspended by organization.");
                }
                if (string.IsNullOrWhiteSpace(memberOrgId))
                {
                    memberOrgId = r.GetString(0);
                }
                if (!isPlatformAdmin && !isCoAdmin)
                {
                    memberRole = ((OrgRole)r.GetInt32(1)).ToString();
                }
            }
        }

        var effectiveOrgId = !string.IsNullOrWhiteSpace(requestedOrgId) ? requestedOrgId.Trim() : memberOrgId;
        if (!string.IsNullOrWhiteSpace(requestedOrgId) &&
            !isPlatformAdmin &&
            !string.Equals(memberOrgId, requestedOrgId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return (403, null, "Forbidden: cross-organization access is denied.", "Cross-organization access denied.");
        }

        // Check Co-Admin kill-switch, allowed roles, and consent status
        var configKey = !string.IsNullOrWhiteSpace(effectiveOrgId) ? effectiveOrgId : $"USER:{userId}";
        var assistantEnabled = true;
        var allowedRolesCsv = "Owner,Collector,Auditor,CoAdmin,PlatformAdmin,OfficerApproved";
        var consentAccepted = false;

        await using (var cfgCmd = conn.CreateCommand())
        {
            cfgCmd.CommandText = "SELECT AssistantEnabled, AllowedRoles, ConsentAccepted FROM OrgAssistantConfigs WHERE OrgId = $orgId LIMIT 1;";
            cfgCmd.Parameters.AddWithValue("$orgId", configKey);
            await using var cr = await cfgCmd.ExecuteReaderAsync(ct);
            if (await cr.ReadAsync(ct))
            {
                assistantEnabled = cr.GetInt32(0) == 1;
                allowedRolesCsv = cr.GetString(1);
                consentAccepted = cr.GetInt32(2) == 1;
            }
        }

        // Fallback check on personal consent if user belongs to an org whose consent wasn't recorded yet
        if (!consentAccepted && !string.Equals(configKey, $"USER:{userId}", StringComparison.Ordinal))
        {
            await using var uCfg = conn.CreateCommand();
            uCfg.CommandText = "SELECT ConsentAccepted FROM OrgAssistantConfigs WHERE OrgId = $id LIMIT 1;";
            uCfg.Parameters.AddWithValue("$id", $"USER:{userId}");
            var scalar = await uCfg.ExecuteScalarAsync(ct);
            if (scalar is not null && scalar != DBNull.Value)
            {
                consentAccepted = Convert.ToInt64(scalar) == 1;
            }
        }

        if (!assistantEnabled)
        {
            return (403, null, "Ledger Assistant has been disabled by your organization admin.", "Disabled by your org");
        }

        // Resolve room-level membership & strict tenant isolation
        var candidateRooms = new List<(string RoomId, string RoomOrgId, RoomRole Role)>();
        await using (var roomCmd = conn.CreateCommand())
        {
            roomCmd.CommandText = """
                SELECT r.Id, r.OwnerUserId, r.RoomJson, rm.Role, rm.Status
                FROM Rooms r
                LEFT JOIN RoomMembers rm ON rm.RoomId = r.Id AND rm.UserId = $uid AND rm.IsDeleted = 0
                WHERE r.IsDeleted = 0;
                """;
            roomCmd.Parameters.AddWithValue("$uid", userId);
            await using var rr = await roomCmd.ExecuteReaderAsync(ct);
            while (await rr.ReadAsync(ct))
            {
                var rId = rr.GetString(0);
                var ownerUid = rr.GetString(1);
                var roomJson = rr.GetString(2);
                var hasMember = !rr.IsDBNull(3);
                var memRole = hasMember ? (RoomRole)rr.GetInt32(3) : RoomRole.Collector;
                var memStatus = !rr.IsDBNull(4) ? (MemberStatus)rr.GetInt32(4) : MemberStatus.Active;

                string roomOrgId = string.Empty;
                try
                {
                    var parsedRoom = JsonSerializer.Deserialize<Room>(roomJson);
                    roomOrgId = parsedRoom?.OrgId ?? string.Empty;
                }
                catch { }

                var userInRoom = string.Equals(ownerUid, userId, StringComparison.Ordinal) ||
                                 (hasMember && memStatus == MemberStatus.Active);
                var adminInOrg = (isPlatformAdmin && (string.IsNullOrWhiteSpace(effectiveOrgId) || string.Equals(roomOrgId, effectiveOrgId, StringComparison.OrdinalIgnoreCase))) ||
                                 (isCoAdmin && !string.IsNullOrWhiteSpace(effectiveOrgId) && string.Equals(roomOrgId, effectiveOrgId, StringComparison.OrdinalIgnoreCase));

                if (!userInRoom && !adminInOrg) continue;

                // Enforce strict org boundary when room belongs to a specific org
                if (!isPlatformAdmin &&
                    !string.IsNullOrWhiteSpace(roomOrgId) &&
                    !string.Equals(roomOrgId, effectiveOrgId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var effectiveRoomRole = string.Equals(ownerUid, userId, StringComparison.Ordinal)
                    ? RoomRole.Owner
                    : (hasMember ? memRole : RoomRole.Auditor);
                candidateRooms.Add((rId, roomOrgId, effectiveRoomRole));
            }
        }

        // Include Firebase userWorkspaces rooms when authenticated with a Firebase ID token
        var fbWorkspace = await LoadFirestoreWorkspaceAsync(caller, ct);
        if (fbWorkspace is not null)
        {
            foreach (var fbRoom in fbWorkspace.Rooms.Where(r => !r.IsDeleted))
            {
                if (candidateRooms.Any(c => string.Equals(c.RoomId, fbRoom.Id, StringComparison.Ordinal))) continue;
                var rOrg = fbRoom.OrgId ?? string.Empty;
                if (!isPlatformAdmin && !string.IsNullOrWhiteSpace(rOrg) && !string.Equals(rOrg, effectiveOrgId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                candidateRooms.Add((fbRoom.Id, rOrg, RoomRole.Owner));
            }
        }

        if (!string.IsNullOrWhiteSpace(requestedRoomId))
        {
            var match = candidateRooms.FirstOrDefault(x => string.Equals(x.RoomId, requestedRoomId.Trim(), StringComparison.Ordinal));
            if (string.IsNullOrEmpty(match.RoomId))
            {
                return (403, null, "Forbidden: you do not have access to this room.", "Room access denied.");
            }
            if (!isPlatformAdmin && !isCoAdmin)
            {
                memberRole = match.Role.ToString();
            }
        }
        else if (!isPlatformAdmin && !isCoAdmin && candidateRooms.Count > 0)
        {
            // Keep most permissive room role unless user is Auditor across all rooms
            memberRole = candidateRooms.All(x => x.Role == RoomRole.Auditor)
                ? nameof(RoomRole.Auditor)
                : candidateRooms[0].Role.ToString();
        }

        if (!isPlatformAdmin && !string.IsNullOrWhiteSpace(allowedRolesCsv))
        {
            var allowedSet = allowedRolesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!allowedSet.Any(r => string.Equals(r, memberRole, StringComparison.OrdinalIgnoreCase) ||
                                     (memberRole == "OfficerApproved" && r.Equals("Collector", StringComparison.OrdinalIgnoreCase))))
            {
                return (403, null, "Your role is not permitted to use Ledger Assistant in this organization.", "Role not permitted");
            }
        }

        // Load Entitlements & determine Plan Tier + Monthly Limit
        var entitlements = await LoadEntitlementsAsync(conn, userId, ct);
        if (!string.IsNullOrWhiteSpace(effectiveOrgId))
        {
            await using var orgCmd = conn.CreateCommand();
            orgCmd.CommandText = "SELECT LicenseStatus, Name FROM Orgs WHERE Id = $id AND IsDeleted = 0 LIMIT 1;";
            orgCmd.Parameters.AddWithValue("$id", effectiveOrgId);
            await using var or = await orgCmd.ExecuteReaderAsync(ct);
            if (await or.ReadAsync(ct) && (OrgLicenseStatus)or.GetInt32(0) == OrgLicenseStatus.Active)
            {
                entitlements.Add(new Entitlement
                {
                    Scope = $"Org:{effectiveOrgId}",
                    Plan = PlanTier.OrgLicense,
                    OrganizationName = or.GetString(1),
                    Source = EntitlementSource.OrgLicense
                });
            }
        }

        var nowUtc = DateTime.UtcNow;
        var monthStartTicks = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
        var resetsAtTicks = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1).Ticks;

        var hasOrgLicense = entitlements.Any(e => e.IsActive(nowUtc.Ticks) && e.Plan == PlanTier.OrgLicense) || isPlatformAdmin;
        Room? targetRoomObj = !string.IsNullOrWhiteSpace(requestedRoomId) ? new Room { Id = requestedRoomId!, IsLocalWorkspace = false } : null;
        var hasPro = _featureGate.HasProForRoom(entitlements, targetRoomObj) ||
                     entitlements.Any(e => e.IsActive(nowUtc.Ticks) && e.Plan == PlanTier.RoomPro);

        var planLabel = hasOrgLicense ? "Campus / Org License" : (hasPro ? "Pro" : "Free");
        var limit = hasOrgLicense
            ? _options.OrgMonthlyQueries
            : (hasPro ? _options.ProMonthlyQueries : _options.FreeMonthlyQueries);

        int usedThisMonth;
        await using (var qCmd = conn.CreateCommand())
        {
            if (hasOrgLicense && !string.IsNullOrWhiteSpace(effectiveOrgId))
            {
                qCmd.CommandText = "SELECT COUNT(1) FROM AssistantQueryLogs WHERE OrgId = $orgId AND CreatedAt >= $start;";
                qCmd.Parameters.AddWithValue("$orgId", effectiveOrgId);
            }
            else
            {
                qCmd.CommandText = "SELECT COUNT(1) FROM AssistantQueryLogs WHERE UserId = $uid AND CreatedAt >= $start;";
                qCmd.Parameters.AddWithValue("$uid", userId);
            }
            qCmd.Parameters.AddWithValue("$start", monthStartTicks);
            usedThisMonth = Convert.ToInt32(await qCmd.ExecuteScalarAsync(ct));
        }

        if (checkQuota)
        {
            if (usedThisMonth >= limit)
            {
                return (429, null, $"Monthly Ledger Assistant limit ({limit}) reached for your {planLabel} plan. Upgrade for higher capacity.", "Quota reached — upgrade to continue");
            }
            var gateRes = _featureGate.Check(Feature.LedgerAssistant, entitlements, targetRoomObj, usedThisMonth);
            if (!gateRes.IsAllowed)
            {
                return (429, null, gateRes.Message ?? "Monthly quota exceeded.", "Quota reached — upgrade to continue");
            }
        }

        var context = new AssistantScopeContext(
            userId,
            userName,
            userEmail,
            effectiveOrgId,
            memberRole,
            candidateRooms.Select(r => r.RoomId).ToList(),
            planLabel,
            limit,
            usedThisMonth,
            resetsAtTicks,
            hasOrgLicense || hasPro,
            hasOrgLicense && !string.IsNullOrWhiteSpace(effectiveOrgId),
            consentAccepted);

        return (200, context, null, null);
    }

    private async Task<List<Entitlement>> LoadEntitlementsAsync(SqliteConnection conn, string userId, CancellationToken ct)
    {
        var list = new List<Entitlement>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Scope, Plan, HasRemoveAds, OrganizationName, Source, ExpiresAt, LastVerifiedAt
            FROM Entitlements
            WHERE UserId = $uid;
            """;
        cmd.Parameters.AddWithValue("$uid", userId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new Entitlement
            {
                Id = r.GetString(0),
                Scope = r.GetString(1),
                Plan = (PlanTier)r.GetInt32(2),
                HasRemoveAds = r.GetInt32(3) == 1,
                OrganizationName = r.IsDBNull(4) ? null : r.GetString(4),
                Source = (EntitlementSource)r.GetInt32(5),
                ExpiresAt = r.IsDBNull(6) ? null : r.GetInt64(6),
                LastVerifiedAt = r.GetInt64(7)
            });
        }
        return list;
    }

    private static AssistantRouteType ClassifyRoute(string question)
    {
        var q = question.ToLowerInvariant();
        string[] aggTerms = ["how much", "total", "sum", "balance", "net", "gross", "count", "many", "variance", "average", "collected", "expenses", "refunds"];
        string[] searchTerms = ["who", "owes", "unpaid", "receipt", "find", "show", "list", "which", "missing", "over", "policy", "student", "when"];

        var hasAgg = aggTerms.Any(q.Contains);
        var hasSearch = searchTerms.Any(q.Contains);

        if (hasAgg && !hasSearch) return AssistantRouteType.Aggregate;
        if (hasSearch && !hasAgg) return AssistantRouteType.Search;
        return AssistantRouteType.Hybrid;
    }

    private async Task<(string SummaryText, List<AssistantCitation> Citations)> ComputeAggregatesAsync(
        IReadOnlyList<string> roomIds,
        FirestoreWorkspaceSnapshot? fbSnap,
        CancellationToken ct)
    {
        if (roomIds.Count == 0 && (fbSnap is null || fbSnap.Rooms.Count == 0))
        {
            return ("No synced rooms found in your active scope. Total collections: ₱0.00.", []);
        }

        await using var conn = await _db.OpenConnectionAsync(ct);
        var roomNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var sections = new List<Section>();
        var payments = new List<Payment>();
        var expenses = new List<Expense>();
        var disbursements = new List<Disbursement>();
        var roster = new List<RosterStudent>();

        if (roomIds.Count > 0)
        {
            var roomParams = string.Join(",", roomIds.Select((_, idx) => $"$r{idx}"));
            await using (var rCmd = conn.CreateCommand())
            {
                rCmd.CommandText = $"SELECT Id, RoomJson FROM Rooms WHERE Id IN ({roomParams}) AND IsDeleted = 0;";
                for (var i = 0; i < roomIds.Count; i++) rCmd.Parameters.AddWithValue($"$r{i}", roomIds[i]);
                await using var rr = await rCmd.ExecuteReaderAsync(ct);
                while (await rr.ReadAsync(ct))
                {
                    try
                    {
                        var rm = JsonSerializer.Deserialize<Room>(rr.GetString(1));
                        if (rm is not null) roomNames[rm.Id] = rm.Name;
                    }
                    catch { }
                }
            }

            await using (var recCmd = conn.CreateCommand())
            {
                recCmd.CommandText = $"SELECT EntityType, PayloadJson FROM RoomRecords WHERE RoomId IN ({roomParams}) AND IsDeleted = 0;";
                for (var i = 0; i < roomIds.Count; i++) recCmd.Parameters.AddWithValue($"$r{i}", roomIds[i]);
                await using var rr = await recCmd.ExecuteReaderAsync(ct);
                while (await rr.ReadAsync(ct))
                {
                    var type = rr.GetString(0);
                    var json = rr.GetString(1);
                    try
                    {
                        switch (type)
                        {
                            case "Section":
                                if (JsonSerializer.Deserialize<Section>(json) is { } s) sections.Add(s);
                                break;
                            case "Payment":
                                if (JsonSerializer.Deserialize<Payment>(json) is { } p) payments.Add(p);
                                break;
                            case "Expense":
                                if (JsonSerializer.Deserialize<Expense>(json) is { } e) expenses.Add(e);
                                break;
                            case "Disbursement":
                                if (JsonSerializer.Deserialize<Disbursement>(json) is { } d) disbursements.Add(d);
                                break;
                            case "RosterStudent":
                                if (JsonSerializer.Deserialize<RosterStudent>(json) is { } rs) roster.Add(rs);
                                break;
                        }
                    }
                    catch { }
                }
            }
        }

        if (fbSnap is not null)
        {
            var roomFilter = roomIds.Count > 0 ? roomIds.ToHashSet(StringComparer.Ordinal) : null;
            foreach (var rm in fbSnap.Rooms.Where(r => !r.IsDeleted && (roomFilter is null || roomFilter.Contains(r.Id))))
            {
                roomNames.TryAdd(rm.Id, rm.Name);
            }
            foreach (var s in fbSnap.Sections.Where(x => !x.IsDeleted && (roomFilter is null || roomFilter.Contains(x.RoomId))))
            {
                if (!sections.Any(y => y.Id == s.Id)) sections.Add(s);
            }
            foreach (var p in fbSnap.Payments.Where(x => !x.IsDeleted && (roomFilter is null || roomFilter.Contains(x.RoomId))))
            {
                if (!payments.Any(y => y.Id == p.Id)) payments.Add(p);
            }
            foreach (var e in fbSnap.Expenses.Where(x => !x.IsDeleted && (roomFilter is null || roomFilter.Contains(x.RoomId))))
            {
                if (!expenses.Any(y => y.Id == e.Id)) expenses.Add(e);
            }
            foreach (var d in fbSnap.Disbursements.Where(x => !x.IsDeleted && (roomFilter is null || roomFilter.Contains(x.RoomId))))
            {
                if (!disbursements.Any(y => y.Id == d.Id)) disbursements.Add(d);
            }
            foreach (var r in fbSnap.Roster.Where(x => !x.IsDeleted && (roomFilter is null || roomFilter.Contains(x.RoomId))))
            {
                if (!roster.Any(y => y.Id == r.Id)) roster.Add(r);
            }
        }

        var activePays = payments.Where(p => !p.IsDeleted && !p.IsVoided).ToList();
        var voidedPays = payments.Where(p => !p.IsDeleted && p.IsVoided).ToList();
        var activeExps = expenses.Where(e => !e.IsDeleted && !e.IsVoided).ToList();
        var activeDisbs = disbursements.Where(d => !d.IsDeleted && !d.IsVoided).ToList();

        var gross = activePays.Sum(p => p.Amount);
        var expTotal = activeExps.Sum(e => e.Amount);
        var disbTotal = activeDisbs.Sum(d => d.Amount);
        var refundTotal = activeDisbs.Where(d => d.Type == DisbursementType.Refund).Sum(d => d.Amount);
        var net = gross - expTotal - disbTotal;

        var sb = new StringBuilder();
        sb.AppendLine($"Rooms in scope ({roomIds.Count}): {string.Join(", ", roomIds.Select(id => roomNames.TryGetValue(id, out var n) ? n : id))}");
        sb.AppendLine($"Gross Collected: {CurrencyFormatter.FormatPhp(gross)} across {activePays.Count} active receipt(s) ({voidedPays.Count} voided)");
        sb.AppendLine($"Total Expenses: {CurrencyFormatter.FormatPhp(expTotal)} across {activeExps.Count} expense(s)");
        sb.AppendLine($"Total Disbursements / Releases: {CurrencyFormatter.FormatPhp(disbTotal)} across {activeDisbs.Count} record(s) (Refunds subtotal: {CurrencyFormatter.FormatPhp(refundTotal)})");
        sb.AppendLine($"Net Fund Balance: {CurrencyFormatter.FormatPhp(net)}");

        if (sections.Count > 0)
        {
            sb.AppendLine("Folder breakdown:");
            foreach (var sec in sections.Where(s => !s.IsDeleted).Take(12))
            {
                var secPays = activePays.Where(p => p.SectionId == sec.Id).ToList();
                var secExps = activeExps.Where(e => e.SectionId == sec.Id).ToList();
                var secDisbs = activeDisbs.Where(d => d.SectionId == sec.Id).ToList();
                var secRoster = roster.Where(r => r.SectionId == sec.Id && !r.IsDeleted).ToList();
                var unpaid = secRoster.Where(r => !secPays.Any(p =>
                    (!string.IsNullOrWhiteSpace(r.StudentNumber) && string.Equals(p.StudentNumber, r.StudentNumber, StringComparison.OrdinalIgnoreCase)) ||
                    (string.Equals(p.FirstName, r.FirstName, StringComparison.OrdinalIgnoreCase) && string.Equals(p.LastName, r.LastName, StringComparison.OrdinalIgnoreCase)))).ToList();

                sb.AppendLine($"- Folder '{sec.Name}': Collected {CurrencyFormatter.FormatPhp(secPays.Sum(p => p.Amount))} ({secPays.Count} receipts), Expenses {CurrencyFormatter.FormatPhp(secExps.Sum(e => e.Amount))}, Releases {CurrencyFormatter.FormatPhp(secDisbs.Sum(d => d.Amount))}, Roster {secRoster.Count}, Unpaid {unpaid.Count}");
            }
        }

        var topPurposes = activePays
            .GroupBy(p => string.IsNullOrWhiteSpace(p.Purpose) ? "General Fee" : p.Purpose.Trim())
            .Select(g => new { Purpose = g.Key, Total = g.Sum(x => x.Amount), Count = g.Count() })
            .OrderByDescending(g => g.Total)
            .Take(5)
            .ToList();
        if (topPurposes.Count > 0)
        {
            sb.AppendLine("Top Purposes / Categories:");
            foreach (var tp in topPurposes)
            {
                sb.AppendLine($"- {tp.Purpose}: {CurrencyFormatter.FormatPhp(tp.Total)} ({tp.Count} receipt(s))");
            }
        }

        if (activeDisbs.Count > 0)
        {
            sb.AppendLine("Recent Disbursements & Refunds:");
            foreach (var d in activeDisbs.OrderByDescending(x => x.CreatedAt).Take(10))
            {
                var dateStr = new DateTime(d.CreatedAt, DateTimeKind.Utc).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                sb.AppendLine($"- [{d.Type}] {CurrencyFormatter.FormatPhp(d.Amount)} to {d.PayeeName} on {dateStr} | Folder: {d.SectionName} | Reason: {d.Reason} | RefPayment: {d.LinkedPaymentId}");
            }
        }

        var citations = new List<AssistantCitation>();
        foreach (var p in activePays.OrderByDescending(x => x.CreatedAt).Take(4))
        {
            citations.Add(new AssistantCitation("Payment", p.Id, $"{p.ReceiptNo} ({CurrencyFormatter.FormatPhp(p.Amount)})", p.RoomId, p.SectionId));
        }
        foreach (var s in sections.Where(s => !s.IsDeleted).Take(2))
        {
            citations.Add(new AssistantCitation("Section", s.Id, $"Folder: {s.Name}", s.RoomId, s.Id));
        }

        return (sb.ToString(), citations);
    }

    private async Task<(List<string> RowsText, List<AssistantCitation> Citations)> RetrieveRelevantRowsAsync(
        string question,
        string effectiveOrgId,
        IReadOnlyList<string> roomIds,
        FirestoreWorkspaceSnapshot? fbSnap,
        CancellationToken ct)
    {
        if (roomIds.Count == 0 && (fbSnap is null || fbSnap.Rooms.Count == 0)) return ([], []);

        float[] qVec = Array.Empty<float>();
        try
        {
            qVec = await _embedder.EmbedAsync(question, ct);
        }
        catch { }

        var scored = new List<(double Score, string RoomId, string SectionId, string EntityType, string EntityId, string Label, string ContentText)>();
        var qTerms = question.ToLowerInvariant()
            .Split([' ', '?', '.', ',', '!', ':', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .ToArray();

        if (roomIds.Count > 0)
        {
            await using var conn = await _db.OpenConnectionAsync(ct);
            var roomParams = string.Join(",", roomIds.Select((_, idx) => $"$r{idx}"));
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT RoomId, SectionId, EntityType, EntityId, Label, ContentText, VectorJson FROM AssistantVectors WHERE RoomId IN ({roomParams});";
            for (var i = 0; i < roomIds.Count; i++) cmd.Parameters.AddWithValue($"$r{i}", roomIds[i]);

            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var rId = r.GetString(0);
                var sId = r.GetString(1);
                var type = r.GetString(2);
                var eId = r.GetString(3);
                var label = r.GetString(4);
                var text = r.GetString(5);
                var vecJson = r.GetString(6);

                double score = 0;
                if (qVec.Length > 0 && !string.IsNullOrWhiteSpace(vecJson) && vecJson != "[]")
                {
                    try
                    {
                        var rowVec = JsonSerializer.Deserialize<float[]>(vecJson);
                        if (rowVec is not null && rowVec.Length == qVec.Length)
                        {
                            score += CosineSimilarity(qVec, rowVec);
                        }
                    }
                    catch { }
                }

                var lower = text.ToLowerInvariant();
                foreach (var term in qTerms)
                {
                    if (lower.Contains(term)) score += 0.25;
                }
                scored.Add((score, rId, sId, type, eId, label, text));
            }
        }

        if (scored.Count == 0 && fbSnap is not null)
        {
            var roomFilter = roomIds.Count > 0 ? roomIds.ToHashSet(StringComparer.Ordinal) : null;
            foreach (var p in fbSnap.Payments.Where(x => !x.IsDeleted && (roomFilter is null || roomFilter.Contains(x.RoomId))))
            {
                var text = $"Payment {p.ReceiptNo} | Folder {p.SectionName} | Purpose {p.Purpose} | Amount {CurrencyFormatter.FormatPhp(p.Amount)} | Mode {p.PaymentMode} | Status {p.Status}";
                var lower = text.ToLowerInvariant();
                var score = qTerms.Sum(t => lower.Contains(t) ? 0.25 : 0.0) + 0.05;
                scored.Add((score, p.RoomId, p.SectionId, "Payment", p.Id, $"{p.ReceiptNo} ({CurrencyFormatter.FormatPhp(p.Amount)})", text));
            }
            foreach (var s in fbSnap.Sections.Where(x => !x.IsDeleted && (roomFilter is null || roomFilter.Contains(x.RoomId))))
            {
                var text = $"Folder {s.Name} | Description {s.Description} | TargetFee {CurrencyFormatter.FormatPhp(s.TargetFeeAmount)}";
                var lower = text.ToLowerInvariant();
                var score = qTerms.Sum(t => lower.Contains(t) ? 0.25 : 0.0) + 0.05;
                scored.Add((score, s.RoomId, s.Id, "Section", s.Id, $"Folder: {s.Name}", text));
            }
        }

        var top = scored.OrderByDescending(x => x.Score).Take(Math.Max(1, _options.TopK)).ToList();
        var rowsText = top.Select(t => $"[{t.EntityType} {t.Label}] {t.ContentText}").ToList();
        var cites = top.Select(t => new AssistantCitation(t.EntityType, t.EntityId, t.Label, t.RoomId, string.IsNullOrWhiteSpace(t.SectionId) ? null : t.SectionId)).ToList();
        return (rowsText, cites);
    }

    private async Task LogQueryAndAuditAsync(
        AssistantScopeContext ctx,
        string? roomId,
        string question,
        AssistantAskResponse response,
        CancellationToken ct)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var logId = "AST-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var preview = response.Answer.Length > 240 ? response.Answer[..240] : response.Answer;
        var rowsCited = string.Join(",", response.Citations.Select(c => $"{c.EntityType}:{c.Id}"));
        var now = DateTime.UtcNow.Ticks;

        await using (var ins = conn.CreateCommand())
        {
            ins.CommandText = """
                INSERT INTO AssistantQueryLogs (Id, OrgId, UserId, RoomId, Question, AnswerPreview, RouteType, RowsCited, TokensIn, TokensOut, ModelId, CreatedAt)
                VALUES ($id, $orgId, $uid, $rid, $q, $ans, $route, $cited, $tin, $tout, $model, $now);
                """;
            ins.Parameters.AddWithValue("$id", logId);
            ins.Parameters.AddWithValue("$orgId", string.IsNullOrWhiteSpace(ctx.EffectiveOrgId) ? DBNull.Value : ctx.EffectiveOrgId);
            ins.Parameters.AddWithValue("$uid", ctx.UserId);
            ins.Parameters.AddWithValue("$rid", string.IsNullOrWhiteSpace(roomId) ? DBNull.Value : roomId);
            ins.Parameters.AddWithValue("$q", question);
            ins.Parameters.AddWithValue("$ans", preview);
            ins.Parameters.AddWithValue("$route", response.Route);
            ins.Parameters.AddWithValue("$cited", rowsCited);
            ins.Parameters.AddWithValue("$tin", response.Usage.TokensIn);
            ins.Parameters.AddWithValue("$tout", response.Usage.TokensOut);
            ins.Parameters.AddWithValue("$model", response.ModelId);
            ins.Parameters.AddWithValue("$now", now);
            await ins.ExecuteNonQueryAsync(ct);
        }

        // Write immutable Change History Read entry
        await using (var seqCmd = conn.CreateCommand())
        {
            seqCmd.CommandText = "SELECT COALESCE(MAX(Seq), 0) FROM ChangeLogs;";
            var lastSeq = Convert.ToInt64(await seqCmd.ExecuteScalarAsync(ct));
            var prevHash = "GENESIS";
            if (lastSeq > 0)
            {
                await using var hCmd = conn.CreateCommand();
                hCmd.CommandText = "SELECT RowHash FROM ChangeLogs WHERE Seq = $seq LIMIT 1;";
                hCmd.Parameters.AddWithValue("$seq", lastSeq);
                prevHash = (await hCmd.ExecuteScalarAsync(ct) as string) ?? "GENESIS";
            }

            var seq = lastSeq + 1;
            var chgId = "CHG-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
            var afterJson = JsonSerializer.Serialize(new { Question = question, response.Route, RowsCited = rowsCited });
            var rowHash = RoomSecurityService.Sha256Hex($"{chgId}|{seq}|LedgerAssistant|{logId}|Read||{afterJson}|Question,RowsCited|{ctx.UserName}|{ctx.EffectiveRole}|{now}|{prevHash}");

            await using var chg = conn.CreateCommand();
            chg.CommandText = """
                INSERT INTO ChangeLogs (Id, Seq, OrgId, RoomId, EntityType, EntityId, Operation, BeforeJson, AfterJson, ChangedFields, ActorUserId, ActorName, ActorRole, Reason, PrevHash, RowHash, CreatedAt)
                VALUES ($id, $seq, $orgId, $rid, 'LedgerAssistant', $eid, 'Read', '', $after, 'Question,RowsCited', $aid, $aname, $arole, 'RAG assistant query', $prev, $hash, $now);
                """;
            chg.Parameters.AddWithValue("$id", chgId);
            chg.Parameters.AddWithValue("$seq", seq);
            chg.Parameters.AddWithValue("$orgId", string.IsNullOrWhiteSpace(ctx.EffectiveOrgId) ? DBNull.Value : ctx.EffectiveOrgId);
            chg.Parameters.AddWithValue("$rid", string.IsNullOrWhiteSpace(roomId) ? DBNull.Value : roomId);
            chg.Parameters.AddWithValue("$eid", logId);
            chg.Parameters.AddWithValue("$after", afterJson);
            chg.Parameters.AddWithValue("$aid", ctx.UserId);
            chg.Parameters.AddWithValue("$aname", ctx.UserName);
            chg.Parameters.AddWithValue("$arole", ctx.EffectiveRole);
            chg.Parameters.AddWithValue("$prev", prevHash);
            chg.Parameters.AddWithValue("$hash", rowHash);
            chg.Parameters.AddWithValue("$now", now);
            await chg.ExecuteNonQueryAsync(ct);
        }
    }

    private async Task<FirestoreWorkspaceSnapshot?> LoadFirestoreWorkspaceAsync(ClaimsPrincipal caller, CancellationToken ct)
    {
        var fbToken = caller.FindFirstValue("firebase_id_token");
        var uid = JwtTokenService.GetUserId(caller);
        var projectId = DotEnvLoader.Get("FIREBASE_PROJECT_ID");
        if (string.IsNullOrWhiteSpace(fbToken) || string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(projectId))
        {
            return null;
        }

        var snap = new FirestoreWorkspaceSnapshot([], [], [], [], [], []);
        try
        {
            var client = _httpFactory.CreateClient();
            var url = $"https://firestore.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/databases/(default)/documents/userWorkspaces/{Uri.EscapeDataString(uid)}/items?pageSize=300";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", fbToken);
            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return snap;

            var raw = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("documents", out var docs) || docs.ValueKind != JsonValueKind.Array)
            {
                return snap;
            }

            foreach (var d in docs.EnumerateArray())
            {
                if (!d.TryGetProperty("fields", out var fields)) continue;
                var type = fields.TryGetProperty("entityType", out var et) && et.TryGetProperty("stringValue", out var ets) ? ets.GetString() : null;
                var json = fields.TryGetProperty("payloadJson", out var pj) && pj.TryGetProperty("stringValue", out var pjs) ? pjs.GetString() : null;
                if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(json)) continue;

                try
                {
                    switch (type)
                    {
                        case "Room":
                            if (JsonSerializer.Deserialize<Room>(json) is { } r) snap.Rooms.Add(r);
                            break;
                        case "Section":
                            if (JsonSerializer.Deserialize<Section>(json) is { } s) snap.Sections.Add(s);
                            break;
                        case "Payment":
                            if (JsonSerializer.Deserialize<Payment>(json) is { } p) snap.Payments.Add(p);
                            break;
                        case "Expense":
                            if (JsonSerializer.Deserialize<Expense>(json) is { } e) snap.Expenses.Add(e);
                            break;
                        case "Disbursement":
                            if (JsonSerializer.Deserialize<Disbursement>(json) is { } db) snap.Disbursements.Add(db);
                            break;
                        case "RosterStudent":
                            if (JsonSerializer.Deserialize<RosterStudent>(json) is { } rs) snap.Roster.Add(rs);
                            break;
                    }
                }
                catch { }
            }
        }
        catch
        {
            // Keep partial/empty snapshot
        }

        return snap;
    }

    private static double CosineSimilarity(float[] a, float[] b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        return (normA > 0 && normB > 0) ? dot / (Math.Sqrt(normA) * Math.Sqrt(normB)) : 0;
    }

    private static long NextMonthStartTicks()
    {
        var now = DateTime.UtcNow;
        return new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1).Ticks;
    }
}
