using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Design;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.App.ViewModels;

public partial class MeViewModel : BaseViewModel
{
    private readonly ISessionService _session;
    private readonly ILocalWorkspaceStore _store;
    private readonly IFeatureGate _featureGate;
    private readonly IAppLockService _appLock;
    private readonly CloudOptions _cloudOptions;
    private readonly IServiceProvider _services;

    [ObservableProperty] private string _displayName = "Local Owner";
    [ObservableProperty] private string _emailOrMode = "Guest · Local Only";
    [ObservableProperty] private bool _isGuest;
    [ObservableProperty] private string _planSummary = "Guest (Local Only)";
    [ObservableProperty] private bool _appLockEnabled;
    [ObservableProperty] private bool _canOpenRoomSettings;
    [ObservableProperty] private int _pendingTurnoverCount;
    [ObservableProperty] private string _cloudServerLabel = "Simulated Cloud";

    public MeViewModel(
        ISessionService session,
        ILocalWorkspaceStore store,
        IFeatureGate featureGate,
        IAppLockService appLock,
        CloudOptions cloudOptions,
        IServiceProvider services)
    {
        _session = session;
        _store = store;
        _featureGate = featureGate;
        _appLock = appLock;
        _cloudOptions = cloudOptions;
        _services = services;
    }

    public async Task LoadAsync()
    {
        DisplayName = _session.Current.DisplayName;
        IsGuest = false;
        EmailOrMode = _session.Current.Email;
        AppLockEnabled = _appLock.IsEnabled;
        CloudServerLabel = FormatCloudServerLabel();

        var entitlements = await _store.GetEntitlementsAsync();
        Room? activeRoom = null;
        if (!string.IsNullOrWhiteSpace(_session.Current.ActiveRoomId))
        {
            activeRoom = await _store.GetRoomAsync(_session.Current.ActiveRoomId);
        }
        PlanSummary = _featureGate.GetPlanDisplaySummary(entitlements, activeRoom);
        CanOpenRoomSettings = activeRoom is not null;

        if (activeRoom is not null)
        {
            var turnovers = await _store.GetTurnoversByRoomAsync(activeRoom.Id);
            PendingTurnoverCount = turnovers.Count(t => t.Status == TurnoverStatus.Submitted);
        }
        else
        {
            PendingTurnoverCount = 0;
        }
    }

    partial void OnAppLockEnabledChanged(bool value) => _appLock.IsEnabled = value;

    [RelayCommand]
    private async Task OpenProfileAsync() => await Shell.Current.GoToAsync("ProfilePage");

    [RelayCommand]
    private async Task OpenPaywallAsync() => await Shell.Current.GoToAsync("PaywallPage");

    [RelayCommand]
    private async Task OpenThemeAsync() => await Shell.Current.GoToAsync("ThemeSettingsPage");

    [RelayCommand]
    private async Task OpenRoomSettingsAsync() => await Shell.Current.GoToAsync("RoomSettingsPage");

    [RelayCommand]
    private async Task OpenBackupRestoreAsync() => await Shell.Current.GoToAsync("BackupRestorePage");

    [RelayCommand]
    private async Task OpenCashCountAsync() => await Shell.Current.GoToAsync("CashCountPage");

    [RelayCommand]
    private async Task OpenStudentViewAsync() => await Shell.Current.GoToAsync("StudentViewPage");

    private string FormatCloudServerLabel() => _cloudOptions.EffectiveMode switch
    {
        CloudBackendMode.Firebase => "Cloud: Firebase Auth + Cloudinary",
        CloudBackendMode.CustomServer => $"Cloud Server: {_cloudOptions.BaseUrl}",
        _ => "Cloud: Simulated (Local)"
    };

    [RelayCommand]
    private async Task ConfigureCloudServerAsync()
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is null) return;

        var choice = await page.DisplayActionSheetAsync(
            "Select Cloud Backend",
            "Cancel",
            null,
            "Firebase + Cloudinary (Default)",
            "Custom Server URL",
            "Simulated Offline Cloud");

        if (choice == "Firebase + Cloudinary (Default)")
        {
            _cloudOptions.PreferredMode = CloudBackendMode.Firebase;
            _cloudOptions.BaseUrl = string.Empty;
        }
        else if (choice == "Simulated Offline Cloud")
        {
            _cloudOptions.PreferredMode = CloudBackendMode.Simulated;
            _cloudOptions.BaseUrl = string.Empty;
        }
        else if (choice == "Custom Server URL")
        {
            var input = await ShowPromptAsync(
                "Custom Server URL",
                "Enter Phase 2 Server URL (e.g., http://localhost:5180 or http://10.0.2.2:5180):",
                "Save",
                "Cancel",
                "http://localhost:5180",
                _cloudOptions.BaseUrl);
            if (input is null) return;
            _cloudOptions.BaseUrl = input.Trim();
            _cloudOptions.PreferredMode = CloudBackendMode.CustomServer;
        }
        else
        {
            return;
        }

        Preferences.Default.Set("cloud_backend_mode", _cloudOptions.PreferredMode.ToString());
        Preferences.Default.Set("cloud_api_base_url", _cloudOptions.BaseUrl);
        CloudServerLabel = FormatCloudServerLabel();
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        var ok = await ShowConfirmAsync(
            IsGuest ? "Leave Guest Mode?" : "Sign Out?",
            IsGuest ? "Return to the Welcome screen? Your local workspace stays on this device." : "Sign out of your cloud account?",
            "Continue",
            "Cancel");
        if (!ok) return;

        await _session.SignOutAsync();
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is not null)
        {
            window.Page = _services.GetRequiredService<Views.WelcomePage>();
        }
    }
}

