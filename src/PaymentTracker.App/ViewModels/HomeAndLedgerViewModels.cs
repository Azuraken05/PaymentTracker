using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Design;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.App.ViewModels;

public sealed record HomeSectionTile(
    string SectionId,
    string Name,
    string Description,
    string CountsSummary,
    string? DueDateText,
    bool HasDueDate);

public sealed record HomeCategoryTile(
    string Name,
    string AmountText,
    double Ratio);

public partial class HomeViewModel : BaseViewModel
{
    private const string KeyUse24HourClock = "clock_use_24h";
    private const string KeyGuestBannerDismissed = "guest_banner_dismissed";

    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly ISecretStore _secretStore;
    private readonly LedgerWorkspaceService _workspace;
    private readonly SyncEngine _syncEngine;
    private readonly ICloudApi _cloudApi;
    private readonly CloudOptions _cloudOptions;
    private readonly IFeatureGate _featureGate;
    private readonly IAdService _adService;
    private readonly IServiceProvider _services;

    [ObservableProperty] private string _greeting = "Good Morning";
    [ObservableProperty] private string _roomName = "Personal Ledger";
    [ObservableProperty] private string _roleBadge = "OWNER";
    [ObservableProperty] private string _clockMain = "08:30";
    [ObservableProperty] private string _clockSeconds = "00";
    [ObservableProperty] private string _clockAmPm = "AM";
    [ObservableProperty] private bool _showAmPm = true;
    [ObservableProperty] private string _dateText = string.Empty;
    [ObservableProperty] private string _syncChipText = "Guest · Local";
    [ObservableProperty] private bool _showSimulatedCloudChip;
    [ObservableProperty] private bool _showGuestBanner;
    [ObservableProperty] private int _todayReceiptCount;
    [ObservableProperty] private string _cashOnHandText = "₱0.00";
    [ObservableProperty] private int _pendingSyncCount;
    [ObservableProperty] private string _grossCollectedText = "₱0.00";
    [ObservableProperty] private string _todayReceiptSubtitle = "0 receipt(s) today";
    [ObservableProperty] private string _totalOutText = "₱0.00";
    [ObservableProperty] private string _outBreakdownText = "Exp ₱0.00 · Out ₱0.00";
    [ObservableProperty] private string _netBalanceText = "₱0.00";
    [ObservableProperty] private string _cashOnHandSubtitle = "Cash on hand ₱0.00";
    [ObservableProperty] private int _cloudProofsCount;
    [ObservableProperty] private string _cashInBarText = "₱0.00";
    [ObservableProperty] private string _expensesBarText = "₱0.00";
    [ObservableProperty] private string _disbursementsBarText = "₱0.00";
    [ObservableProperty] private double _cashInProgress;
    [ObservableProperty] private double _expensesProgress;
    [ObservableProperty] private double _disbursementsProgress;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCategoryTotals))]
    private bool _hasCategoryTotals;
    public bool HasNoCategoryTotals => !HasCategoryTotals;
    [ObservableProperty] private bool _canWriteInActiveRoom = true;
    [ObservableProperty] private bool _isRoomArchived;
    [ObservableProperty] private bool _showHomeAdBanner;
    [ObservableProperty] private string _adUnitId = string.Empty;
    [ObservableProperty] private int _folderGridSpan = 1;

    private bool _isAutoSyncing;
    private DateTime _lastAutoSyncUtc = DateTime.MinValue;

    public ObservableCollection<HomeSectionTile> Folders { get; } = [];
    public ObservableCollection<HomeCategoryTile> CategoryTotals { get; } = [];
    public bool HasNoFolders => Folders.Count == 0;

    private bool _use24HourClock;
    private int _lastClockMinute = -1;
    private int _lastClockHour = -1;
    private static readonly string[] TwoDigits = Enumerable.Range(0, 60).Select(i => i.ToString("00", CultureInfo.InvariantCulture)).ToArray();

    public HomeViewModel(
        ILocalWorkspaceStore store,
        ISessionService session,
        ISecretStore secretStore,
        LedgerWorkspaceService workspace,
        SyncEngine syncEngine,
        ICloudApi cloudApi,
        CloudOptions cloudOptions,
        IFeatureGate featureGate,
        IAdService adService,
        IServiceProvider services)
    {
        _store = store;
        _session = session;
        _secretStore = secretStore;
        _workspace = workspace;
        _syncEngine = syncEngine;
        _cloudApi = cloudApi;
        _cloudOptions = cloudOptions;
        _featureGate = featureGate;
        _adService = adService;
        _services = services;

        _use24HourClock = Preferences.Default.Get(KeyUse24HourClock, false);
        _syncEngine.StatusChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateSyncStatusChip);
        UpdateClockTick(forceFull: true);
    }

    public void UpdateClockTick(bool forceFull = false)
    {
        var now = DateTime.Now;
        ClockSeconds = TwoDigits[now.Second];

        if (!forceFull && now.Minute == _lastClockMinute && now.Hour == _lastClockHour)
        {
            return;
        }

        _lastClockMinute = now.Minute;
        _lastClockHour = now.Hour;

        var firstName = _session.Current.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Treasurer";
        var timeGreeting = now.Hour switch
        {
            < 12 => "Good Morning",
            < 18 => "Good Afternoon",
            _ => "Good Evening"
        };
        Greeting = $"{timeGreeting}, {firstName}";

        if (_use24HourClock)
        {
            ClockMain = now.ToString("HH:mm", CultureInfo.InvariantCulture);
            ShowAmPm = false;
            ClockAmPm = string.Empty;
        }
        else
        {
            ClockMain = now.ToString("hh:mm", CultureInfo.InvariantCulture);
            ShowAmPm = true;
            ClockAmPm = now.Hour < 12 ? "AM" : "PM";
        }
        DateText = now.ToString("dddd, MMM dd, yyyy", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private void ToggleClockFormat()
    {
        _use24HourClock = !_use24HourClock;
        Preferences.Default.Set(KeyUse24HourClock, _use24HourClock);
        UpdateClockTick(forceFull: true);
    }

    [RelayCommand]
    private void DismissGuestBanner()
    {
        Preferences.Default.Set(KeyGuestBannerDismissed, true);
        ShowGuestBanner = false;
    }

    public async Task LoadAsync()
    {
        UpdateClockTick(forceFull: true);
        ShowGuestBanner = false;
#if DEBUG
        ShowSimulatedCloudChip = _cloudApi.IsSimulated;
#else
        ShowSimulatedCloudChip = false;
#endif

        Room? activeRoom = null;
        if (!_isAutoSyncing &&
            Connectivity.Current.NetworkAccess == NetworkAccess.Internet &&
            !string.IsNullOrWhiteSpace(_session.Current.UserId) &&
            (DateTime.UtcNow - _lastAutoSyncUtc).TotalSeconds > 10)
        {
            _isAutoSyncing = true;
            _lastAutoSyncUtc = DateTime.UtcNow;
            try
            {
                await _syncEngine.SynchronizeAsync(true);
            }
            catch
            {
                // Offline-first: continue with local SQLite data
            }
            finally
            {
                _isAutoSyncing = false;
            }
        }

        if (!string.IsNullOrWhiteSpace(_session.Current.ActiveRoomId))
        {
            activeRoom = await _store.GetRoomAsync(_session.Current.ActiveRoomId);
        }
        if (activeRoom is null)
        {
            var rooms = await _store.GetRoomsAsync();
            activeRoom = rooms.FirstOrDefault(r => !r.IsArchived) ?? rooms.FirstOrDefault();
            if (activeRoom is null && !string.IsNullOrWhiteSpace(_session.Current.UserId))
            {
                activeRoom = await _workspace.EnsureDefaultPersonalRoomAsync();
            }
            if (activeRoom is not null)
            {
                await _session.SetActiveRoomIdAsync(activeRoom.Id);
            }
        }

        var entitlements = await _store.GetEntitlementsAsync();
        AdUnitId = _adService.BannerUnitId;
        ShowHomeAdBanner = _adService.ShouldShowBanner(entitlements, activeRoom);

        if (activeRoom is null)
        {
            RoomName = "No Active Room";
            RoleBadge = "NONE";
            Folders.Clear();
            OnPropertyChanged(nameof(HasNoFolders));
            UpdateSyncStatusChip();
            return;
        }

        RoomName = activeRoom.Name;
        var role = await _workspace.GetCurrentUserRoleAsync(activeRoom);
        RoleBadge = role.ToString().ToUpperInvariant();
        IsRoomArchived = activeRoom.IsArchived;

        var allRooms = await _store.GetRoomsAsync();
        var overLimit = _featureGate.IsRoomOverLimitReadOnly(entitlements, activeRoom, allRooms);
        CanWriteInActiveRoom = !activeRoom.IsArchived && role != RoomRole.Auditor && !overLimit;

        var sectionsTask = _store.GetSectionsAsync(activeRoom.Id);
        var paymentsTask = _store.GetPaymentsByRoomAsync(activeRoom.Id);
        var expensesTask = _store.GetExpensesByRoomAsync(activeRoom.Id);
        var disbursementsTask = _store.GetDisbursementsByRoomAsync(activeRoom.Id);
        var turnoversTask = _store.GetTurnoversByRoomAsync(activeRoom.Id);
        await Task.WhenAll(sectionsTask, paymentsTask, expensesTask, disbursementsTask, turnoversTask);
        var sections = sectionsTask.Result;
        var payments = paymentsTask.Result;
        var expenses = expensesTask.Result;
        var disbursements = disbursementsTask.Result;
        var turnovers = turnoversTask.Result;

        var todayLocal = DateTime.Now.Date;
        TodayReceiptCount = payments.Count(p =>
            !p.IsDeleted &&
            !p.IsVoided &&
            new DateTime(p.CreatedAt, DateTimeKind.Utc).ToLocalTime().Date == todayLocal);

        var activePayments = payments.Where(p => !p.IsDeleted && !p.IsVoided).ToList();
        var activeExpenses = expenses.Where(e => !e.IsDeleted && !e.IsVoided).ToList();
        var activeDisbursements = disbursements.Where(d => !d.IsDeleted && !d.IsVoided).ToList();

        var gross = activePayments.Sum(p => p.Amount);
        var expTotal = activeExpenses.Sum(e => e.Amount);
        var disbTotal = activeDisbursements.Sum(d => d.Amount);
        var totalOut = expTotal + disbTotal;
        var netBalance = gross - totalOut;

        var cashOnHand = CashTurnoverService.CalculateCollectorCashOnHand(activeRoom.Id, _session.Current.UserId, payments, expenses, turnovers, disbursements);
        CashOnHandText = CurrencyFormatter.FormatPhp(cashOnHand);

        GrossCollectedText = CurrencyFormatter.FormatPhp(gross);
        TodayReceiptSubtitle = $"{TodayReceiptCount} receipt(s) today";
        TotalOutText = CurrencyFormatter.FormatPhp(totalOut);
        OutBreakdownText = $"Exp {CurrencyFormatter.FormatPhp(expTotal)} · Out {CurrencyFormatter.FormatPhp(disbTotal)}";
        NetBalanceText = CurrencyFormatter.FormatPhp(netBalance);
        CashOnHandSubtitle = $"Cash on hand {CurrencyFormatter.FormatPhp(cashOnHand)}";
        CloudProofsCount = activePayments.Count(p => !string.IsNullOrWhiteSpace(p.RemoteProofUrl))
                         + activeExpenses.Count(e => !string.IsNullOrWhiteSpace(e.RemoteProofUrl));

        var maxFlow = Math.Max(1m, Math.Max(gross, Math.Max(expTotal, disbTotal)));
        CashInBarText = CurrencyFormatter.FormatPhp(gross);
        ExpensesBarText = CurrencyFormatter.FormatPhp(expTotal);
        DisbursementsBarText = CurrencyFormatter.FormatPhp(disbTotal);
        CashInProgress = gross <= 0m ? 0d : (double)(gross / maxFlow);
        ExpensesProgress = expTotal <= 0m ? 0d : (double)(expTotal / maxFlow);
        DisbursementsProgress = disbTotal <= 0m ? 0d : (double)(disbTotal / maxFlow);

        CategoryTotals.Clear();
        var catGroups = activePayments
            .GroupBy(p => !string.IsNullOrWhiteSpace(p.Purpose)
                ? p.Purpose.Trim()
                : (string.IsNullOrWhiteSpace(p.SectionName) ? "General Fee" : p.SectionName))
            .Select(g => new { Name = g.Key, Total = g.Sum(x => x.Amount) })
            .OrderByDescending(g => g.Total)
            .Take(4)
            .ToList();
        var maxCat = catGroups.Count > 0 ? Math.Max(1m, catGroups[0].Total) : 1m;
        foreach (var cat in catGroups)
        {
            CategoryTotals.Add(new HomeCategoryTile(
                cat.Name,
                CurrencyFormatter.FormatPhp(cat.Total),
                cat.Total <= 0m ? 0d : (double)(cat.Total / maxCat)));
        }
        HasCategoryTotals = CategoryTotals.Count > 0;

        await _syncEngine.RefreshPendingCountAsync();
        UpdateSyncStatusChip();

        Folders.Clear();
        var mainFolders = sections.Where(s => !s.IsDeleted && !s.IsSubfolder).ToList();
        foreach (var sec in mainFolders)
        {
            var subCount = sections.Count(s => !s.IsDeleted && string.Equals(s.ParentSectionId, sec.Id, StringComparison.Ordinal));
            var recCount = payments.Count(p => !p.IsDeleted && string.Equals(p.SectionId, sec.Id, StringComparison.Ordinal));
            var dueStr = sec.DueDate.HasValue ? $"Due {CurrencyFormatter.FormatShortDate(sec.DueDate.Value)}" : null;
            Folders.Add(new HomeSectionTile(
                sec.Id,
                sec.Name,
                string.IsNullOrWhiteSpace(sec.Description) ? "Collection folder" : sec.Description,
                $"{subCount} subfolders · {recCount} receipts",
                dueStr,
                dueStr is not null));
        }
        OnPropertyChanged(nameof(HasNoFolders));
    }

    private async Task<Room> EnsureFirebaseLocalRoomAsync()
    {
        var now = DateTime.UtcNow.Ticks;
        var firstName = _session.Current.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Treasurer";
        var salt = RoomSecurityService.GenerateSaltBase64();
        var hash = RoomSecurityService.HashPasswordPbkdf2(Guid.NewGuid().ToString("N"), salt);
        var secret = RoomSecurityService.GenerateSigningSecretHex();
        var room = new Room
        {
            Name = $"{firstName}'s Ledger",
            OrganizationSubtitle = "Firebase Account · Local SQLite",
            RoomKey = RoomSecurityService.GenerateRoomKey(),
            PasswordSalt = salt,
            PasswordHash = hash,
            OwnerUserId = _session.Current.UserId,
            OwnerName = _session.Current.DisplayName,
            IsLocalWorkspace = false,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = SyncState.Synced
        };
        await _secretStore.SetAsync(LedgerWorkspaceService.SecretKeyForRoom(room.Id), secret);
        await _store.UpsertRoomAsync(room);
        await _store.UpsertMemberAsync(new RoomMember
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
        });
        return room;
    }

    private void UpdateSyncStatusChip()
    {
        PendingSyncCount = _syncEngine.Status.PendingCount;
        if (_syncEngine.Status.IsSyncing)
        {
            SyncChipText = "Syncing...";
            return;
        }
        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            SyncChipText = PendingSyncCount > 0 ? $"Offline ({PendingSyncCount} pending)" : "Offline";
            return;
        }
        if (!string.IsNullOrWhiteSpace(_syncEngine.Status.LastError))
        {
            SyncChipText = $"Sync error ({PendingSyncCount} pending)";
            return;
        }
        SyncChipText = PendingSyncCount > 0 ? $"Pending ({PendingSyncCount})" : "Synced";
    }

    [RelayCommand]
    private async Task OpenRoomSwitcherAsync() => await Shell.Current.GoToAsync("RoomSwitcherPage");

    [RelayCommand]
    private async Task OpenFolderAsync(HomeSectionTile tile)
    {
        await Shell.Current.GoToAsync($"FolderDetailPage?sectionId={Uri.EscapeDataString(tile.SectionId)}");
    }

    [RelayCommand]
    private async Task QuickNewPaymentAsync()
    {
        if (!CanWriteInActiveRoom)
        {
            await ShowAlertAsync("Read-Only", "You cannot record payments in an archived or read-only room.");
            return;
        }
        if (Folders.Count == 0)
        {
            await Shell.Current.GoToAsync("//Ledger");
            return;
        }
        await Shell.Current.GoToAsync($"NewPaymentPage?sectionId={Uri.EscapeDataString(Folders[0].SectionId)}");
    }

    [RelayCommand]
    private async Task QuickScanAsync() => await Shell.Current.GoToAsync("//Scan");

    [RelayCommand]
    private async Task QuickAddExpenseAsync()
    {
        if (!CanWriteInActiveRoom)
        {
            await ShowAlertAsync("Read-Only", "You cannot record expenses in an archived or read-only room.");
            return;
        }
        if (Folders.Count == 0)
        {
            await Shell.Current.GoToAsync("//Ledger");
            return;
        }
        await Shell.Current.GoToAsync($"AddExpensePage?sectionId={Uri.EscapeDataString(Folders[0].SectionId)}");
    }

    [RelayCommand]
    private async Task QuickCashCountAsync() => await Shell.Current.GoToAsync("CashCountPage");

    [RelayCommand]
    private async Task QuickReleaseCashAsync()
    {
        if (!CanWriteInActiveRoom)
        {
            await ShowAlertAsync("Read-Only", "You cannot release cash in an archived or read-only room.");
            return;
        }
        if (Folders.Count == 0)
        {
            await Shell.Current.GoToAsync("//Ledger");
            return;
        }
        await Shell.Current.GoToAsync($"AddDisbursementPage?sectionId={Uri.EscapeDataString(Folders[0].SectionId)}");
    }

    [RelayCommand]
    private async Task QuickTrackerAsync() => await Shell.Current.GoToAsync("ChangeLogPage");

    [RelayCommand]
    private async Task QuickNewFolderAsync()
    {
        if (Shell.Current is null) return;
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId) || !CanWriteInActiveRoom)
        {
            await ShowAlertAsync("Read-Only", "You cannot create folders in this workspace.");
            return;
        }

        var name = await Shell.Current.DisplayPromptAsync(
            "New Collection Folder",
            "Enter a folder name (e.g. BSCS 3A, Tuition, Event):",
            "Next", "Cancel", "Folder name", maxLength: 50);
        if (string.IsNullOrWhiteSpace(name)) return;

        var feeText = await Shell.Current.DisplayPromptAsync(
            "Target Fee (Optional)",
            "Enter default fee per student in PHP (0 if variable):",
            "Create", "Cancel", "0", keyboard: Keyboard.Numeric, initialValue: "0");
        if (feeText is null) return;
        decimal.TryParse(feeText, out var targetFee);

        await RunBusyAsync("Creating folder...", async () =>
        {
            await _workspace.CreateSectionAsync(roomId, name.Trim(), string.Empty, Math.Max(0m, targetFee));
            if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet)
            {
                await _syncEngine.SynchronizeAsync(true);
            }
            await LoadAsync();
        });
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            await ShowAlertAsync("Offline", "Connect to the internet to sync your folders and records.");
            return;
        }
        await RunBusyAsync("Syncing workspace...", async () =>
        {
            _lastAutoSyncUtc = DateTime.UtcNow;
            await _syncEngine.SynchronizeAsync(true);
            await LoadAsync();
        });
    }
}

