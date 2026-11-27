using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Design;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.App.ViewModels;

public partial class ScanViewModel : BaseViewModel
{
    private readonly LedgerWorkspaceService _workspace;
    private readonly IReceiptRendererService _renderer;

    [ObservableProperty] private bool _isScanning = true;
    [ObservableProperty] private bool _hasResult;
    [ObservableProperty] private string _verdictTitle = string.Empty;
    [ObservableProperty] private string _verdictSubtitle = string.Empty;
    [ObservableProperty] private string _verdictIcon = Icons.Verified;
    [ObservableProperty] private string _verdictColorKey = "SuccessColor";
    [ObservableProperty] private string _detailsText = string.Empty;
    [ObservableProperty] private string _manualQrInput = string.Empty;
    [ObservableProperty] private string? _matchedPaymentId;
    [ObservableProperty] private string? _matchedRoomInviteKey;

    public bool CanOpenMatchedReceipt => !string.IsNullOrWhiteSpace(MatchedPaymentId);
    public bool CanJoinScannedRoom => !string.IsNullOrWhiteSpace(MatchedRoomInviteKey);

    public ScanViewModel(LedgerWorkspaceService workspace, IReceiptRendererService renderer)
    {
        _workspace = workspace;
        _renderer = renderer;
    }

    partial void OnMatchedPaymentIdChanged(string? value) => OnPropertyChanged(nameof(CanOpenMatchedReceipt));
    partial void OnMatchedRoomInviteKeyChanged(string? value) => OnPropertyChanged(nameof(CanJoinScannedRoom));

    public async Task ProcessPayloadAsync(string rawPayload)
    {
        if (string.IsNullOrWhiteSpace(rawPayload)) return;
        IsScanning = false;

        var res = await _workspace.VerifyQrPayloadAsync(rawPayload);
        HasResult = true;
        VerdictTitle = res.Title;
        VerdictSubtitle = res.Subtitle;
        MatchedPaymentId = res.Payment?.Id;
        MatchedRoomInviteKey = res.RoomInviteKey;

        (VerdictIcon, VerdictColorKey) = res.Verdict switch
        {
            QrVerificationVerdict.AuthenticAndValid => (Icons.Verified, "SuccessColor"),
            QrVerificationVerdict.AuthenticButVoided => (Icons.Warning, "WarningColor"),
            _ => (Icons.GppBad, "DangerColor")
        };

        if (res.Payment is { } p)
        {
            DetailsText = $"Receipt: {p.ReceiptNo}\nStudent: {p.FullName}\nAmount: {CurrencyFormatter.FormatPhp(p.Amount)} ({p.PaymentMode})\nFolder: {p.SectionName}\nRecorded by: {p.ActorAttribution}";
        }
        else if (res.Turnover is { } t)
        {
            DetailsText = $"Slip: {t.SlipNo}\nCollector: {t.CollectorName}\nCounted: {CurrencyFormatter.FormatPhp(t.CountedAmount)}\nExpected: {CurrencyFormatter.FormatPhp(t.ExpectedAmount)}\nStatus: {t.Status}";
        }
        else
        {
            DetailsText = string.Empty;
        }
    }