public sealed record RoomSwitchItem(Room Room, bool IsActive);

public partial class RoomSwitcherViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly IFeatureGate _featureGate;
    private readonly SyncEngine _syncEngine;
    private readonly ICloudApi _cloudApi;
    private readonly ISecretStore _secretStore;

    [ObservableProperty] private bool _isArchivedExpanded;
    [ObservableProperty] private string _archivedHeaderText = "Archived Rooms (0)";
    [ObservableProperty] private bool _hasArchivedRooms;
    [ObservableProperty] private bool _isCloudMode;
    [ObservableProperty] private string _currentRoomName = "No Active Room";
    [ObservableProperty] private string _currentRoomKey = string.Empty;

    public ObservableCollection<RoomSwitchItem> ActiveRooms { get; } = [];
    public ObservableCollection<RoomSwitchItem> ArchivedRooms { get; } = [];

    public RoomSwitcherViewModel(
        ILocalWorkspaceStore store,
        ISessionService session,
        IFeatureGate featureGate,
        SyncEngine syncEngine,
        ICloudApi cloudApi,
        ISecretStore secretStore)
    {
        _store = store;
        _session = session;
        _featureGate = featureGate;
        _syncEngine = syncEngine;
        _cloudApi = cloudApi;
        _secretStore = secretStore;
    }

    public async Task LoadAsync()
    {
        IsCloudMode = true;
        if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet &&
            !string.IsNullOrWhiteSpace(_session.Current.UserId))
        {
            try
            {
                await _syncEngine.SynchronizeAsync(true);
            }
            catch
            {
                // Offline-first fallback to cached local rooms
            }
        }
        await PopulateRoomsAsync();
    }

    private async Task PopulateRoomsAsync()
    {
        var rooms = await _store.GetRoomsAsync();
        var activeId = _session.Current.ActiveRoomId;
        ActiveRooms.Clear();
        ArchivedRooms.Clear();

        Room? currentRoom = null;
        foreach (var r in rooms.Where(r => !r.IsDeleted).OrderByDescending(r => string.Equals(r.Id, activeId, StringComparison.Ordinal)).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            var isActive = string.Equals(r.Id, activeId, StringComparison.Ordinal);
            if (isActive) currentRoom = r;
            var item = new RoomSwitchItem(r, isActive);
            if (r.IsArchived) ArchivedRooms.Add(item);
            else ActiveRooms.Add(item);
        }

        if (currentRoom is null && ActiveRooms.Count > 0)
        {
            currentRoom = ActiveRooms[0].Room;
        }
        CurrentRoomName = currentRoom?.Name ?? "No Active Room";
        CurrentRoomKey = currentRoom is null ? string.Empty : $"Key: {currentRoom.RoomKey}";

        HasArchivedRooms = ArchivedRooms.Count > 0;
        ArchivedHeaderText = $"Archived Rooms ({ArchivedRooms.Count})";
    }

    [RelayCommand]
    private void ToggleArchived() => IsArchivedExpanded = !IsArchivedExpanded;

    [RelayCommand]
    private async Task SelectRoomAsync(RoomSwitchItem item)
    {
        await _session.SetActiveRoomIdAsync(item.Room.Id);
        await Shell.Current.GoToAsync("..");
    }

    [RelayCommand]
    private async Task DeleteRoomAsync(RoomSwitchItem? item)
    {
        if (item is null) return;

        var room = item.Room;
        var folderCount = (await _store.GetSectionsAsync(room.Id)).Count(s => !s.IsDeleted);
        var receiptCount = (await _store.GetPaymentsByRoomAsync(room.Id)).Count(p => !p.IsDeleted);
        var prompt = folderCount > 0 || receiptCount > 0
            ? $"Delete \"{room.Name}\" ({room.RoomKey})? It contains {folderCount} folder(s) and {receiptCount} receipt(s). This removes the room across your synced devices."
            : $"Delete empty room \"{room.Name}\" ({room.RoomKey})? This removes it across your synced devices.";

        if (!await ShowConfirmAsync("Delete Room", prompt, "Delete", "Cancel"))
        {
            return;
        }

        room.IsDeleted = true;
        room.UpdatedAt = DateTime.UtcNow.Ticks;
        if (!room.IsLocalWorkspace)
        {
            try
            {
                await _cloudApi.UpdateRoomAsync(room);
            }
            catch
            {
                // Still remove locally; cloud sync will reconcile
            }
        }

        await _secretStore.RemoveAsync(LedgerWorkspaceService.SecretKeyForRoom(room.Id));
        await _store.DeleteRoomDataLocallyAsync(room.Id);

        if (string.Equals(_session.Current.ActiveRoomId, room.Id, StringComparison.Ordinal))
        {
            var remaining = (await _store.GetRoomsAsync())
                .Where(r => !r.IsDeleted && !string.Equals(r.Id, room.Id, StringComparison.Ordinal))
                .OrderBy(r => r.IsArchived)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            await _session.SetActiveRoomIdAsync(remaining?.Id);
        }

        await PopulateRoomsAsync();
    }

    [RelayCommand]
    private async Task CreateRoomAsync()
    {
        var entitlements = await _store.GetEntitlementsAsync();
        var activeCloudCount = ActiveRooms.Count(r => !r.Room.IsLocalWorkspace);
        var gate = _featureGate.Check(Feature.CreateCloudRoom, entitlements, currentCount: activeCloudCount);
        if (!gate.IsAllowed)
        {
            await HandleFeatureGateFailureAsync(gate);
            return;
        }
        await Shell.Current.GoToAsync("CreateJoinRoomPage?mode=create");
    }

    [RelayCommand]
    private async Task JoinRoomAsync() => await Shell.Current.GoToAsync("CreateJoinRoomPage?mode=join");
}

