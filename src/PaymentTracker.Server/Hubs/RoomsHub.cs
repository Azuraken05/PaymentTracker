using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PaymentTracker.Core.Enums;
using PaymentTracker.Server.Data;
using PaymentTracker.Server.Services;

namespace PaymentTracker.Server.Hubs;

[Authorize]
public sealed class RoomsHub : Hub
{
    private readonly ServerDatabase _db;

    public RoomsHub(ServerDatabase db)
    {
        _db = db;
    }

    public static string GroupName(string roomId) => $"room:{roomId}";

    public async Task SubscribeRoom(string roomId)
    {
        var userId = JwtTokenService.GetUserId(Context.User!);
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        await using var conn = await _db.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Status, IsDeleted FROM RoomMembers
            WHERE RoomId = $rid AND UserId = $uid
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$rid", roomId);
        cmd.Parameters.AddWithValue("$uid", userId);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return;

        var status = (MemberStatus)reader.GetInt32(0);
        var isDeleted = reader.GetInt32(1) == 1;
        if (!isDeleted && status != MemberStatus.Banned)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(roomId));
        }
    }
}