    [RelayCommand]
    private async Task PickFromGalleryAsync()
    {
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Pick QR Receipt Image",
                FileTypes = FilePickerFileType.Images
            });
            if (file is null) return;

            await using var stream = await file.OpenReadAsync();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            var payload = _renderer.DecodeQrFromImageBytes(ms.ToArray());
            if (string.IsNullOrWhiteSpace(payload))
            {
                await ProcessPayloadAsync(string.Empty);
                HasResult = true;
                VerdictTitle = "No QR Code Detected";
                VerdictSubtitle = "Could not decode a QR code from the selected image.";
                VerdictIcon = Icons.GppBad;
                VerdictColorKey = "DangerColor";
                DetailsText = string.Empty;
                return;
            }

            await ProcessPayloadAsync(payload);
        }
        catch (Exception ex)
        {
            await ShowAlertAsync("Scan Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task VerifyManualInputAsync()
    {
        await ProcessPayloadAsync(ManualQrInput);
    }

    [RelayCommand]
    private void ScanAgain()
    {
        HasResult = false;
        MatchedPaymentId = null;
        MatchedRoomInviteKey = null;
        IsScanning = true;
    }

    [RelayCommand]
    private async Task OpenMatchedReceiptAsync()
    {
        if (string.IsNullOrWhiteSpace(MatchedPaymentId)) return;
        await Shell.Current.GoToAsync($"ReceiptDetailPage?paymentId={Uri.EscapeDataString(MatchedPaymentId)}");
    }

    [RelayCommand]
    private async Task OpenJoinWithKeyAsync()
    {
        if (string.IsNullOrWhiteSpace(MatchedRoomInviteKey)) return;
        await Shell.Current.GoToAsync($"CreateJoinRoomPage?mode=join&roomKey={Uri.EscapeDataString(MatchedRoomInviteKey)}");
    }
}

public sealed record ActivityGroupItem(
    string DayHeader,
    IReadOnlyList<AuditLog> Items);

public partial class ActivityViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;

    [ObservableProperty] private string _selectedCategoryFilter = "All";
    [ObservableProperty] private string _selectedMemberFilter = "All Members";
    [ObservableProperty] private string _searchQuery = string.Empty;

    public IReadOnlyList<string> CategoryFilters { get; } =
    [
        "All", "Payments", "Expenses", "Folders", "Voided", "Members", "Security", "Cash"
    ];

    public ObservableCollection<string> MemberFilters { get; } = ["All Members"];
    public ObservableCollection<AuditLog> FilteredLogs { get; } = [];

    private List<AuditLog> _allLogs = [];

    public ActivityViewModel(ILocalWorkspaceStore store, ISessionService session)
    {
        _store = store;
        _session = session;
    }

    partial void OnSelectedCategoryFilterChanged(string value) => ApplyFilter();
    partial void OnSelectedMemberFilterChanged(string value) => ApplyFilter();
    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    public async Task LoadAsync()
    {
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId))
        {
            _allLogs = [];
            ApplyFilter();
            return;
        }

        _allLogs = (await _store.GetAuditLogsAsync(roomId)).OrderByDescending(l => l.CreatedAt).ToList();
        var members = _allLogs.Select(l => l.ActorName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().OrderBy(n => n);

        MemberFilters.Clear();
        MemberFilters.Add("All Members");
        foreach (var m in members)
        {
            MemberFilters.Add(m);
        }

        ApplyFilter();
    }

    [RelayCommand]
    private void SetCategoryFilter(string cat) => SelectedCategoryFilter = cat;

    private void ApplyFilter()
    {
        FilteredLogs.Clear();
        var q = SearchQuery?.Trim() ?? string.Empty;

        foreach (var log in _allLogs)
        {
            if (SelectedMemberFilter != "All Members" &&
                !string.Equals(log.ActorName, SelectedMemberFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!MatchesCategory(log.ActionType, SelectedCategoryFilter))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(q) &&
                !log.Details.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !(log.ReceiptNo ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !log.ActorName.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            FilteredLogs.Add(log);
        }
    }

    private static bool MatchesCategory(string action, string filter) => filter switch
    {
        "All" => true,
        "Payments" => action.StartsWith("PAYMENT_", StringComparison.Ordinal) || action == AuditActions.ReceiptEdited || action.StartsWith("DUPLICATE_", StringComparison.Ordinal),
        "Expenses" => action.StartsWith("EXPENSE_", StringComparison.Ordinal),
        "Folders" => action.StartsWith("FOLDER_", StringComparison.Ordinal),
        "Voided" => action.Contains("VOIDED", StringComparison.Ordinal),
        "Members" => action.StartsWith("MEMBER_", StringComparison.Ordinal) || action.Contains("MEMBER", StringComparison.Ordinal),
        "Security" => action.StartsWith("SECURITY_", StringComparison.Ordinal) || action == AuditActions.QrVerificationFailed,
        "Cash" => action.StartsWith("CASH_TURNOVER_", StringComparison.Ordinal),
        _ => true
    };
}