[QueryProperty(nameof(Mode), "mode")]
[QueryProperty(nameof(PrefillRoomKey), "roomKey")]
public partial class CreateJoinRoomViewModel : BaseViewModel
{
    private readonly ICloudApi _cloudApi;
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly ISecretStore _secretStore;
    private readonly IDeviceInfoService _deviceInfo;

    [ObservableProperty] private string _mode = "create";
    [ObservableProperty] private string _prefillRoomKey = string.Empty;
    [ObservableProperty] private string _roomName = string.Empty;
    [ObservableProperty] private string _orgSubtitle = string.Empty;
    [ObservableProperty] private string _roomKey = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private bool _requireApproval = true;
    [ObservableProperty] private string _strengthLabel = string.Empty;
    [ObservableProperty] private string _errorText = string.Empty;

    public bool IsCreateMode => string.Equals(Mode, "create", StringComparison.OrdinalIgnoreCase);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public CreateJoinRoomViewModel(
        ICloudApi cloudApi,
        ILocalWorkspaceStore store,
        ISessionService session,
        ISecretStore secretStore,
        IDeviceInfoService deviceInfo)
    {
        _cloudApi = cloudApi;
        _store = store;
        _session = session;
        _secretStore = secretStore;
        _deviceInfo = deviceInfo;
    }

    partial void OnModeChanged(string value) => OnPropertyChanged(nameof(IsCreateMode));
    partial void OnPrefillRoomKeyChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) RoomKey = value;
    }
    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    partial void OnPasswordChanged(string value)
    {
        if (!IsCreateMode || string.IsNullOrEmpty(value))
        {
            StrengthLabel = string.Empty;
            return;
        }
        var (_, label) = RoomSecurityService.GetPasswordStrength(value);
        var err = RoomSecurityService.ValidatePasswordStrength(value);
        StrengthLabel = err is null ? $"Strength: {label}" : $"Strength: {label} — {err}";
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        ErrorText = string.Empty;
        if (IsCreateMode)
        {
            if (string.IsNullOrWhiteSpace(RoomName))
            {
                ErrorText = "Room Name is required.";
                return;
            }
            var passErr = RoomSecurityService.ValidatePasswordStrength(Password);
            if (passErr is not null)
            {
                ErrorText = passErr;
                return;
            }
            if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
            {
                ErrorText = "Passwords do not match.";
                return;
            }

            await RunBusyAsync("Creating room...", async () =>
            {
                var now = DateTime.UtcNow.Ticks;
                var salt = RoomSecurityService.GenerateSaltBase64();
                var hash = RoomSecurityService.HashPasswordPbkdf2(Password, salt);
                var secret = RoomSecurityService.GenerateSigningSecretHex();
                var room = new Room
                {
                    Name = RoomName.Trim(),
                    OrganizationSubtitle = OrgSubtitle.Trim(),
                    RoomKey = RoomSecurityService.GenerateRoomKey(),
                    PasswordSalt = salt,
                    PasswordHash = hash,
                    OwnerUserId = _session.Current.UserId,
                    OwnerName = _session.Current.DisplayName,
                    RequireApproval = RequireApproval,
                    IsLocalWorkspace = false,
                    CreatedAt = now,
                    UpdatedAt = now,
                    SyncState = SyncState.Synced
                };

                var res = await _cloudApi.CreateRoomAsync(room, secret);
                if (!res.Success || res.Room is null || res.Membership is null)
                {
                    ErrorText = res.ErrorMessage ?? "Failed to create room.";
                    return;
                }

                await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(res.Room.Id), secret);
                await _store.UpsertRoomAsync(res.Room);
                await _store.UpsertMemberAsync(res.Membership);
                await _session.SetActiveRoomIdAsync(res.Room.Id);
                await ShowAlertAsync("Room Created", $"Room Key: {res.Room.RoomKey}\nShare this key and password with your officers.");
                await Shell.Current.GoToAsync("../..");
            });
        }
        else
        {
            if (string.IsNullOrWhiteSpace(RoomKey) || string.IsNullOrWhiteSpace(Password))
            {
                ErrorText = "Room Key and Password are required.";
                return;
            }

            await RunBusyAsync("Verifying room credentials...", async () =>
            {
                var res = await _cloudApi.JoinRoomAsync(RoomKey, Password, _deviceInfo.GetDeviceSummary());
                if (!res.Success || res.Room is null || res.Membership is null)
                {
                    ErrorText = res.ErrorMessage ?? "Invalid Room Key or Password.";
                    return;
                }

                await _store.UpsertRoomAsync(res.Room);
                await _store.UpsertMemberAsync(res.Membership);
                if (!string.IsNullOrWhiteSpace(res.SigningSecret))
                {
                    await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(res.Room.Id), res.SigningSecret);
                }

                await _session.SetActiveRoomIdAsync(res.Room.Id);
                var msg = res.Membership.Status == MemberStatus.PendingApproval
                    ? "Join request submitted. Waiting for Owner approval."
                    : $"Joined \"{res.Room.Name}\" as {res.Membership.Role}.";
                await ShowAlertAsync("Room Status", msg);
                await Shell.Current.GoToAsync("../..");
            });
        }
    }
}

