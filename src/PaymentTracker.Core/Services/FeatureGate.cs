using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed class MonetizationOptions
{
    public const string ProductRoomProSemester = "room_pro_semester";
    public const string ProductProMonthly = "pro_monthly";
    public const string ProductRemoveAds = "remove_ads";

    public decimal RoomProSemesterPricePhp { get; set; } = 149m;
    public decimal ProMonthlyPricePhp { get; set; } = 99m;
    public decimal RemoveAdsPricePhp { get; set; } = 79m;

    public int FreeMaxActiveCloudRooms { get; set; } = 2;
    public int FreeMaxMembersPerRoom { get; set; } = 3; // Owner + 2 members
}

public enum FeatureGateStatus
{
    Allowed = 0,
    RequiresAccount = 1,
    RequiresPro = 2,
    LimitReached = 3
}

public sealed record FeatureGateResult(
    FeatureGateStatus Status,
    Feature Feature,
    int? Limit = null,
    string? Message = null)
{
    public bool IsAllowed => Status == FeatureGateStatus.Allowed;

    public static FeatureGateResult Allow(Feature f) => new(FeatureGateStatus.Allowed, f);

    public static FeatureGateResult NeedAccount(Feature f, string message) =>
        new(FeatureGateStatus.RequiresAccount, f, null, message);

    public static FeatureGateResult NeedPro(Feature f, string message) =>
        new(FeatureGateStatus.RequiresPro, f, null, message);

    public static FeatureGateResult HitLimit(Feature f, int limit, string message) =>
        new(FeatureGateStatus.LimitReached, f, limit, message);
}

public interface IFeatureGate
{
    FeatureGateResult Check(
        Feature feature,
        AccountMode accountMode,
        IReadOnlyList<Entitlement> entitlements,
        Room? room = null,
        int? currentCount = null);

    bool HasProForRoom(AccountMode accountMode, IReadOnlyList<Entitlement> entitlements, Room? room);
    bool ShouldShowAds(IReadOnlyList<Entitlement> entitlements, Room? activeRoom);
    string GetPlanDisplaySummary(AccountMode accountMode, IReadOnlyList<Entitlement> entitlements, Room? activeRoom);
    bool IsRoomOverLimitReadOnly(AccountMode accountMode, IReadOnlyList<Entitlement> entitlements, Room room, IReadOnlyList<Room> allActiveCloudRooms);
}

public sealed class FeatureGate : IFeatureGate
{
    private readonly MonetizationOptions _options;

    public FeatureGate(MonetizationOptions? options = null)
    {
        _options = options ?? new MonetizationOptions();
    }

