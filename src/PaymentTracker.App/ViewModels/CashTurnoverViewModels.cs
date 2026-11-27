using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.App.ViewModels;

public partial class DenominationRowViewModel : ObservableObject
{
    public string Key { get; }
    public string Label { get; }
    public decimal Value { get; }
    public bool IsCoin { get; }

    [ObservableProperty] private int _quantity;
    public string SubtotalText => CurrencyFormatter.FormatPhp(Value * Quantity);

    private readonly Action _onChanged;

    public DenominationRowViewModel(DenominationSpec spec, Action onChanged)
    {
        Key = spec.Key;
        Label = spec.Label;
        Value = spec.Value;
        IsCoin = spec.IsCoin;
        _onChanged = onChanged;
    }

    partial void OnQuantityChanged(int value)
    {
        if (value < 0)
        {
            Quantity = 0;
            return;
        }
        OnPropertyChanged(nameof(SubtotalText));
        _onChanged();
    }

    [RelayCommand]
    private void Increment() => Quantity++;

    [RelayCommand]
    private void Decrement() => Quantity = Math.Max(0, Quantity - 1);

    public DenominationCount ToModel() => new()
    {
        Key = Key,
        Label = Label,
        Value = Value,
        IsCoin = IsCoin,
        Quantity = Quantity
    };
}

public partial class CashCountViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly LedgerWorkspaceService _workspace;

    [ObservableProperty] private string _expectedText = "₱0.00";
    [ObservableProperty] private string _countedText = "₱0.00";
    [ObservableProperty] private string _varianceText = "₱0.00";
    [ObservableProperty] private string _varianceColorKey = "SuccessColor";
    [ObservableProperty] private string _note = string.Empty;
    [ObservableProperty] private bool _isGuestMode;
    [ObservableProperty] private bool _isOwnerInCloud;
    [ObservableProperty] private string _primaryActionLabel = "Turn Over to Owner";

    public ObservableCollection<DenominationRowViewModel> Denominations { get; } = [];
    public ObservableCollection<CashTurnover> Turnovers { get; } = [];

    private decimal _expectedAmount;
    private Room? _room;

    public CashCountViewModel(
        ILocalWorkspaceStore store,
        ISessionService session,
        LedgerWorkspaceService workspace)
    {
        _store = store;
        _session = session;
        _workspace = workspace;

        foreach (var spec in CashTurnoverService.StandardDenominations)
        {
            Denominations.Add(new DenominationRowViewModel(spec, RecalculateTotals));
        }
    }

    public async Task LoadAsync()
    {
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId)) return;
        _room = await _store.GetRoomAsync(roomId);
        if (_room is null) return;

        IsGuestMode = _session.Current.Mode == AccountMode.Guest || _room.IsLocalWorkspace;
        var role = await _workspace.GetCurrentUserRoleAsync(_room);
        IsOwnerInCloud = !IsGuestMode && role == RoomRole.Owner;
        PrimaryActionLabel = IsGuestMode ? "Close the Day (Save Snapshot)" : "Turn Over to Owner";

        var payments = await _store.GetPaymentsByRoomAsync(roomId);
        var expenses = await _store.GetExpensesByRoomAsync(roomId);
        var turnovers = await _store.GetTurnoversByRoomAsync(roomId);

        _expectedAmount = IsGuestMode
            ? CashTurnoverService.CalculateRoomCashOnHand(roomId, payments, expenses)
            : CashTurnoverService.CalculateCollectorCashOnHand(roomId, _session.Current.UserId, payments, expenses, turnovers);

        ExpectedText = CurrencyFormatter.FormatPhp(_expectedAmount);
        RecalculateTotals();

        Turnovers.Clear();
        foreach (var t in turnovers.OrderByDescending(x => x.CreatedAt))
        {
            Turnovers.Add(t);
        }
    }

    private void RecalculateTotals()
    {
        var counted = CashTurnoverService.SumDenominations(Denominations.Select(d => d.ToModel()));
        var variance = counted - _expectedAmount;
        CountedText = CurrencyFormatter.FormatPhp(counted);
        VarianceText = CurrencyFormatter.FormatPhp(variance);
        VarianceColorKey = variance == 0m ? "SuccessColor" : "WarningColor";
    }

    [RelayCommand]
    private async Task SubmitTurnoverAsync()
    {
        if (_room is null) return;
        try
        {
            await RunBusyAsync("Saving cash count...", async () =>
            {
                var created = await _workspace.SubmitCashTurnoverAsync(
                    _room.Id,
                    Denominations.Select(d => d.ToModel()).ToList(),
                    Note);

                foreach (var d in Denominations) d.Quantity = 0;
                Note = string.Empty;
                await LoadAsync();
                await Shell.Current.GoToAsync($"TurnoverDetailPage?turnoverId={Uri.EscapeDataString(created.Id)}");
            });
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Cannot Submit", ex.Message);
        }
    }

    [RelayCommand]
    private async Task OpenTurnoverAsync(CashTurnover turnover) =>
        await Shell.Current.GoToAsync($"TurnoverDetailPage?turnoverId={Uri.EscapeDataString(turnover.Id)}");
}