public sealed record MemberDisplayRow(
    RoomMember Member,
    string CashOnHandText,
    bool IsPending,
    bool CanManage);

public partial class RoomSettingsViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly ISecretStore _secretStore;
    private readonly ICloudApi _cloudApi;
    private readonly IFeatureGate _featureGate;
    private readonly LedgerWorkspaceService _workspace;

    [ObservableProperty] private string _roomName = string.Empty;
    [ObservableProperty] private string _orgSubtitle = string.Empty;
    [ObservableProperty] private string _receiptPrefix = "RCP";
    [ObservableProperty] private string _receiptFooterNote = string.Empty;
    [ObservableProperty] private bool _modeCash = true;
    [ObservableProperty] private bool _modeGCash = true;
    [ObservableProperty] private bool _modeMaya = true;
    [ObservableProperty] private bool _modeGoTyme = true;
    [ObservableProperty] private bool _modeBank = true;
    [ObservableProperty] private bool _modeOther = true;
    [ObservableProperty] private bool _requireProofPhotoForOnline;
    [ObservableProperty] private RoomRole _defaultJoinRole = RoomRole.Collector;
    [ObservableProperty] private bool _isLocked;
    [ObservableProperty] private bool _isArchived;
    [ObservableProperty] private string _roomKey = string.Empty;
    [ObservableProperty] private string _inviteQrPayload = string.Empty;
    [ObservableProperty] private bool _isOwner;
    [ObservableProperty] private bool _isCloudRoom;

    public IReadOnlyList<RoomRole> JoinRoleOptions { get; } = [RoomRole.Collector, RoomRole.Auditor];
    public ObservableCollection<MemberDisplayRow> Members { get; } = [];

    private Room? _room;

    public RoomSettingsViewModel(
        ILocalWorkspaceStore store,
        ISessionService session,
        ISecretStore secretStore,
        ICloudApi cloudApi,
        IFeatureGate featureGate,
        LedgerWorkspaceService workspace)
    {
        _store = store;
        _session = session;
        _secretStore = secretStore;
        _cloudApi = cloudApi;
        _featureGate = featureGate;
        _workspace = workspace;
    }

    public async Task LoadAsync()
    {
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId)) return;
        _room = await _store.GetRoomAsync(roomId);
        if (_room is null) return;

        var role = await _workspace.GetCurrentUserRoleAsync(_room);
        IsOwner = role == RoomRole.Owner;
        IsCloudRoom = !_room.IsLocalWorkspace;

        RoomName = _room.Name;
        OrgSubtitle = _room.OrganizationSubtitle;
        ReceiptPrefix = _room.ReceiptPrefix;
        ReceiptFooterNote = _room.ReceiptFooterNote;

        var modes = _room.GetEnabledPaymentModesList();
        ModeCash = modes.Contains(PaymentValidationHelper.ProviderCash, StringComparer.OrdinalIgnoreCase);
        ModeGCash = modes.Contains(PaymentValidationHelper.ProviderGCash, StringComparer.OrdinalIgnoreCase);
        ModeMaya = modes.Contains(PaymentValidationHelper.ProviderMaya, StringComparer.OrdinalIgnoreCase);
        ModeGoTyme = modes.Contains(PaymentValidationHelper.ProviderGoTyme, StringComparer.OrdinalIgnoreCase);
        ModeBank = modes.Contains(PaymentValidationHelper.ProviderBankTransfer, StringComparer.OrdinalIgnoreCase);
        ModeOther = modes.Contains(PaymentValidationHelper.ProviderOtherOnline, StringComparer.OrdinalIgnoreCase);

        RequireProofPhotoForOnline = _room.RequireProofPhotoForOnline;
        DefaultJoinRole = _room.DefaultJoinRole;
        IsLocked = _room.IsLocked;
        IsArchived = _room.IsArchived;
        RoomKey = _room.RoomKey;
        InviteQrPayload = $"ROOM_INVITE|{_room.RoomKey}";

        var membersList = IsCloudRoom
            ? await _cloudApi.GetMembersAsync(_room.Id)
            : await _store.GetMembersAsync(_room.Id);
        var payments = await _store.GetPaymentsByRoomAsync(_room.Id);
        var expenses = await _store.GetExpensesByRoomAsync(_room.Id);
        var turnovers = await _store.GetTurnoversByRoomAsync(_room.Id);

        Members.Clear();
        foreach (var m in membersList)
        {
            await _store.UpsertMemberAsync(m);
            var cash = CashTurnoverService.CalculateCollectorCashOnHand(_room.Id, m.UserId, payments, expenses, turnovers);
            var canManage = IsOwner && !string.Equals(m.UserId, _room.OwnerUserId, StringComparison.Ordinal);
            Members.Add(new MemberDisplayRow(
                m,
                $"Cash on hand: {CurrencyFormatter.FormatPhp(cash)}",
                m.Status == MemberStatus.PendingApproval,
                canManage));
        }
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (_room is null || !IsOwner) return;

        var entitlements = await _store.GetEntitlementsAsync();
        var brandingChanged = !string.Equals(ReceiptPrefix, _room.ReceiptPrefix, StringComparison.OrdinalIgnoreCase) ||
                              !string.Equals(ReceiptFooterNote, _room.ReceiptFooterNote, StringComparison.Ordinal);
        if (brandingChanged)
        {
            var gate = _featureGate.Check(Feature.CustomReceiptBranding, entitlements, _room);
            if (!gate.IsAllowed)
            {
                await HandleFeatureGateFailureAsync(gate);
                return;
            }
        }

        var modes = new List<string>();
        if (ModeCash) modes.Add(PaymentValidationHelper.ProviderCash);
        if (ModeGCash) modes.Add(PaymentValidationHelper.ProviderGCash);
        if (ModeMaya) modes.Add(PaymentValidationHelper.ProviderMaya);
        if (ModeGoTyme) modes.Add(PaymentValidationHelper.ProviderGoTyme);
        if (ModeBank) modes.Add(PaymentValidationHelper.ProviderBankTransfer);
        if (ModeOther) modes.Add(PaymentValidationHelper.ProviderOtherOnline);
        if (modes.Count == 0) modes.Add(PaymentValidationHelper.ProviderCash);

        _room.Name = string.IsNullOrWhiteSpace(RoomName) ? _room.Name : RoomName.Trim();
        _room.OrganizationSubtitle = OrgSubtitle?.Trim() ?? string.Empty;
        _room.ReceiptPrefix = ReceiptPrefix;
        _room.ReceiptPrefix = _room.GetCleanReceiptPrefix();
        _room.ReceiptFooterNote = ReceiptFooterNote?.Trim() ?? string.Empty;
        _room.EnabledPaymentModes = string.Join(',', modes);
        _room.RequireProofPhotoForOnline = RequireProofPhotoForOnline;
        _room.DefaultJoinRole = DefaultJoinRole;
        _room.IsLocked = IsLocked;
        _room.IsArchived = IsArchived;
        _room.UpdatedAt = DateTime.UtcNow.Ticks;

        await _store.UpsertRoomAsync(_room);
        if (IsCloudRoom)
        {
            await _cloudApi.UpdateRoomAsync(_room);
        }
        await _workspace.AppendCustomAuditAsync(_room, AuditActions.RoomSettingsUpdated, null, _room.Name, null, "Updated room settings and branding.");
        await ShowAlertAsync("Saved", "Room settings updated.");
    }

    [RelayCommand]
    private async Task ApproveCollectorAsync(MemberDisplayRow row) => await UpdateMemberAsync(row.Member, RoomRole.Collector, MemberStatus.Active);

    [RelayCommand]
    private async Task ApproveAuditorAsync(MemberDisplayRow row) => await UpdateMemberAsync(row.Member, RoomRole.Auditor, MemberStatus.Active);

    [RelayCommand]
    private async Task BanMemberAsync(MemberDisplayRow row) => await UpdateMemberAsync(row.Member, row.Member.Role, MemberStatus.Banned);

    private async Task UpdateMemberAsync(RoomMember member, RoomRole newRole, MemberStatus newStatus)
    {
        if (_room is null || !IsOwner) return;

        if (newStatus == MemberStatus.Active)
        {
            var entitlements = await _store.GetEntitlementsAsync();
            var activeCount = Members.Count(m => m.Member.Status == MemberStatus.Active);
            var gate = _featureGate.Check(Feature.InviteMember, entitlements, _room, activeCount);
            if (!gate.IsAllowed)
            {
                await HandleFeatureGateFailureAsync(gate);
                return;
            }
        }

        await _cloudApi.UpdateMemberAsync(_room.Id, member.UserId, newRole, newStatus);
        await _workspace.AppendCustomAuditAsync(
            _room,
            newStatus == MemberStatus.Banned ? AuditActions.SecurityMemberBanned : AuditActions.SecurityMemberApproved,
            null,
            _room.Name,
            null,
            $"{newStatus} {member.UserName} ({newRole})");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RotateKeyAsync()
    {
        if (_room is null || !IsOwner || !IsCloudRoom) return;
        var newKey = RoomSecurityService.GenerateRoomKey();
        await _cloudApi.RotateRoomCredentialsAsync(_room.Id, newKey, null, null, null, _room.KeyExpiresAt);
        _room.RoomKey = newKey;
        await _store.UpsertRoomAsync(_room);
        await _workspace.AppendCustomAuditAsync(_room, AuditActions.SecurityKeyRotated, null, _room.Name, null, $"Rotated room key to {newKey}");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RotateSigningSecretAsync()
    {
        if (_room is null || !IsOwner) return;
        var ok = await ShowConfirmAsync("Rotate Signing Secret?", "Previously issued QR receipts signed with the old key may fail verification unless backed up.", "Rotate", "Cancel");
        if (!ok) return;

        var newSec = RoomSecurityService.GenerateSigningSecretHex();
        await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(_room.Id), newSec);
        if (IsCloudRoom)
        {
            await _cloudApi.RotateRoomCredentialsAsync(_room.Id, null, null, null, newSec, _room.KeyExpiresAt);
        }
        await _workspace.AppendCustomAuditAsync(_room, AuditActions.SecuritySecretRotated, null, _room.Name, null, "Rotated HMAC-SHA256 signing secret.");
        await ShowAlertAsync("Rotated", "New 256-bit signing secret is active.");
    }

    [RelayCommand]
    private async Task DeleteRoomAsync()
    {
        if (_room is null || !IsOwner) return;
        var typedKey = await ShowPromptAsync("Delete Room Forever", $"Type the Room Key ({_room.RoomKey}) to confirm permanent deletion:", "Next", "Cancel", _room.RoomKey);
        if (!string.Equals(typedKey?.Trim(), _room.RoomKey, StringComparison.OrdinalIgnoreCase))
        {
            await ShowAlertAsync("Cancelled", "Room Key did not match.");
            return;
        }

        if (IsCloudRoom)
        {
            var pass = await ShowPromptAsync("Re-Authenticate", "Enter your account password to delete this cloud room:", "Delete Room", "Cancel");
            if (string.IsNullOrWhiteSpace(pass)) return;
            var deleted = await _cloudApi.DeleteRoomAsync(_room.Id, pass);
            if (!deleted)
            {
                await ShowAlertAsync("Denied", "Password verification failed.");
                return;
            }
        }

        await _secretStore.RemoveAsync(LedgerWorkspaceService.SecretKeyForRoom(_room.Id));
        await _store.DeleteRoomDataLocallyAsync(_room.Id);
        await _session.SetActiveRoomIdAsync(null);
        await Shell.Current.GoToAsync("..");
    }
}