public partial class LedgerViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly LedgerWorkspaceService _workspace;
    private readonly SyncEngine _syncEngine;
    private DateTime _lastAutoSyncUtc = DateTime.MinValue;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _canCreateFolder = true;
    [ObservableProperty] private bool _isRoomArchived;
    [ObservableProperty] private string _activeRoomName = "Ledger";

    public ObservableCollection<HomeSectionTile> FilteredFolders { get; } = [];
    private List<HomeSectionTile> _allFolders = [];

    public LedgerViewModel(
        ILocalWorkspaceStore store,
        ISessionService session,
        LedgerWorkspaceService workspace,
        SyncEngine syncEngine)
    {
        _store = store;
        _session = session;
        _workspace = workspace;
        _syncEngine = syncEngine;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    public async Task LoadAsync()
    {
        if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet &&
            !string.IsNullOrWhiteSpace(_session.Current.UserId) &&
            (DateTime.UtcNow - _lastAutoSyncUtc).TotalSeconds > 5)
        {
            _lastAutoSyncUtc = DateTime.UtcNow;
            try
            {
                await _syncEngine.SynchronizeAsync(true);
            }
            catch
            {
                // Offline-first fallback to cached SQLite sections
            }
        }

        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId))
        {
            var rooms = await _store.GetRoomsAsync();
            roomId = rooms.FirstOrDefault()?.Id;
            if (roomId is not null) await _session.SetActiveRoomIdAsync(roomId);
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            _allFolders = [];
            ApplyFilter();
            return;
        }

        var room = await _store.GetRoomAsync(roomId);
        if (room is null) return;

        ActiveRoomName = room.Name;
        IsRoomArchived = room.IsArchived;
        var role = await _workspace.GetCurrentUserRoleAsync(room);
        CanCreateFolder = !room.IsArchived && role != RoomRole.Auditor;

        var sections = await _store.GetSectionsAsync(roomId);
        var payments = await _store.GetPaymentsByRoomAsync(roomId);

        _allFolders = sections
            .Where(s => !s.IsDeleted && !s.IsSubfolder)
            .Select(sec =>
            {
                var subCount = sections.Count(s => !s.IsDeleted && string.Equals(s.ParentSectionId, sec.Id, StringComparison.Ordinal));
                var recCount = payments.Count(p => !p.IsDeleted && string.Equals(p.SectionId, sec.Id, StringComparison.Ordinal));
                var dueStr = sec.DueDate.HasValue ? $"Due {CurrencyFormatter.FormatShortDate(sec.DueDate.Value)}" : null;
                return new HomeSectionTile(
                    sec.Id,
                    sec.Name,
                    string.IsNullOrWhiteSpace(sec.Description) ? "Collection folder" : sec.Description,
                    $"{subCount} subfolders · {recCount} receipts",
                    dueStr,
                    dueStr is not null);
            })
            .ToList();

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        FilteredFolders.Clear();
        var q = SearchQuery?.Trim() ?? string.Empty;
        foreach (var item in _allFolders)
        {
            if (string.IsNullOrEmpty(q) ||
                item.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredFolders.Add(item);
            }
        }
    }

    [RelayCommand]
    private async Task CreateFolderAsync()
    {
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId)) return;

        var name = await ShowPromptAsync("New Folder", "Enter section / collection folder name:", "Next", "Cancel", "e.g., BSIT 3A Field Trip");
        if (string.IsNullOrWhiteSpace(name)) return;

        var feeText = await ShowPromptAsync("Target Fee (Optional)", "Enter target fee per student in PHP (0 for variable fees):", "Create", "Cancel", "0.00", "0");
        if (feeText is null) return;
        decimal.TryParse(feeText, NumberStyles.Number, CultureInfo.InvariantCulture, out var targetFee);

        try
        {
            await RunBusyAsync("Creating folder...", async () =>
            {
                await _workspace.CreateSectionAsync(roomId, name, string.Empty, Math.Max(0m, targetFee));
                if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet)
                {
                    _lastAutoSyncUtc = DateTime.UtcNow;
                    await _syncEngine.SynchronizeAsync(true);
                }
                await LoadAsync();
            });
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Cannot Create Folder", ex.Message);
        }
    }

    [RelayCommand]
    private async Task OpenFolderAsync(HomeSectionTile tile) =>
        await Shell.Current.GoToAsync($"FolderDetailPage?sectionId={Uri.EscapeDataString(tile.SectionId)}");
}

