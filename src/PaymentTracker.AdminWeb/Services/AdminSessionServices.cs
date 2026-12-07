using System.Collections.Concurrent;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.AdminWeb.Services;

public sealed record DirectoryUserItem(
    string Id,
    string FullName,
    string Email,
    bool EmailVerified,
    bool IsPlatformAdmin,
    bool IsSuspended,
    string? CoAdminOrgId,
    string? PromoNote,
    long? PromoUntilTicks);

public sealed record CampusLicenseItem(
    string Id,
    string OrgId,
    string OrganizationName,
    string EmailDomain,
    int MaxSeats,
    bool IsActive,
    string Notes,
    long CreatedAtTicks);

public sealed class AdminSecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _map = new(StringComparer.Ordinal);
    public Task SetAsync(string key, string value) { _map[key] = value; return Task.CompletedTask; }
    public Task<string?> GetAsync(string key) => Task.FromResult(_map.TryGetValue(key, out var v) ? v : null);
    public Task RemoveAsync(string key) { _map.TryRemove(key, out _); return Task.CompletedTask; }
}

public sealed class AdminSessionService : ISessionService
{
    private static HashSet<string> GetPlatformAdminAllowList()
    {
        DotEnvLoader.LoadFromAppOrRepoRoot();
        var raw = DotEnvLoader.Get("PLATFORM_ADMIN_EMAILS");
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var email in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            set.Add(email);
        }
        return set;
    }

    private readonly ISecretStore _secrets;
    private readonly ILocalWorkspaceStore _store;

    public UserSessionState Current { get; private set; } = new(
        ConnectivityState.Online,
        string.Empty,
        string.Empty,
        string.Empty,
        false,
        null,
        false,
        null,
        null,
        false,
        false,
        null);

    public event EventHandler<UserSessionState>? SessionChanged;

    public AdminSessionService(ISecretStore secrets, ILocalWorkspaceStore store)
    {
        _secrets = secrets;
        _store = store;
    }

    public static bool IsAllowListedPlatformAdmin(string? email) =>
        !string.IsNullOrWhiteSpace(email) && GetPlatformAdminAllowList().Contains(email.Trim());

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task SetCloudSessionAsync(AuthResult auth, string? activeRoomId = null)
    {
        if (!string.IsNullOrWhiteSpace(auth.AccessToken))
            await _secrets.SetAsync("admin_access_token", auth.AccessToken);
        if (!string.IsNullOrWhiteSpace(auth.RefreshToken))
            await _secrets.SetAsync("admin_refresh_token", auth.RefreshToken);

        var email = (auth.Email ?? string.Empty).Trim().ToLowerInvariant();
        var uid = auth.UserId ?? Guid.NewGuid().ToString("D");
        var isPlatform = IsAllowListedPlatformAdmin(email);

        string? coAdminOrgId = null;
        var orgs = await _store.GetOrgsAsync();
        foreach (var org in orgs)
        {
            var members = await _store.GetOrgMembersAsync(org.Id);
            if (members.Any(m => !m.IsDeleted && m.Role == OrgRole.CoAdmin &&
                (string.Equals(m.UserEmail, email, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(m.UserId, uid, StringComparison.Ordinal))))
            {
                coAdminOrgId = org.Id;
                break;
            }
        }

        // First-run fallback: if there are no orgs seeded yet and not a pure platform user, wait until seeding
        if (!isPlatform && coAdminOrgId is null && orgs.Count == 0 && email.Contains("coadmin", StringComparison.OrdinalIgnoreCase))
        {
            coAdminOrgId = "org-demo-sti";
        }

        var isCoAdmin = !string.IsNullOrWhiteSpace(coAdminOrgId);
        Current = new UserSessionState(
            ConnectivityState.Online,
            uid,
            string.IsNullOrWhiteSpace(auth.DisplayName) ? email : auth.DisplayName,
            email,
            auth.EmailVerified,
            activeRoomId ?? Current.ActiveRoomId,
            true,
            coAdminOrgId,
            isCoAdmin ? OrgRole.CoAdmin : null,
            isPlatform,
            isCoAdmin,
            coAdminOrgId);
        SessionChanged?.Invoke(this, Current);
    }

    public Task UpdateDisplayNameAsync(string newName)
    {
        Current = Current with { DisplayName = newName.Trim() };
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public Task SetActiveRoomIdAsync(string? roomId)
    {
        Current = Current with { ActiveRoomId = roomId };
        SessionChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public void SetConnectivity(ConnectivityState connectivity)
    {
        Current = Current with { Connectivity = connectivity };
        SessionChanged?.Invoke(this, Current);
    }

    public void SetActiveOrg(string? orgId, OrgRole? role)
    {
        Current = Current with { ActiveOrgId = orgId, OrgRole = role, IsCoAdmin = role == OrgRole.CoAdmin && !string.IsNullOrWhiteSpace(orgId) };
        SessionChanged?.Invoke(this, Current);
    }

    public void SetActingOrg(string? orgId)
    {
        Current = Current with { ActingOrgId = orgId };
        SessionChanged?.Invoke(this, Current);
    }

    public Task<string?> GetAccessTokenAsync() => _secrets.GetAsync("admin_access_token");
    public Task<string?> GetRefreshTokenAsync() => _secrets.GetAsync("admin_refresh_token");

    public async Task SignOutAsync()
    {
        await _secrets.RemoveAsync("admin_access_token");
        await _secrets.RemoveAsync("admin_refresh_token");
        Current = new UserSessionState(ConnectivityState.Online, string.Empty, string.Empty, string.Empty, false, null, false, null, null, false, false, null);
        SessionChanged?.Invoke(this, Current);
    }
}

public sealed class AdminSyncCursorStore : ISyncCursorStore
{
    private readonly ConcurrentDictionary<string, string> _cursors = new(StringComparer.Ordinal);
    public string? GetCursor(string roomId) => _cursors.TryGetValue(roomId, out var c) ? c : null;
    public void SetCursor(string roomId, string cursor) => _cursors[roomId] = cursor;
}

public sealed class AdminDeviceInfoService : IDeviceInfoService
{
    public string GetDeviceSummary() => "AdminWeb Two-Tier Console";
}

public sealed class AdminOrgCoordinator
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ICloudApi _cloud;
    private readonly ISessionService _session;

    private static readonly ConcurrentDictionary<string, DirectoryUserItem> GlobalUsers = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, CampusLicenseItem> Licenses = new(StringComparer.OrdinalIgnoreCase);
    private static bool _seeded;

    public AdminOrgCoordinator(ILocalWorkspaceStore store, ICloudApi cloud, ISessionService session)
    {
        _store = store;
        _cloud = cloud;
        _session = session;
    }

    public async Task EnsureSeededAsync()
    {
        var orgs = await _store.GetOrgsAsync();
        if (orgs.Count == 0)
        {
            var sti = new Org
            {
                Id = "org-demo-sti",
                Name = "STI Campus Student Council",
                Subtitle = "Organization Ledger Console",
                PrimaryColorHex = "#047857",
                LicenseStatus = OrgLicenseStatus.Active,
                Seats = 250,
                SeatsUsed = 3,
                EmailDomains = "sti.edu.ph,gensan.sti.edu.ph",
                OwnerUserId = "usr-coadmin-sti"
            };
            var ccs = new Org
            {
                Id = "org-demo-ccs",
                Name = "CCS Student Society",
                Subtitle = "Computer Studies Treasury",
                PrimaryColorHex = "#0f766e",
                LicenseStatus = OrgLicenseStatus.Active,
                Seats = 120,
                SeatsUsed = 2,
                EmailDomains = "ccs.edu.ph",
                OwnerUserId = "usr-coadmin-ccs"
            };
            await _store.UpsertOrgAsync(sti);
            await _store.UpsertOrgAsync(ccs);
            await _cloud.CreateOrUpdateOrgAsync(sti);
            await _cloud.CreateOrUpdateOrgAsync(ccs);

            await _store.UpsertOrgMemberAsync(new OrgMember { Id = "m-sti-co", OrgId = sti.Id, UserId = "usr-coadmin-sti", UserName = "Maria Clara", UserEmail = "coadmin@sti.edu.ph", Role = OrgRole.CoAdmin });
            await _store.UpsertOrgMemberAsync(new OrgMember { Id = "m-sti-off", OrgId = sti.Id, UserId = "usr-off-1", UserName = "Wong Officer", UserEmail = "wong.285027@gensan.sti.edu.ph", Role = OrgRole.OfficerApproved });
            await _store.UpsertOrgMemberAsync(new OrgMember { Id = "m-sti-pend", OrgId = sti.Id, UserId = "usr-pend-1", UserName = "Juan Dela Cruz", UserEmail = "juan@sti.edu.ph", Role = OrgRole.Pending });

            await _store.UpsertOrgMemberAsync(new OrgMember { Id = "m-ccs-co", OrgId = ccs.Id, UserId = "usr-coadmin-ccs", UserName = "Carlo Santos", UserEmail = "coadmin@ccs.edu.ph", Role = OrgRole.CoAdmin });
            await _store.UpsertOrgMemberAsync(new OrgMember { Id = "m-ccs-off", OrgId = ccs.Id, UserId = "usr-off-ccs", UserName = "Ana Reyes", UserEmail = "ana@ccs.edu.ph", Role = OrgRole.OfficerApproved });

            await _store.UpsertIdentityPolicyAsync(IdentityFormatPolicy.CreateDefaultSti(sti.Id));
            await _store.UpsertIdentityPolicyAsync(new IdentityFormatPolicy { OrgId = ccs.Id, Label = "Society ID", Prefix = "CCS-", BodyLength = 4, CharSet = IdentityCharSet.Digits, Required = true, Example = "CCS-1024" });

            var catProps = new Category { Id = "cat-props", OrgId = sti.Id, Name = "Props", SortOrder = 1, IsActive = true };
            var catShirt = new Category { Id = "cat-shirt", OrgId = sti.Id, Name = "Division Shirt", SortOrder = 2, IsActive = true };
            await _store.UpsertCategoryAsync(catProps);
            await _store.UpsertCategoryAsync(catShirt);
            await _store.UpsertCatalogItemAsync(new CatalogItem { Id = "ci-pom", CategoryId = catProps.Id, Name = "Pom-poms", DefaultUnitPrice = 150m, SortOrder = 1 });
            await _store.UpsertCatalogItemAsync(new CatalogItem { Id = "ci-stk", CategoryId = catProps.Id, Name = "Sticker Pack", DefaultUnitPrice = 45m, SortOrder = 2 });
            await _store.UpsertCatalogItemAsync(new CatalogItem { Id = "ci-sh", CategoryId = catShirt.Id, Name = "Division Shirt (M)", DefaultUnitPrice = 350m, SortOrder = 1 });
        }

        if (!_seeded)
        {
            _seeded = true;
            var ticks = DateTime.UtcNow.Ticks;
            foreach (var platEmail in DotEnvLoader.Get("PLATFORM_ADMIN_EMAILS").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                GlobalUsers[platEmail] = new DirectoryUserItem($"USR-PLAT-{GlobalUsers.Count + 1:00}", "Platform Operator", platEmail, true, true, false, null, null, null);
            }
            GlobalUsers["coadmin@sti.edu.ph"] = new DirectoryUserItem("usr-coadmin-sti", "Maria Clara", "coadmin@sti.edu.ph", true, false, false, "org-demo-sti", "Org License", ticks + TimeSpan.FromDays(180).Ticks);
            GlobalUsers["wong.285027@gensan.sti.edu.ph"] = new DirectoryUserItem("usr-off-1", "Wong Officer", "wong.285027@gensan.sti.edu.ph", true, false, false, null, "30-day Pro", ticks + TimeSpan.FromDays(30).Ticks);
            GlobalUsers["coadmin@ccs.edu.ph"] = new DirectoryUserItem("usr-coadmin-ccs", "Carlo Santos", "coadmin@ccs.edu.ph", true, false, false, "org-demo-ccs", null, null);
            GlobalUsers["kaichouazura@gmail.com"] = new DirectoryUserItem("usr-gmail-1", "Kai User", "kaichouazura@gmail.com", true, false, false, null, null, null);

            Licenses["LIC-STI"] = new CampusLicenseItem("LIC-STI", "org-demo-sti", "STI Campus Student Council", "sti.edu.ph", 250, true, "PO-2026-001", ticks);
            Licenses["LIC-CCS"] = new CampusLicenseItem("LIC-CCS", "org-demo-ccs", "CCS Student Society", "ccs.edu.ph", 120, true, "PO-2026-002", ticks);
        }

        // Refresh active user's CoAdmin membership status in case orgs were just seeded
        if (_session.Current.IsAuthenticated && !_session.Current.IsCoAdmin)
        {
            foreach (var org in await _store.GetOrgsAsync())
            {
                var mems = await _store.GetOrgMembersAsync(org.Id);
                if (mems.Any(m => !m.IsDeleted && m.Role == OrgRole.CoAdmin &&
                    (string.Equals(m.UserEmail, _session.Current.Email, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(m.UserId, _session.Current.UserId, StringComparison.Ordinal))))
                {
                    _session.SetActiveOrg(org.Id, OrgRole.CoAdmin);
                    break;
                }
            }
        }
    }

    public async Task<Org?> GetTargetOrgAsync(string? explicitOrgId = null)
    {
        await EnsureSeededAsync();
        var orgId = explicitOrgId ?? _session.Current.ActingOrgId ?? _session.Current.ActiveOrgId;
        if (!string.IsNullOrWhiteSpace(orgId))
        {
            var found = await _store.GetOrgAsync(orgId);
            if (found is not null) return found;
        }
        if (_session.Current.IsPlatformAdmin)
        {
            var all = await _store.GetOrgsAsync();
            return all.FirstOrDefault();
        }
        return null;
    }

    public async Task<IReadOnlyList<Org>> GetAllOrgsAsync()
    {
        await EnsureSeededAsync();
        return await _store.GetOrgsAsync();
    }

    public async Task<Org> CreateOrgAsync(string name, string subtitle, string domains, int seats, string? coAdminEmail = null)
    {
        await EnsureSeededAsync();
        var org = new Org
        {
            Id = "org-" + Guid.NewGuid().ToString("N")[..8],
            Name = name.Trim(),
            Subtitle = string.IsNullOrWhiteSpace(subtitle) ? "Organization Portal" : subtitle.Trim(),
            PrimaryColorHex = "#047857",
            LicenseStatus = OrgLicenseStatus.Active,
            Seats = Math.Max(1, seats),
            SeatsUsed = 0,
            EmailDomains = domains.Trim(),
            OwnerUserId = _session.Current.UserId
        };
        await _store.UpsertOrgAsync(org);
        await _cloud.CreateOrUpdateOrgAsync(org);
        await LogChangeAsync(org.Id, "Org", org.Id, ChangeOperation.Create, null, new { org.Name, org.Seats, org.EmailDomains }, $"Created org {org.Name}");

        if (!string.IsNullOrWhiteSpace(coAdminEmail))
        {
            await AssignCoAdminAsync(org.Id, coAdminEmail, null);
        }
        return org;
    }

    public async Task SetOrgLicenseStatusAsync(string orgId, OrgLicenseStatus status)
    {
        var org = await _store.GetOrgAsync(orgId);
        if (org is null) return;
        var before = new { org.LicenseStatus };
        org.LicenseStatus = status;
        org.UpdatedAt = DateTime.UtcNow.Ticks;
        await _store.UpsertOrgAsync(org);
        await LogChangeAsync(org.Id, "Org", org.Id, ChangeOperation.Update, before, new { LicenseStatus = status }, $"Set {org.Name} status to {status}");
    }

    public async Task AssignCoAdminAsync(string orgId, string email, string? fullName)
    {
        var cleanEmail = email.Trim().ToLowerInvariant();
        var uid = GlobalUsers.TryGetValue(cleanEmail, out var existing) ? existing.Id : "USR-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var name = !string.IsNullOrWhiteSpace(fullName) ? fullName.Trim() : existing?.FullName ?? cleanEmail.Split('@')[0];
        var member = new OrgMember
        {
            Id = $"{orgId}_{cleanEmail}",
            OrgId = orgId,
            UserId = uid,
            UserName = name,
            UserEmail = cleanEmail,
            Role = OrgRole.CoAdmin,
            ApprovedBy = _session.Current.UserId,
            ApprovedAt = DateTime.UtcNow.Ticks
        };
        await _store.UpsertOrgMemberAsync(member);
        if (GlobalUsers.TryGetValue(cleanEmail, out var dir))
        {
            GlobalUsers[cleanEmail] = dir with { FullName = name, CoAdminOrgId = orgId };
        }
        else
        {
            GlobalUsers[cleanEmail] = new DirectoryUserItem(uid, name, cleanEmail, true, false, false, orgId, null, null);
        }
        await RecomputeSeatsAsync(orgId);
        await LogChangeAsync(orgId, "OrgMember", uid, ChangeOperation.Update, null, new { UserEmail = cleanEmail, Role = "CoAdmin" }, $"Assigned Co-Admin {cleanEmail}");
    }

    public async Task<IReadOnlyList<DirectoryUserItem>> GetGlobalUsersAsync()
    {
        await EnsureSeededAsync();
        return GlobalUsers.Values.OrderBy(u => u.Email, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<(bool Ok, string? Error)> EditPlatformUserAsync(
        string originalEmail,
        string fullName,
        string newEmail,
        bool emailVerified,
        bool isPlatformAdmin,
        bool isSuspended,
        string? assignCoAdminOrgId,
        bool triggerPasswordReset)
    {
        if (!AdminUserGuardRails.CanAccessPlatform(_session.Current.IsPlatformAdmin))
            return (false, "Forbidden: Platform Admin role required.");
        if (!GlobalUsers.TryGetValue(originalEmail, out var target))
            return (false, "User not found.");

        var cleanNewEmail = newEmail.Trim().ToLowerInvariant();
        var emailChanged = !string.Equals(cleanNewEmail, target.Email, StringComparison.OrdinalIgnoreCase);
        var updated = target with
        {
            FullName = fullName.Trim(),
            Email = cleanNewEmail,
            EmailVerified = emailChanged ? false : emailVerified,
            IsPlatformAdmin = isPlatformAdmin,
            IsSuspended = isSuspended,
            CoAdminOrgId = string.IsNullOrWhiteSpace(assignCoAdminOrgId) ? null : assignCoAdminOrgId
        };

        if (emailChanged) GlobalUsers.TryRemove(originalEmail, out _);
        GlobalUsers[cleanNewEmail] = updated;

        if (!string.IsNullOrWhiteSpace(assignCoAdminOrgId))
        {
            await AssignCoAdminAsync(assignCoAdminOrgId, cleanNewEmail, updated.FullName);
        }

        await LogChangeAsync(assignCoAdminOrgId, "User", updated.Id, ChangeOperation.Update,
            new { target.FullName, target.Email, target.EmailVerified, target.IsPlatformAdmin, target.IsSuspended },
            new { updated.FullName, updated.Email, updated.EmailVerified, updated.IsPlatformAdmin, updated.IsSuspended, PasswordResetTriggered = triggerPasswordReset },
            $"Updated platform user {updated.Email}");
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> DeletePlatformUserAsync(string email, string? reason)
    {
        if (!AdminUserGuardRails.CanAccessPlatform(_session.Current.IsPlatformAdmin))
            return (false, "Forbidden: Platform Admin role required.");
        if (!GlobalUsers.TryGetValue(email, out var target))
            return (false, "User not found.");

        var guard = AdminUserGuardRails.ValidateDeleteUser(_session.Current.UserId, true, target.Id, target.IsPlatformAdmin, false, 99);
        if (!guard.Allowed) return (false, guard.Error);

        GlobalUsers.TryRemove(email, out _);
        foreach (var org in await _store.GetOrgsAsync())
        {
            var mems = await _store.GetOrgMembersAsync(org.Id);
            foreach (var m in mems.Where(x => string.Equals(x.UserEmail, email, StringComparison.OrdinalIgnoreCase)))
            {
                m.IsDeleted = true;
                m.UpdatedAt = DateTime.UtcNow.Ticks;
                await _store.UpsertOrgMemberAsync(m);
            }
            await RecomputeSeatsAsync(org.Id);
        }

        await LogChangeAsync(null, "User", target.Id, ChangeOperation.Delete, new { target.Email, target.FullName }, null, $"Deleted platform user {target.Email} ({reason})");
        return (true, null);
    }

    public async Task GrantPromoAsync(string email, int days = 30)
    {
        if (!GlobalUsers.TryGetValue(email, out var target)) return;
        var until = DateTime.UtcNow.AddDays(days).Ticks;
        GlobalUsers[email] = target with { PromoNote = $"{days}-day Pro", PromoUntilTicks = until };
        await LogChangeAsync(null, "Entitlement", target.Id, ChangeOperation.Create, null, new { target.Email, Days = days }, $"Granted {days}-day promo to {email}");
    }

    public async Task<IReadOnlyList<CampusLicenseItem>> GetLicensesAsync()
    {
        await EnsureSeededAsync();
        return Licenses.Values.OrderByDescending(l => l.CreatedAtTicks).ToList();
    }

    public async Task IssueLicenseAsync(string orgName, string domain, int seats, string notes)
    {
        var org = await CreateOrgAsync(orgName, "Licensed Organization", domain, seats);
        var id = "LIC-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        Licenses[id] = new CampusLicenseItem(id, org.Id, orgName.Trim(), domain.Trim().ToLowerInvariant(), seats, true, notes.Trim(), DateTime.UtcNow.Ticks);
    }

    public async Task ToggleLicenseAsync(string licenseId)
    {
        if (!Licenses.TryGetValue(licenseId, out var lic)) return;
        var next = !lic.IsActive;
        Licenses[licenseId] = lic with { IsActive = next };
        await SetOrgLicenseStatusAsync(lic.OrgId, next ? OrgLicenseStatus.Active : OrgLicenseStatus.Suspended);
    }

    public async Task<(bool Ok, string? Error)> EditOrgMemberAsync(string orgId, OrgMember member, string newName, string newEmail, OrgRole nextRole)
    {
        if (!AdminUserGuardRails.CanAccessOrg(_session.Current.IsPlatformAdmin, _session.Current.IsCoAdmin, _session.Current.ActiveOrgId, orgId))
            return (false, "Forbidden: You cannot manage another organization.");

        var roleCheck = AdminUserGuardRails.ValidateRoleChange(_session.Current.IsPlatformAdmin, nextRole);
        if (!roleCheck.Allowed) return (false, roleCheck.Error);

        if (member.Role == OrgRole.CoAdmin && nextRole != OrgRole.CoAdmin && !_session.Current.IsPlatformAdmin)
            return (false, "Only a Platform Admin can demote an active Co-Admin.");

        var before = new { member.UserName, member.UserEmail, member.Role };
        member.UserName = newName.Trim();
        member.UserEmail = newEmail.Trim().ToLowerInvariant();
        member.Role = nextRole;
        member.ApprovedBy = _session.Current.UserId;
        member.ApprovedAt = DateTime.UtcNow.Ticks;
        member.UpdatedAt = DateTime.UtcNow.Ticks;

        await _store.UpsertOrgMemberAsync(member);
        await _cloud.UpdateOrgMemberRoleAsync(orgId, member.UserId, nextRole);
        await RecomputeSeatsAsync(orgId);
        await LogChangeAsync(orgId, "OrgMember", member.UserId, ChangeOperation.Update, before, new { member.UserName, member.UserEmail, member.Role }, $"Updated org member {member.UserEmail}");
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> RemoveOrgMemberAsync(string orgId, OrgMember target, string? reason)
    {
        if (!AdminUserGuardRails.CanAccessOrg(_session.Current.IsPlatformAdmin, _session.Current.IsCoAdmin, _session.Current.ActiveOrgId, orgId))
            return (false, "Forbidden: You cannot manage another organization.");

        var allMems = await _store.GetOrgMembersAsync(orgId);
        var activeCoAdmins = allMems.Count(m => !m.IsDeleted && m.Role == OrgRole.CoAdmin);
        var targetIsPlat = AdminSessionService.IsAllowListedPlatformAdmin(target.UserEmail);

        var guard = AdminUserGuardRails.ValidateDeleteUser(
            _session.Current.UserId,
            _session.Current.IsPlatformAdmin,
            target.UserId,
            targetIsPlat,
            target.Role == OrgRole.CoAdmin,
            activeCoAdmins);
        if (!guard.Allowed) return (false, guard.Error);

        target.IsDeleted = true;
        target.UpdatedAt = DateTime.UtcNow.Ticks;
        await _store.UpsertOrgMemberAsync(target);
        await RecomputeSeatsAsync(orgId);
        await LogChangeAsync(orgId, "OrgMember", target.UserId, ChangeOperation.Delete, new { target.UserEmail, target.Role }, null, $"Removed {target.UserEmail} from org ({reason})");
        return (true, null);
    }

    private async Task RecomputeSeatsAsync(string orgId)
    {
        var org = await _store.GetOrgAsync(orgId);
        if (org is null) return;
        var members = await _store.GetOrgMembersAsync(orgId);
        org.SeatsUsed = members.Count(m => !m.IsDeleted && m.Role != OrgRole.Banned);
        org.UpdatedAt = DateTime.UtcNow.Ticks;
        await _store.UpsertOrgAsync(org);
    }

    public async Task LogChangeAsync(string? orgId, string entityType, string entityId, ChangeOperation op, object? beforeObj, object? afterObj, string summary)
    {
        var prev = await _store.GetLatestChangeLogHashAsync();
        var role = _session.Current.IsPlatformAdmin ? RoomRole.Owner : RoomRole.Owner;
        var entry = ChangeLogService.BuildEntry(
            roomId: null,
            orgId: orgId,
            entityType: entityType,
            entityId: entityId,
            operation: op,
            beforeObj: beforeObj,
            afterObj: afterObj,
            summary: summary,
            actorUserId: _session.Current.UserId,
            actorName: string.IsNullOrWhiteSpace(_session.Current.DisplayName) ? _session.Current.Email : _session.Current.DisplayName,
            actorRole: role,
            deviceInfo: "AdminWeb",
            prevHash: prev);
        await _store.AppendChangeLogAsync(entry);
    }
}