public sealed record PaletteChoiceItem(
    ThemePaletteId Id,
    string Name,
    string Description,
    bool IsProOnly,
    string PrimaryHex,
    string AccentHex,
    bool IsSelected);

public partial class ThemeSettingsViewModel : BaseViewModel
{
    private readonly IThemeService _themeService;
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly IFeatureGate _featureGate;

    [ObservableProperty] private ThemeMode _selectedMode;
    [ObservableProperty] private bool _isAmoledBlack;
    [ObservableProperty] private string _customAccentHex = "#2563EB";
    [ObservableProperty] private bool _isCustomPaletteSelected;
    [ObservableProperty] private bool _hasProAccess;

    public bool IsSystemMode => SelectedMode == ThemeMode.System;
    public bool IsLightMode => SelectedMode == ThemeMode.Light;
    public bool IsDarkMode => SelectedMode == ThemeMode.Dark;

    partial void OnSelectedModeChanged(ThemeMode value)
    {
        OnPropertyChanged(nameof(IsSystemMode));
        OnPropertyChanged(nameof(IsLightMode));
        OnPropertyChanged(nameof(IsDarkMode));
    }

    public ObservableCollection<PaletteChoiceItem> Palettes { get; } = [];
    public IReadOnlyList<string> PresetAccents { get; } = ["#2563EB", "#0F766E", "#7C2D12", "#6B21A8", "#BE123C", "#15803D"];

