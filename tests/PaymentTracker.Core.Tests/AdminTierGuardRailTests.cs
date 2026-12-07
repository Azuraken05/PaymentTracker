using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Services;
using Xunit;

namespace PaymentTracker.Core.Tests;

public sealed class AdminTierGuardRailTests
{
    [Fact]
    public void AccessGuards_EnforcePlatformAndOrgScopes()
    {
        Assert.True(AdminUserGuardRails.CanAccessPlatform(isPlatformAdmin: true));
        Assert.False(AdminUserGuardRails.CanAccessPlatform(isPlatformAdmin: false));

        Assert.True(AdminUserGuardRails.CanAccessOrg(isPlatformAdmin: true, isCoAdmin: false, callerOrgId: null, targetOrgId: "org-b"));
        Assert.True(AdminUserGuardRails.CanAccessOrg(isPlatformAdmin: false, isCoAdmin: true, callerOrgId: "org-a", targetOrgId: "org-a"));
        Assert.False(AdminUserGuardRails.CanAccessOrg(isPlatformAdmin: false, isCoAdmin: true, callerOrgId: "org-a", targetOrgId: "org-b"));
        Assert.False(AdminUserGuardRails.CanAccessOrg(isPlatformAdmin: false, isCoAdmin: false, callerOrgId: "org-a", targetOrgId: "org-a"));
    }

    [Fact]
    public void ValidateRoleChange_PreventsCoAdminEscalatingToCoAdminOrPlatformAdmin()
    {
        var escCo = AdminUserGuardRails.ValidateRoleChange(callerIsPlatformAdmin: false, OrgRole.CoAdmin);
        Assert.False(escCo.Allowed);

        var escPlat = AdminUserGuardRails.ValidateRoleChange(callerIsPlatformAdmin: false, OrgRole.OfficerApproved, requestedPlatformAdmin: true);
        Assert.False(escPlat.Allowed);

        var coAssignOfficer = AdminUserGuardRails.ValidateRoleChange(callerIsPlatformAdmin: false, OrgRole.OfficerApproved);
        Assert.True(coAssignOfficer.Allowed);

        var platAssignCo = AdminUserGuardRails.ValidateRoleChange(callerIsPlatformAdmin: true, OrgRole.CoAdmin, requestedPlatformAdmin: true);
        Assert.True(platAssignCo.Allowed);
    }

    [Fact]
    public void ValidateDeleteUser_EnforcesSelfLastCoAdminAndCrossTierRules()
    {
        var selfDelete = AdminUserGuardRails.ValidateDeleteUser("u1", true, "u1", true, false, 2);
        Assert.False(selfDelete.Allowed);

        var lastCo = AdminUserGuardRails.ValidateDeleteUser("u-plat", true, "u-co", false, true, activeCoAdminCountInOrg: 1);
        Assert.False(lastCo.Allowed);

        var crossTier = AdminUserGuardRails.ValidateDeleteUser("u-co", false, "u-plat", targetIsPlatformAdmin: true, targetIsCoAdmin: false, activeCoAdminCountInOrg: 2);
        Assert.False(crossTier.Allowed);

        var validRemove = AdminUserGuardRails.ValidateDeleteUser("u-co", false, "u-off", targetIsPlatformAdmin: false, targetIsCoAdmin: false, activeCoAdminCountInOrg: 1);
        Assert.True(validRemove.Allowed);
    }
}
