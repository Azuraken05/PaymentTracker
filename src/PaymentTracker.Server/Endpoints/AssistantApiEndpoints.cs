using System.Security.Claims;
using System.Text.Json;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Server.Data;
using PaymentTracker.Server.Services;

namespace PaymentTracker.Server.Endpoints;

public static class AssistantApiEndpoints
{
    public static void MapAssistantEndpoints(this WebApplication app)
    {
        app.MapGet("/assistant/quota", async (
            string? roomId,
            string? orgId,
            ClaimsPrincipal caller,
            LedgerAssistantService assistant,
            CancellationToken ct) =>
        {
            var (status, quota, err) = await assistant.GetQuotaAsync(caller, roomId, orgId, ct);
            if (status == 401) return Results.Unauthorized();
            return Results.Ok(quota);
        }).RequireAuthorization();

        app.MapPost("/assistant/consent", async (
            string? orgId,
            ClaimsPrincipal caller,
            LedgerAssistantService assistant,
            CancellationToken ct) =>
        {
            var ok = await assistant.AcceptConsentAsync(caller, orgId, ct);
            return ok ? Results.Ok(new { accepted = true }) : Results.BadRequest(new { message = "Could not record consent." });
        }).RequireAuthorization();

        app.MapPost("/assistant/ask", async (
            AssistantAskRequest req,
            ClaimsPrincipal caller,
            LedgerAssistantService assistant,
            CancellationToken ct) =>
        {
            var outcome = await assistant.AskAsync(caller, req, ct);
            if (outcome.StatusCode == 200 && outcome.Response is not null)
            {
                return Results.Ok(outcome.Response);
            }

            return Results.Json(
                new { code = outcome.ErrorCode ?? "ASSISTANT_ERROR", message = outcome.ErrorMessage ?? "Request rejected." },
                statusCode: outcome.StatusCode);
        }).RequireAuthorization();

        app.MapGet("/orgs/{orgId}/assistant-settings", async (
            string orgId,
            ClaimsPrincipal caller,
            ServerDatabase db,
            CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId))
            {
                return Results.Json(new { message = "Forbidden: scoped to authorized organization admins." }, statusCode: 403);
            }

            await using var conn = await db.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT AssistantEnabled, AllowedRoles, ConsentAccepted FROM OrgAssistantConfigs WHERE OrgId = $orgId LIMIT 1;";
            cmd.Parameters.AddWithValue("$orgId", orgId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct))
            {
                return Results.Ok(new OrgAssistantSettingsDto(true, "Owner,Collector,Auditor,CoAdmin,PlatformAdmin", false));
            }
            return Results.Ok(new OrgAssistantSettingsDto(r.GetInt32(0) == 1, r.GetString(1), r.GetInt32(2) == 1));
        }).RequireAuthorization();

        app.MapPut("/orgs/{orgId}/assistant-settings", async (
            string orgId,
            OrgAssistantSettingsDto dto,
            ClaimsPrincipal caller,
            ServerDatabase db,
            CancellationToken ct) =>
        {
            if (!JwtTokenService.CanAccessOrg(caller, orgId))
            {
                return Results.Json(new { message = "Forbidden: scoped to authorized organization admins." }, statusCode: 403);
            }

            await using var conn = await _openAndSaveAsync(connRef: db, orgId, dto, caller, ct);
            return Results.Ok(dto);
        }).RequireAuthorization();
    }

    private static async Task<Microsoft.Data.Sqlite.SqliteConnection> _openAndSaveAsync(
        ServerDatabase connRef,
        string orgId,
        OrgAssistantSettingsDto dto,
        ClaimsPrincipal caller,
        CancellationToken ct)
    {
        var conn = await connRef.OpenConnectionAsync(ct);
        var now = DateTime.UtcNow.Ticks;
        var allowedRoles = string.IsNullOrWhiteSpace(dto.AllowedRoles)
            ? "Owner,Collector,Auditor,CoAdmin,PlatformAdmin"
            : dto.AllowedRoles.Trim();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO OrgAssistantConfigs (OrgId, AssistantEnabled, AllowedRoles, ConsentAccepted, UpdatedAt)
                VALUES ($orgId, $enabled, $roles, $consent, $now)
                ON CONFLICT(OrgId) DO UPDATE SET
                    AssistantEnabled = excluded.AssistantEnabled,
                    AllowedRoles = excluded.AllowedRoles,
                    ConsentAccepted = MAX(OrgAssistantConfigs.ConsentAccepted, excluded.ConsentAccepted),
                    UpdatedAt = excluded.UpdatedAt;
                """;
            cmd.Parameters.AddWithValue("$orgId", orgId);
            cmd.Parameters.AddWithValue("$enabled", dto.AssistantEnabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$roles", allowedRoles);
            cmd.Parameters.AddWithValue("$consent", dto.ConsentAccepted ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Write Change History entry for Co-Admin toggle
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
            var id = "CHG-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
            var actorId = JwtTokenService.GetUserId(caller) ?? string.Empty;
            var actorName = JwtTokenService.GetUserName(caller) ?? JwtTokenService.GetEmail(caller) ?? "Admin";
            var actorRole = JwtTokenService.IsPlatformAdmin(caller) ? AdminTierPolicy.PlatformAdminRole : AdminTierPolicy.CoAdminRole;
            var afterJson = JsonSerializer.Serialize(new { dto.AssistantEnabled, AllowedRoles = allowedRoles });
            var rowHash = RoomSecurityService.Sha256Hex($"{id}|{seq}|OrgAssistantConfig|{orgId}|Update||{afterJson}|AssistantEnabled,AllowedRoles|{actorName}|{actorRole}|{now}|{prevHash}");

            await using var ins = conn.CreateCommand();
            ins.CommandText = """
                INSERT INTO ChangeLogs (Id, Seq, OrgId, RoomId, EntityType, EntityId, Operation, BeforeJson, AfterJson, ChangedFields, ActorUserId, ActorName, ActorRole, Reason, PrevHash, RowHash, CreatedAt)
                VALUES ($id, $seq, $orgId, NULL, 'OrgAssistantConfig', $eid, 'Update', '', $after, 'AssistantEnabled,AllowedRoles', $aid, $aname, $arole, NULL, $prev, $hash, $now);
                """;
            ins.Parameters.AddWithValue("$id", id);
            ins.Parameters.AddWithValue("$seq", seq);
            ins.Parameters.AddWithValue("$orgId", orgId);
            ins.Parameters.AddWithValue("$eid", orgId);
            ins.Parameters.AddWithValue("$after", afterJson);
            ins.Parameters.AddWithValue("$aid", actorId);
            ins.Parameters.AddWithValue("$aname", actorName);
            ins.Parameters.AddWithValue("$arole", actorRole);
            ins.Parameters.AddWithValue("$prev", prevHash);
            ins.Parameters.AddWithValue("$hash", rowHash);
            ins.Parameters.AddWithValue("$now", now);
            await ins.ExecuteNonQueryAsync(ct);
        }

        return conn;
    }
}