    public ThemeSettingsViewModel(
        IThemeService themeService,
        ILocalWorkspaceStore store,
        ISessionService session,
        IFeatureGate featureGate)
    {
        _themeService = themeService;
        _store = store;
        _session = session;
        _featureGate = featureGate;
    }

    public async Task LoadAsync()
    {
        SelectedMode = _themeService.CurrentMode;
        IsAmoledBlack = _themeService.IsAmoledBlack;
        CustomAccentHex = _themeService.CustomAccentHex;
        IsCustomPaletteSelected = _themeService.CurrentPalette == ThemePaletteId.CustomAccent;

        var entitlements = await _store.GetEntitlementsAsync();
        Room? room = !string.IsNullOrWhiteSpace(_session.Current.ActiveRoomId)
            ? await _store.GetRoomAsync(_session.Current.ActiveRoomId)
            : null;
        HasProAccess = _featureGate.Check(Feature.ProTheme, entitlements, room).IsAllowed;

        RebuildPalettes();
    }

    private void RebuildPalettes()
    {
        Palettes.Clear();
        foreach (var p in ThemeCatalog.Palettes)
        {
            Palettes.Add(new PaletteChoiceItem(
                p.Id,
                p.Name,
                p.Description,
                p.IsProOnly && !HasProAccess,
                p.PreviewPrimaryHex,
                p.PreviewAccentHex,
                p.Id == _themeService.CurrentPalette));
        }
    }