    public bool HasProForRoom(AccountMode accountMode, IReadOnlyList<Entitlement> entitlements, Room? room)
    {
        if (accountMode != AccountMode.Cloud)
        {
            return false;
        }

        var now = DateTime.UtcNow.Ticks;
        var active = entitlements.Where(e => e.IsActive(now)).ToList();

        if (active.Any(e => e.Plan == PlanTier.ProMonthly || e.Plan == PlanTier.OrgLicense))
        {
            return true;
        }

        if (room is not null && !room.IsLocalWorkspace)
        {
            var roomScope = Entitlement.RoomScope(room.Id);
            if (active.Any(e => e.Plan == PlanTier.RoomPro && string.Equals(e.Scope, roomScope, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    public bool HasUserPro(AccountMode accountMode, IReadOnlyList<Entitlement> entitlements)
    {
        if (accountMode != AccountMode.Cloud)
        {
            return false;
        }
        var now = DateTime.UtcNow.Ticks;
        return entitlements.Any(e => e.IsActive(now) && (e.Plan == PlanTier.ProMonthly || e.Plan == PlanTier.OrgLicense));
    }

    public bool ShouldShowAds(IReadOnlyList<Entitlement> entitlements, Room? activeRoom)
    {
        var now = DateTime.UtcNow.Ticks;
        var active = entitlements.Where(e => e.IsActive(now)).ToList();

        if (active.Any(e =>
                (e.HasRemoveAds && string.Equals(e.Scope, "User", StringComparison.Ordinal)) ||
                e.Plan == PlanTier.ProMonthly ||
                e.Plan == PlanTier.OrgLicense))
        {
            return false;
        }

        if (activeRoom is not null &&
            active.Any(e => e.Plan == PlanTier.RoomPro &&
                            string.Equals(e.Scope, Entitlement.RoomScope(activeRoom.Id), StringComparison.Ordinal)))
        {
            return false;
        }

        return true;
    }

    public FeatureGateResult Check(
        Feature feature,
        AccountMode accountMode,
        IReadOnlyList<Entitlement> entitlements,
        Room? room = null,
        int? currentCount = null)
    {
        if (accountMode == AccountMode.Guest)
        {
            return feature switch
            {
                Feature.CloudSync => FeatureGateResult.NeedAccount(feature, "Create a free account to back up and sync across devices."),
                Feature.CreateCloudRoom => FeatureGateResult.NeedAccount(feature, "Create a free account to create shared cloud rooms."),
                Feature.InviteMember => FeatureGateResult.NeedAccount(feature, "Create a free account to invite officers into a room."),
                Feature.CashTurnoverApproval => FeatureGateResult.NeedAccount(feature, "Collector-to-Owner cash turnover approvals require a Cloud account. You can still use Cash Count to close the day locally."),
                Feature.ExcelExport => FeatureGateResult.NeedAccount(feature, "Create a free account and upgrade to Pro to export multi-sheet Excel reports."),
                Feature.CustomReceiptBranding => FeatureGateResult.NeedAccount(feature, "Create a free account and upgrade to Pro to customize receipt prefix and footer."),
                Feature.ProTheme => FeatureGateResult.NeedAccount(feature, "Create a free account and upgrade to Pro to unlock all color palettes and custom accents."),
                Feature.RemoveAds => FeatureGateResult.Allow(feature),
                _ => FeatureGateResult.NeedAccount(feature, "Create a free account to use this feature.")
            };
        }

        var roomHasPro = HasProForRoom(accountMode, entitlements, room);
        var userHasPro = HasUserPro(accountMode, entitlements);

        return feature switch
        {
            Feature.CloudSync => FeatureGateResult.Allow(feature),
            Feature.CashTurnoverApproval => FeatureGateResult.Allow(feature),
            Feature.CreateCloudRoom => userHasPro || (currentCount ?? 0) < _options.FreeMaxActiveCloudRooms
                ? FeatureGateResult.Allow(feature)
                : FeatureGateResult.HitLimit(feature, _options.FreeMaxActiveCloudRooms,
                    $"Free accounts can have up to {_options.FreeMaxActiveCloudRooms} active cloud rooms. Archive a room or upgrade to Pro Monthly for unlimited rooms."),
            Feature.InviteMember => roomHasPro || (currentCount ?? 0) < _options.FreeMaxMembersPerRoom
                ? FeatureGateResult.Allow(feature)
                : FeatureGateResult.HitLimit(feature, _options.FreeMaxMembersPerRoom,
                    $"Free rooms support up to {_options.FreeMaxMembersPerRoom} members (Owner + 2 officers). Upgrade this room or Pro Monthly for unlimited members."),
            Feature.ExcelExport => roomHasPro
                ? FeatureGateResult.Allow(feature)
                : FeatureGateResult.NeedPro(feature, "Multi-sheet Excel (.xlsx) export is a Pro feature."),
            Feature.CustomReceiptBranding => roomHasPro
                ? FeatureGateResult.Allow(feature)
                : FeatureGateResult.NeedPro(feature, "Custom receipt prefix and footer branding require Pro."),
            Feature.ProTheme => userHasPro || roomHasPro
                ? FeatureGateResult.Allow(feature)
                : FeatureGateResult.NeedPro(feature, "Additional palettes and custom accent colors require Pro."),
            Feature.RemoveAds => FeatureGateResult.Allow(feature),
            _ => FeatureGateResult.Allow(feature)
        };
    }

    public bool IsRoomOverLimitReadOnly(
        AccountMode accountMode,
        IReadOnlyList<Entitlement> entitlements,
        Room room,
        IReadOnlyList<Room> allActiveCloudRooms)
    {
        if (accountMode != AccountMode.Cloud || room.IsLocalWorkspace || room.IsArchived)
        {
            return false;
        }
        if (HasUserPro(accountMode, entitlements))
        {
            return false;
        }

        var ordered = allActiveCloudRooms
            .Where(r => !r.IsLocalWorkspace && !r.IsArchived && !r.IsDeleted)
            .OrderBy(r => r.CreatedAt)
            .ToList();

        var index = ordered.FindIndex(r => string.Equals(r.Id, room.Id, StringComparison.Ordinal));
        return index >= _options.FreeMaxActiveCloudRooms;
    }

    public string GetPlanDisplaySummary(AccountMode accountMode, IReadOnlyList<Entitlement> entitlements, Room? activeRoom)
    {
        if (accountMode == AccountMode.Guest)
        {
            return "Guest (Local Only)";
        }

        var now = DateTime.UtcNow.Ticks;
        var active = entitlements.Where(e => e.IsActive(now)).ToList();

        var org = active.FirstOrDefault(e => e.Source == EntitlementSource.OrgLicense);
        if (org is not null)
        {
            return string.IsNullOrWhiteSpace(org.OrganizationName)
                ? "Licensed by Organization"
                : $"Licensed by {org.OrganizationName}";
        }

        if (active.Any(e => e.Plan == PlanTier.ProMonthly))
        {
            return "Pro Monthly";
        }

        if (activeRoom is not null &&
            active.Any(e => e.Plan == PlanTier.RoomPro &&
                            string.Equals(e.Scope, Entitlement.RoomScope(activeRoom.Id), StringComparison.Ordinal)))
        {
            return "Room Pro Pass";
        }

        if (active.Any(e => e.HasRemoveAds))
        {
            return "Free (Ad-Free)";
        }

        return "Free Account";
    }
}
