using PaymentTracker.Core.Enums;

namespace PaymentTracker.Core.Services;

public static class AdminTierPolicy
{
    public const string RoleClaimType = "role";
    public const string OrgIdClaimType = "orgId";
    public const string PlatformAdminRole = "platformadmin";
    public const string CoAdminRole = "coadmin";
    public const string PlatformAdminPolicy = "PlatformAdminOnly";
    public const string CoAdminPolicy = "CoAdminOnly";
}

public static class AdminUserGuardRails
{
    public static bool CanAccessPlatform(bool isPlatformAdmin) => isPlatformAdmin;

    public static bool CanAccessOrg(bool isPlatformAdmin, bool isCoAdmin, string? callerOrgId, string targetOrgId)
    {
        if (isPlatformAdmin) return true;
        return isCoAdmin && !string.IsNullOrWhiteSpace(callerOrgId)
            && string.Equals(callerOrgId, targetOrgId, StringComparison.OrdinalIgnoreCase);
    }

    public static (bool Allowed, string? Error) ValidateRoleChange(
        bool callerIsPlatformAdmin,
        OrgRole requestedRole,
        bool requestedPlatformAdmin = false)
    {
        if (requestedPlatformAdmin && !callerIsPlatformAdmin)
        {
            return (false, "Only a Platform Admin can assign or revoke Platform Admin access.");
        }

        if (requestedRole == OrgRole.CoAdmin && !callerIsPlatformAdmin)
        {
            return (false, "Only a Platform Admin can assign or revoke Co-Admin seats. Org Co-Admins may set OfficerApproved, Pending, or Banned.");
        }

        return (true, null);
    }

    public static (bool Allowed, string? Error) ValidateDeleteUser(
        string callerUserId,
        bool callerIsPlatformAdmin,
        string targetUserId,
        bool targetIsPlatformAdmin,
        bool targetIsCoAdmin,
        int activeCoAdminCountInOrg)
    {
        if (!string.IsNullOrWhiteSpace(callerUserId) &&
            string.Equals(callerUserId, targetUserId, StringComparison.Ordinal))
        {
            return (false, "You cannot delete your own account.");
        }

        if (targetIsPlatformAdmin && !callerIsPlatformAdmin)
        {
            return (false, "A Co-Admin cannot remove or delete a Platform Admin account.");
        }

        if (targetIsCoAdmin && activeCoAdminCountInOrg <= 1)
        {
            return (false, "Cannot remove the last active Co-Admin of an organization. Assign another Co-Admin first.");
        }

        return (true, null);
    }
}