    [RelayCommand]
    private void SetMode(string modeName)
    {
        if (Enum.TryParse<ThemeMode>(modeName, out var mode))
        {
            SelectedMode = mode;
            _themeService.SetTheme(_themeService.CurrentPalette, SelectedMode, IsAmoledBlack, CustomAccentHex);
        }
    }

    partial void OnIsAmoledBlackChanged(bool value) =>
        _themeService.SetTheme(_themeService.CurrentPalette, SelectedMode, value, CustomAccentHex);

    [RelayCommand]
    private async Task SelectPaletteAsync(PaletteChoiceItem item)
    {
        if (item.IsProOnly)
        {
            await Shell.Current.GoToAsync("PaywallPage");
            return;
        }
        IsCustomPaletteSelected = item.Id == ThemePaletteId.CustomAccent;
        _themeService.SetTheme(item.Id, SelectedMode, IsAmoledBlack, CustomAccentHex);
        RebuildPalettes();
    }

    [RelayCommand]
    private void SelectCustomAccent(string hex)
    {
        if (!HasProAccess) return;
        CustomAccentHex = hex;
        IsCustomPaletteSelected = true;
        _themeService.SetTheme(ThemePaletteId.CustomAccent, SelectedMode, IsAmoledBlack, hex);
        RebuildPalettes();
    }
}

public partial class ProfileViewModel : BaseViewModel
{
    private readonly ISessionService _session;
    private readonly ICloudApi _cloudApi;
    private readonly IServiceProvider _services;

    [ObservableProperty] private string _fullName = string.Empty;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _currentPassword = string.Empty;
    [ObservableProperty] private string _newPassword = string.Empty;

    public ProfileViewModel(ISessionService session, ICloudApi cloudApi, IServiceProvider services)
    {
        _session = session;
        _cloudApi = cloudApi;
        _services = services;
    }

    public void Load()
    {
        FullName = _session.Current.DisplayName;
        Email = _session.Current.Email;
    }

    [RelayCommand]
    private async Task SaveNameAsync()
    {
        if (string.IsNullOrWhiteSpace(FullName)) return;
        await RunBusyAsync("Updating profile...", async () =>
        {
            await _cloudApi.UpdateProfileAsync(FullName);
            await _session.UpdateDisplayNameAsync(FullName);
            await ShowAlertAsync("Updated", "Display name updated.");
        });
    }

    [RelayCommand]
    private async Task ChangePasswordAsync()
    {
        var err = RoomSecurityService.ValidatePasswordStrength(NewPassword);
        if (err is not null)
        {
            await ShowAlertAsync("Weak Password", err);
            return;
        }

        await RunBusyAsync("Updating password...", async () =>
        {
            var ok = await _cloudApi.ChangePasswordAsync(CurrentPassword, NewPassword);
            if (!ok)
            {
                await ShowAlertAsync("Failed", "Current password is incorrect.");
                return;
            }
            CurrentPassword = string.Empty;
            NewPassword = string.Empty;
            await ShowAlertAsync("Success", "Password changed.");
        });
    }

    [RelayCommand]
    private async Task DeleteAccountAsync()
    {
        var pass = await ShowPromptAsync("Delete Account", "Enter your password to permanently delete your cloud account:", "Delete", "Cancel");
        if (string.IsNullOrWhiteSpace(pass)) return;

        var ok = await _cloudApi.DeleteAccountAsync(pass);
        if (!ok)
        {
            await ShowAlertAsync("Denied", "Incorrect password.");
            return;
        }

        await _session.SignOutAsync();
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is not null)
        {
            window.Page = _services.GetRequiredService<Views.WelcomePage>();
        }
    }
}

public partial class BackupRestoreViewModel : BaseViewModel
{
    private readonly JsonBackupService _backup;
    private readonly ISessionService _session;

    [ObservableProperty] private string _statusText = "Export or restore a portable JSON backup including receipts and room signing keys.";

    public BackupRestoreViewModel(JsonBackupService backup, ISessionService session)
    {
        _backup = backup;
        _session = session;
    }