[QueryProperty(nameof(TurnoverId), "turnoverId")]
public partial class TurnoverDetailViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IReceiptRendererService _renderer;
    private readonly IGallerySaveService _gallerySave;

    [ObservableProperty] private string _turnoverId = string.Empty;
    [ObservableProperty] private string _slipNo = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _collectorName = string.Empty;
    [ObservableProperty] private string _expectedText = "₱0.00";
    [ObservableProperty] private string _countedText = "₱0.00";
    [ObservableProperty] private string _varianceText = "₱0.00";
    [ObservableProperty] private string _noteText = string.Empty;
    [ObservableProperty] private string _qrPayload = string.Empty;
    [ObservableProperty] private string _ownerCountInput = string.Empty;
    [ObservableProperty] private bool _canOwnerResolve;

    private CashTurnover? _turnover;
    private Room? _room;

    public TurnoverDetailViewModel(
        ILocalWorkspaceStore store,
        LedgerWorkspaceService workspace,
        IReceiptRendererService renderer,
        IGallerySaveService gallerySave)
    {
        _store = store;
        _workspace = workspace;
        _renderer = renderer;
        _gallerySave = gallerySave;
    }

    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(TurnoverId)) return;
        _turnover = await _store.GetTurnoverByIdAsync(TurnoverId);
        if (_turnover is null) return;
        _room = await _store.GetRoomAsync(_turnover.RoomId);
        if (_room is null) return;

        var role = await _workspace.GetCurrentUserRoleAsync(_room);
        CanOwnerResolve = role == RoomRole.Owner && _turnover.Status == TurnoverStatus.Submitted && !_room.IsArchived;

        SlipNo = _turnover.SlipNo;
        StatusText = _turnover.Status.ToString().ToUpperInvariant();
        CollectorName = _turnover.CollectorName;
        ExpectedText = CurrencyFormatter.FormatPhp(_turnover.ExpectedAmount);
        CountedText = CurrencyFormatter.FormatPhp(_turnover.CountedAmount);
        VarianceText = CurrencyFormatter.FormatPhp(_turnover.Variance);
        NoteText = string.IsNullOrWhiteSpace(_turnover.Note) ? "—" : _turnover.Note;
        QrPayload = _turnover.QrPayload;
        OwnerCountInput = _turnover.CountedAmount.ToString("0.00", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task ConfirmTurnoverAsync()
    {
        if (_turnover is null || _room is null) return;
        decimal? ownerCount = decimal.TryParse(OwnerCountInput, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
        var note = await ShowPromptAsync("Confirm Turnover", "Optional confirmation note:", "Confirm", "Cancel");
        if (note is null) return;

        try
        {
            await _workspace.ResolveCashTurnoverAsync(_room.Id, _turnover.Id, confirm: true, ownerCount, note);
            await LoadAsync();
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DisputeTurnoverAsync()
    {
        if (_turnover is null || _room is null) return;
        var reason = await ShowPromptAsync("Dispute Turnover", "Enter mandatory dispute reason:", "Dispute", "Cancel");
        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            decimal? ownerCount = decimal.TryParse(OwnerCountInput, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
            await _workspace.ResolveCashTurnoverAsync(_room.Id, _turnover.Id, confirm: false, ownerCount, reason);
            await LoadAsync();
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveSlipPngAsync()
    {
        if (_turnover is null || _room is null) return;
        var png = _renderer.RenderTurnoverSlipPng(_turnover, _room);
        var path = await _gallerySave.SavePngAsync(png, $"{_turnover.SlipNo}.png");
        await ShowAlertAsync("Turnover Slip Saved", $"Saved PNG slip to:\n{path}");
    }
}