public sealed record RosterRowItem(
    RosterStudent Student,
    string DisplayName,
    string StudentNumberDisplay,
    string StatusText,
    string StatusKey); // Paid | Partial | Unpaid

[QueryProperty(nameof(SectionId), "sectionId")]
public partial class FolderDetailViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IFeatureGate _featureGate;
    private readonly SyncEngine _syncEngine;

    [ObservableProperty] private string _sectionId = string.Empty;
    [ObservableProperty] private string _breadcrumbText = "Ledger";
    [ObservableProperty] private string _folderName = string.Empty;
    [ObservableProperty] private string _folderDescription = string.Empty;
    [ObservableProperty] private bool _isSubfolder;
    [ObservableProperty] private bool _canAddSubfolder;
    [ObservableProperty] private bool _mergeGrossToParent;
    [ObservableProperty] private bool _canWrite;

    [ObservableProperty] private string _grossCollectedText = "₱0.00";
    [ObservableProperty] private string _expensesTotalText = "₱0.00";
    [ObservableProperty] private string _netBalanceText = "₱0.00";
    [ObservableProperty] private string _mergedBreakdownText = string.Empty;
    [ObservableProperty] private bool _hasMergedBreakdown;
    [ObservableProperty] private bool _hasTargetFee;
    [ObservableProperty] private double _targetProgress;
    [ObservableProperty] private string _targetFeeLabel = string.Empty;

    [ObservableProperty] private int _selectedSegment; // 0=Payments, 1=Expenses, 2=Roster
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _statusFilter = "All"; // All | Paid | Partial | Voided

    public bool IsPaymentsTab => SelectedSegment == 0;
    public bool IsExpensesTab => SelectedSegment == 1;
    public bool IsRosterTab => SelectedSegment == 2;
    public bool IsFilterAll => string.Equals(StatusFilter, "All", StringComparison.OrdinalIgnoreCase);
    public bool IsFilterPaid => string.Equals(StatusFilter, "Paid", StringComparison.OrdinalIgnoreCase);
    public bool IsFilterPartial => string.Equals(StatusFilter, "Partial", StringComparison.OrdinalIgnoreCase);
    public bool IsFilterVoided => string.Equals(StatusFilter, "Voided", StringComparison.OrdinalIgnoreCase);
    public string FabText => SelectedSegment switch
    {
        1 => "Add Expense",
        2 => "Add Student",
        _ => "New Payment"
    };

    public ObservableCollection<Section> Subfolders { get; } = [];
    public ObservableCollection<Payment> FilteredPayments { get; } = [];
    public ObservableCollection<Expense> FilteredExpenses { get; } = [];
    public ObservableCollection<RosterRowItem> FilteredRoster { get; } = [];

    private Room? _room;
    private Section? _section;
    private List<Payment> _allPayments = [];
    private List<Expense> _allExpenses = [];
    private List<RosterRowItem> _allRoster = [];
    private bool _suppressMergeWrite;

    public FolderDetailViewModel(
        ILocalWorkspaceStore store,
        ISessionService session,
        LedgerWorkspaceService workspace,
        IFeatureGate featureGate,
        SyncEngine syncEngine)
    {
        _store = store;
        _session = session;
        _workspace = workspace;
        _featureGate = featureGate;
        _syncEngine = syncEngine;
    }

    partial void OnSelectedSegmentChanged(int value)
    {
        OnPropertyChanged(nameof(IsPaymentsTab));
        OnPropertyChanged(nameof(IsExpensesTab));
        OnPropertyChanged(nameof(IsRosterTab));
        OnPropertyChanged(nameof(FabText));
    }

    partial void OnSearchTextChanged(string value) => ApplyFilters();
    partial void OnStatusFilterChanged(string value)
    {
        OnPropertyChanged(nameof(IsFilterAll));
        OnPropertyChanged(nameof(IsFilterPaid));
        OnPropertyChanged(nameof(IsFilterPartial));
        OnPropertyChanged(nameof(IsFilterVoided));
        ApplyFilters();
    }

    partial void OnMergeGrossToParentChanged(bool value)
    {
        if (_suppressMergeWrite || _room is null || _section is null || !_section.IsSubfolder || !CanWrite)
        {
            return;
        }
        _ = UpdateMergeFlagAsync(value);
    }

    private async Task UpdateMergeFlagAsync(bool merge)
    {
        try
        {
            await _workspace.UpdateSectionMergeAsync(_room!.Id, _section!.Id, merge);
            if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet)
            {
                _ = _syncEngine.SynchronizeAsync(true);
            }
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Action Blocked", ex.Message);
            await LoadAsync();
        }
    }

    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(SectionId)) return;
        _section = await _store.GetSectionAsync(SectionId);
        if (_section is null) return;
        _room = await _store.GetRoomAsync(_section.RoomId);
        if (_room is null) return;

        var role = await _workspace.GetCurrentUserRoleAsync(_room);
        CanWrite = !_room.IsArchived && role != RoomRole.Auditor;

        FolderName = _section.Name;
        FolderDescription = string.IsNullOrWhiteSpace(_section.Description) ? "Collection ledger" : _section.Description;
        IsSubfolder = _section.IsSubfolder;
        CanAddSubfolder = !IsSubfolder && CanWrite;

        _suppressMergeWrite = true;
        MergeGrossToParent = _section.MergeGrossToParent;
        _suppressMergeWrite = false;

        if (_section.IsSubfolder && !string.IsNullOrWhiteSpace(_section.ParentSectionId))
        {
            var parent = await _store.GetSectionAsync(_section.ParentSectionId);
            BreadcrumbText = $"Ledger > {parent?.Name ?? "Folder"} > {_section.Name}";
        }
        else
        {
            BreadcrumbText = $"Ledger > {_section.Name}";
        }

        var sectionsTask = _store.GetSectionsAsync(_room.Id);
        var paymentsTask = _store.GetPaymentsByRoomAsync(_room.Id);
        var expensesTask = _store.GetExpensesByRoomAsync(_room.Id);
        var disbursementsTask = _store.GetDisbursementsByRoomAsync(_room.Id);
        var rosterTask = _store.GetRosterBySectionAsync(_section.Id);
        await Task.WhenAll(sectionsTask, paymentsTask, expensesTask, disbursementsTask, rosterTask);
        var roomSections = sectionsTask.Result;
        var roomPayments = paymentsTask.Result;
        var roomExpenses = expensesTask.Result;
        var roomDisbursements = disbursementsTask.Result;
        var rosterList = rosterTask.Result;

        var summary = SectionFinancialCalculator.CalculateSummary(_section, roomSections, roomPayments, roomExpenses, roomDisbursements);
        GrossCollectedText = CurrencyFormatter.FormatPhp(summary.TotalGrossCollected);
        ExpensesTotalText = CurrencyFormatter.FormatPhp(summary.TotalExpenses + summary.TotalDisbursements);
        NetBalanceText = CurrencyFormatter.FormatPhp(summary.NetBalance);

        HasMergedBreakdown = summary.MergedSubfolderCount > 0;
        MergedBreakdownText = HasMergedBreakdown
            ? $"Includes {CurrencyFormatter.FormatPhp(summary.MergedSubfolderGross)} from {summary.MergedSubfolderCount} merged subfolder(s)"
            : string.Empty;

        Subfolders.Clear();
        if (!IsSubfolder)
        {
            foreach (var sub in roomSections.Where(s => !s.IsDeleted && string.Equals(s.ParentSectionId, _section.Id, StringComparison.Ordinal)))
            {
                Subfolders.Add(sub);
            }
        }

        _allPayments = roomPayments.Where(p => !p.IsDeleted && string.Equals(p.SectionId, _section.Id, StringComparison.Ordinal)).ToList();
        _allExpenses = roomExpenses.Where(e => !e.IsDeleted && string.Equals(e.SectionId, _section.Id, StringComparison.Ordinal)).ToList();

        _allRoster = rosterList.Select(st =>
        {
            var match = DuplicatePaymentGuard.CheckDuplicate(
                _allPayments, _section.Id, st.StudentNumber, st.FirstName, st.LastName, string.Empty, _section.TargetFeeAmount);

            var status = !match.HasDuplicate ? "Unpaid" : (match.IsPartialPayment ? "Partial" : "Paid");
            return new RosterRowItem(
                st,
                st.FullName,
                string.IsNullOrWhiteSpace(st.StudentNumber) ? "No Student #" : st.StudentNumber,
                status,
                status);
        }).ToList();

        HasTargetFee = _section.TargetFeeAmount > 0m;
        if (HasTargetFee)
        {
            var expectedTotal = Math.Max(1m, _allRoster.Count * _section.TargetFeeAmount);
            TargetProgress = _allRoster.Count > 0
                ? Math.Clamp((double)(summary.TotalGrossCollected / expectedTotal), 0d, 1d)
                : 0d;
            TargetFeeLabel = $"Target Fee: {CurrencyFormatter.FormatPhp(_section.TargetFeeAmount)} / student";
        }
        else
        {
            TargetProgress = 0;
            TargetFeeLabel = string.Empty;
        }

        ApplyFilters();
    }

    private void ApplyFilters()
    {
        var q = SearchText?.Trim() ?? string.Empty;

        FilteredPayments.Clear();
        foreach (var p in _allPayments)
        {
            if (StatusFilter != "All" && !string.Equals(p.Status.ToString(), StatusFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(q) &&
                !p.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !p.ReceiptNo.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !(p.StudentNumber ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredPayments.Add(p);
        }

        FilteredExpenses.Clear();
        foreach (var e in _allExpenses)
        {
            if (!string.IsNullOrEmpty(q) &&
                !e.Title.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !e.Category.ToString().Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredExpenses.Add(e);
        }

        FilteredRoster.Clear();
        foreach (var r in _allRoster)
        {
            if (!string.IsNullOrEmpty(q) &&
                !r.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !r.StudentNumberDisplay.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredRoster.Add(r);
        }
    }

    [RelayCommand]
    private void SelectSegment(string indexStr)
    {
        if (int.TryParse(indexStr, out var idx))
        {
            SelectedSegment = idx;
        }
    }

    [RelayCommand]
    private void SetStatusFilter(string filter) => StatusFilter = filter;

    [RelayCommand]
    private async Task CreateSubfolderAsync()
    {
        if (_room is null || _section is null || _section.IsSubfolder) return;
        var name = await ShowPromptAsync("New Subfolder", $"Create subfolder inside \"{_section.Name}\":", "Create", "Cancel", "Subfolder name");
        if (string.IsNullOrWhiteSpace(name)) return;

        try
        {
            await _workspace.CreateSectionAsync(_room.Id, name, string.Empty, _section.TargetFeeAmount, _section.Id);
            if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet)
            {
                await _syncEngine.SynchronizeAsync(true);
            }
            await LoadAsync();
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Cannot Create Subfolder", ex.Message);
        }
    }

    [RelayCommand]
    private async Task OpenSubfolderAsync(Section sub) =>
        await Shell.Current.GoToAsync($"FolderDetailPage?sectionId={Uri.EscapeDataString(sub.Id)}");

    [RelayCommand]
    private async Task FabActionAsync()
    {
        if (_section is null) return;
        if (!CanWrite)
        {
            await ShowAlertAsync("Read-Only", "This folder cannot be modified with your current role or room status.");
            return;
        }

        switch (SelectedSegment)
        {
            case 0:
                await Shell.Current.GoToAsync($"NewPaymentPage?sectionId={Uri.EscapeDataString(_section.Id)}");
                break;
            case 1:
                await Shell.Current.GoToAsync($"AddExpensePage?sectionId={Uri.EscapeDataString(_section.Id)}");
                break;
            case 2:
                var first = await ShowPromptAsync("Add Student", "First Name:", "Next", "Cancel");
                if (string.IsNullOrWhiteSpace(first)) return;
                var last = await ShowPromptAsync("Add Student", "Last Name:", "Next", "Cancel");
                if (string.IsNullOrWhiteSpace(last)) return;
                var sn = await ShowPromptAsync("Add Student", "Student No. (6 digits after 02000, or leave blank):", "Add", "Cancel");
                try
                {
                    await _workspace.AddRosterStudentAsync(_room!.Id, _section.Id, first, last, sn);
                    await LoadAsync();
                }
                catch (DomainRuleException ex)
                {
                    await ShowAlertAsync("Invalid Student", ex.Message);
                }
                break;
        }
    }

    [RelayCommand]
    private async Task OpenReceiptAsync(Payment payment) =>
        await Shell.Current.GoToAsync($"ReceiptDetailPage?paymentId={Uri.EscapeDataString(payment.Id)}");

    [RelayCommand]
    private async Task VoidExpenseAsync(Expense expense)
    {
        if (!CanWrite || expense.IsVoided || _room is null) return;
        var reason = await ShowPromptAsync("Void Expense", $"Enter reason to void \"{expense.Title}\":", "Void", "Cancel");
        if (string.IsNullOrWhiteSpace(reason)) return;
        try
        {
            await _workspace.VoidExpenseAsync(_room.Id, expense.Id, reason);
            await LoadAsync();
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task CopyUnpaidListAsync()
    {
        var unpaid = _allRoster.Where(r => r.StatusKey == "Unpaid").Select(r => $"- {r.DisplayName}").ToList();
        var text = unpaid.Count == 0
            ? $"All roster students in {_section?.Name} have recorded payments."
            : $"Unpaid Students ({_section?.Name}):\n{string.Join('\n', unpaid)}";
        await Clipboard.Default.SetTextAsync(text);
        await ShowAlertAsync("Copied", $"Copied {unpaid.Count} unpaid student(s) to clipboard.");
    }

    [RelayCommand]
    private async Task OpenAddDisbursementAsync()
    {
        if (_section is null) return;
        await Shell.Current.GoToAsync($"AddDisbursementPage?sectionId={Uri.EscapeDataString(_section.Id)}");
    }

    [RelayCommand]
    private async Task ExportExcelAsync()
    {
        if (_room is null || _section is null) return;
        var entitlements = await _store.GetEntitlementsAsync();
        var gate = _featureGate.Check(Feature.ExcelExport, entitlements, _room);
        if (!gate.IsAllowed)
        {
            await HandleFeatureGateFailureAsync(gate);
            return;
        }

        await RunBusyAsync("Generating Excel report...", async () =>
        {
            var sections = await _store.GetSectionsAsync(_room.Id);
            var roomPayments = await _store.GetPaymentsByRoomAsync(_room.Id);
            var roomExpenses = await _store.GetExpensesByRoomAsync(_room.Id);
            var turnovers = await _store.GetTurnoversByRoomAsync(_room.Id);
            var logs = await _store.GetAuditLogsAsync(_room.Id);

            var summary = SectionFinancialCalculator.CalculateSummary(_section, sections, roomPayments, roomExpenses);
            var bytes = ExcelExportService.ExportSectionWorkbook(_section, summary, _allPayments, _allExpenses, turnovers, logs);
            var fileName = ExcelExportService.BuildExportFileName(_section.Name);

            using var stream = new MemoryStream(bytes);
            var saveResult = await CommunityToolkit.Maui.Storage.FileSaver.Default.SaveAsync(fileName, stream, CancellationToken.None);
            if (saveResult.IsSuccessful)
            {
                await _workspace.LogExcelExportedAsync(_room.Id, _section.Id, _section.Name, fileName);
                var tempPath = Path.Combine(FileSystem.CacheDirectory, fileName);
                await File.WriteAllBytesAsync(tempPath, bytes);
                var share = await ShowConfirmAsync("Exported", $"Saved {fileName}. Share this report now?", "Share", "Done");
                if (share)
                {
                    await Share.Default.RequestAsync(new ShareFileRequest
                    {
                        Title = fileName,
                        File = new ShareFile(tempPath)
                    });
                }
            }
        });
    }
}