    [RelayCommand]
    private async Task ExportBackupAsync()
    {
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId))
        {
            await ShowAlertAsync("No Active Room", "Select a room first.");
            return;
        }

        await RunBusyAsync("Exporting JSON backup...", async () =>
        {
            var json = await _backup.ExportRoomJsonAsync(roomId);
            var bytes = System.Text.Encoding.UTF8.GetBytes(json);
            var name = $"PaymentTracker_Backup_{DateTime.Now:yyyyMMdd_HHmm}.json";
            using var ms = new MemoryStream(bytes);
            var saved = await CommunityToolkit.Maui.Storage.FileSaver.Default.SaveAsync(name, ms, CancellationToken.None);
            StatusText = saved.IsSuccessful
                ? $"Backup saved: {saved.FilePath}"
                : "Backup export cancelled.";
        });
    }

    [RelayCommand]
    private async Task RestoreBackupAsync()
    {
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Select JSON Backup" });
            if (file is null) return;

            await RunBusyAsync("Restoring backup...", async () =>
            {
                await using var stream = await file.OpenReadAsync();
                using var reader = new StreamReader(stream);
                var json = await reader.ReadToEndAsync();
                var (room, count) = await _backup.ImportRoomJsonAsync(json);
                await _session.SetActiveRoomIdAsync(room.Id);
                StatusText = $"Restored \"{room.Name}\" with {count} payment receipt(s).";
            });
        }
        catch (Exception ex)
        {
            await ShowAlertAsync("Restore Failed", ex.Message);
        }
    }
}

public partial class PaywallViewModel : BaseViewModel
{
    private readonly ISessionService _session;
    private readonly ILocalWorkspaceStore _store;
    private readonly IFeatureGate _featureGate;
    private readonly IBillingService _billing;
    private readonly MonetizationOptions _options;
    private readonly IServiceProvider _services;

    [ObservableProperty] private bool _isGuest;
    [ObservableProperty] private string _currentPlanText = "Free Account";
    [ObservableProperty] private string _roomProPriceText = "₱149 / semester";
    [ObservableProperty] private string _proMonthlyPriceText = "₱99 / month";
    [ObservableProperty] private string _removeAdsPriceText = "₱79 one-time";
    [ObservableProperty] private bool _isTestBilling;

    public PaywallViewModel(
        ISessionService session,
        ILocalWorkspaceStore store,
        IFeatureGate featureGate,
        IBillingService billing,
        MonetizationOptions options,
        IServiceProvider services)
    {
        _session = session;
        _store = store;
        _featureGate = featureGate;
        _billing = billing;
        _options = options;
        _services = services;
    }

    public async Task LoadAsync()
    {
        IsGuest = false;
        IsTestBilling = _billing.IsFakeBilling;
        RoomProPriceText = $"{CurrencyFormatter.FormatPhp(_options.RoomProSemesterPricePhp)} / semester";
        ProMonthlyPriceText = $"{CurrencyFormatter.FormatPhp(_options.ProMonthlyPricePhp)} / month";
        RemoveAdsPriceText = $"{CurrencyFormatter.FormatPhp(_options.RemoveAdsPricePhp)} one-time";

        var entitlements = await _store.GetEntitlementsAsync();
        Room? room = !string.IsNullOrWhiteSpace(_session.Current.ActiveRoomId)
            ? await _store.GetRoomAsync(_session.Current.ActiveRoomId)
            : null;
        CurrentPlanText = _featureGate.GetPlanDisplaySummary(entitlements, room);
    }

    [RelayCommand]
    private Task CreateFreeAccountAsync() => Task.CompletedTask;

    [RelayCommand]
    private async Task PurchaseRoomProAsync() => await PurchaseAsync(MonetizationOptions.ProductRoomProSemester, _session.Current.ActiveRoomId);

    [RelayCommand]
    private async Task PurchaseProMonthlyAsync() => await PurchaseAsync(MonetizationOptions.ProductProMonthly, null);

    [RelayCommand]
    private async Task PurchaseRemoveAdsAsync() => await PurchaseAsync(MonetizationOptions.ProductRemoveAds, null);

    private async Task PurchaseAsync(string productId, string? roomId)
    {
        if (IsGuest)
        {
            await CreateFreeAccountAsync();
            return;
        }

        await RunBusyAsync("Processing store purchase...", async () =>
        {
            var res = await _billing.PurchaseAsync(productId, roomId);
            if (!res.Success)
            {
                await ShowAlertAsync("Purchase Incomplete", res.ErrorMessage ?? "Could not verify purchase.");
                return;
            }
            await LoadAsync();
            await ShowAlertAsync("Unlocked!", "Your plan has been updated.");
        });
    }

    [RelayCommand]
    private async Task RestorePurchasesAsync()
    {
        if (IsGuest)
        {
            await CreateFreeAccountAsync();
            return;
        }
        await RunBusyAsync("Restoring purchases...", async () =>
        {
            await _billing.RestorePurchasesAsync();
            await LoadAsync();
            await ShowAlertAsync("Restored", "Entitlements refreshed.");
        });
    }
}

public partial class AppLockViewModel : BaseViewModel
{
    private readonly IAppLockService _appLock;
    public event EventHandler? Unlocked;

    public AppLockViewModel(IAppLockService appLock)
    {
        _appLock = appLock;
    }

    [RelayCommand]
    private async Task UnlockAsync()
    {
        if (await _appLock.AuthenticateAsync())
        {
            Unlocked?.Invoke(this, EventArgs.Empty);
        }
    }
}
