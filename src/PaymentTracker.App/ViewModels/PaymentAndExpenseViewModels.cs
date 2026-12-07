using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.App.ViewModels;

[QueryProperty(nameof(SectionId), "sectionId")]
public partial class NewPaymentViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IProofImageService _proofService;
    private readonly SyncEngine _syncEngine;

    [ObservableProperty] private string _sectionId = string.Empty;
    [ObservableProperty] private string _sectionName = string.Empty;
    [ObservableProperty] private string _firstName = string.Empty;
    [ObservableProperty] private string _lastName = string.Empty;
    [ObservableProperty] private string _studentNumberSuffix = string.Empty;
    [ObservableProperty] private string _purpose = string.Empty;
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private string _selectedMode = PaymentValidationHelper.ProviderCash;
    [ObservableProperty] private string _customProviderName = string.Empty;
    [ObservableProperty] private string _referenceNumber = string.Empty;
    [ObservableProperty] private string? _localProofPath;
    [ObservableProperty] private string _errorText = string.Empty;
    [ObservableProperty] private string _duplicateBannerText = string.Empty;
    [ObservableProperty] private bool _hasDuplicateBanner;
    [ObservableProperty] private string _identityLabel = "Student No. (Optional)";
    [ObservableProperty] private string _identityPrefix = "02000";
    [ObservableProperty] private bool _hasIdentityPrefix = true;
    [ObservableProperty] private string _identityPlaceholder = "e.g., 02000123456";
    [ObservableProperty] private bool _isBulkMode;
    [ObservableProperty] private string _bulkPayerName = string.Empty;
    [ObservableProperty] private string _bulkPlayersCsv = string.Empty;
    [ObservableProperty] private string _draftCategoryName = "Props";
    [ObservableProperty] private string _draftItemName = string.Empty;
    [ObservableProperty] private string _draftItemQtyText = "1";
    [ObservableProperty] private string _draftItemPriceText = string.Empty;
    [ObservableProperty] private string _draftTotalText = "₱0.00";

    public ObservableCollection<string> EnabledModes { get; } = [];
    public ObservableCollection<RosterStudent> RosterMatches { get; } = [];
    public ObservableCollection<PaymentItem> DraftItems { get; } = [];

    public bool IsOnlineMode => PaymentValidationHelper.IsOnline(SelectedMode);
    public bool IsOtherOnlineMode => string.Equals(SelectedMode, PaymentValidationHelper.ProviderOtherOnline, StringComparison.OrdinalIgnoreCase);
    public bool HasProofImage => !string.IsNullOrWhiteSpace(LocalProofPath) && File.Exists(LocalProofPath);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);
    public bool IsSingleMode => !IsBulkMode;
    public bool HasDraftItems => DraftItems.Count > 0;

    private Room? _room;
    private Section? _section;
    private IdentityFormatPolicy _policy = IdentityFormatPolicy.CreateDefaultSti();
    private List<Payment> _sectionPayments = [];

    public NewPaymentViewModel(
        ILocalWorkspaceStore store,
        LedgerWorkspaceService workspace,
        IProofImageService proofService,
        SyncEngine syncEngine)
    {
        _store = store;
        _workspace = workspace;
        _proofService = proofService;
        _syncEngine = syncEngine;
    }

    partial void OnSelectedModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsOnlineMode));
        OnPropertyChanged(nameof(IsOtherOnlineMode));
    }

    partial void OnLocalProofPathChanged(string? value) => OnPropertyChanged(nameof(HasProofImage));
    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsBulkModeChanged(bool value) => OnPropertyChanged(nameof(IsSingleMode));
    partial void OnFirstNameChanged(string value) => EvaluateInlineDuplicatePreview();
    partial void OnLastNameChanged(string value) => EvaluateInlineDuplicatePreview();
    partial void OnStudentNumberSuffixChanged(string value) => EvaluateInlineDuplicatePreview();
    partial void OnPurposeChanged(string value) => EvaluateInlineDuplicatePreview();

    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(SectionId)) return;
        _section = await _store.GetSectionAsync(SectionId);
        if (_section is null) return;
        _room = await _store.GetRoomAsync(_section.RoomId);
        if (_room is null) return;

        _policy = await _workspace.GetEffectiveIdentityPolicyAsync(_room);
        IdentityLabel = _policy.Required ? $"{_policy.Label} (Required)" : $"{_policy.Label} (Optional)";
        IdentityPrefix = _policy.Prefix ?? string.Empty;
        HasIdentityPrefix = !string.IsNullOrWhiteSpace(IdentityPrefix);
        IdentityPlaceholder = string.IsNullOrWhiteSpace(_policy.Example) ? "Enter ID" : $"e.g., {_policy.Example}";

        SectionName = _section.Name;
        if (_section.TargetFeeAmount > 0m && string.IsNullOrWhiteSpace(AmountText))
        {
            AmountText = _section.TargetFeeAmount.ToString("0.00", CultureInfo.InvariantCulture);
            Purpose = _section.Name;
        }

        EnabledModes.Clear();
        foreach (var mode in _room.GetEnabledPaymentModesList())
        {
            EnabledModes.Add(mode);
        }
        if (EnabledModes.Count > 0 && !EnabledModes.Contains(SelectedMode))
        {
            SelectedMode = EnabledModes[0];
        }

        _sectionPayments = (await _store.GetPaymentsBySectionAsync(_section.Id)).ToList();
        var roster = await _store.GetRosterBySectionAsync(_section.Id);
        RosterMatches.Clear();
        foreach (var st in roster)
        {
            RosterMatches.Add(st);
        }
    }

    private void EvaluateInlineDuplicatePreview()
    {
        if (_section is null || string.IsNullOrWhiteSpace(FirstName) || string.IsNullOrWhiteSpace(LastName))
        {
            HasDuplicateBanner = false;
            DuplicateBannerText = string.Empty;
            return;
        }

        var (_, normSn, _) = PaymentValidationHelper.ValidateAndNormalizeIdentity(StudentNumberSuffix, _policy);
        var check = DuplicatePaymentGuard.CheckDuplicate(
            _sectionPayments, _section.Id, normSn, FirstName, LastName, Purpose, _section.TargetFeeAmount);

        if (!check.HasDuplicate || check.ExistingPayment is null)
        {
            HasDuplicateBanner = false;
            DuplicateBannerText = string.Empty;
            return;
        }

        HasDuplicateBanner = true;
        DuplicateBannerText = check.IsPartialPayment
            ? $"Partial balance found ({check.ExistingPayment.ReceiptNo}): Remaining {CurrencyFormatter.FormatPhp(check.ExistingPayment.RemainingBalance)}"
            : $"Existing receipt found ({check.ExistingPayment.ReceiptNo}): {CurrencyFormatter.FormatPhp(check.ExistingPayment.Amount)} by {check.ExistingPayment.ActorAttribution}";
    }

    [RelayCommand]
    private void SelectRosterStudent(RosterStudent student)
    {
        FirstName = student.FirstName;
        LastName = student.LastName;
        if (!string.IsNullOrWhiteSpace(student.StudentNumber) && student.StudentNumber.StartsWith("02000", StringComparison.Ordinal))
        {
            StudentNumberSuffix = student.StudentNumber[5..];
        }
        else
        {
            StudentNumberSuffix = student.StudentNumber ?? string.Empty;
        }
    }

    [RelayCommand]
    private void SelectPaymentMode(string mode) => SelectedMode = mode;

    [RelayCommand]
    private void AddDraftItem()
    {
        ErrorText = string.Empty;
        if (string.IsNullOrWhiteSpace(DraftItemName))
        {
            ErrorText = "Enter an item name to add.";
            return;
        }
        if (!decimal.TryParse(DraftItemPriceText, NumberStyles.Number, CultureInfo.InvariantCulture, out var price) || price <= 0m)
        {
            ErrorText = "Enter a unit price greater than ₱0.00.";
            return;
        }
        var qty = int.TryParse(DraftItemQtyText, out var q) && q > 0 ? q : 1;
        var catName = string.IsNullOrWhiteSpace(DraftCategoryName) ? "General" : DraftCategoryName.Trim();
        DraftItems.Add(new PaymentItem
        {
            CategoryId = catName.ToLowerInvariant().Replace(' ', '_'),
            CategoryName = catName,
            ItemName = DraftItemName.Trim(),
            Quantity = qty,
            UnitPrice = price,
            LineTotal = price * qty
        });
        DraftItemName = string.Empty;
        DraftItemQtyText = "1";
        DraftItemPriceText = string.Empty;
        RefreshDraftTotals();
    }

    [RelayCommand]
    private void RemoveDraftItem(PaymentItem item)
    {
        DraftItems.Remove(item);
        RefreshDraftTotals();
    }

    private void RefreshDraftTotals()
    {
        OnPropertyChanged(nameof(HasDraftItems));
        var sum = DraftItems.Sum(i => i.LineTotal);
        DraftTotalText = CurrencyFormatter.FormatPhp(sum);
        if (DraftItems.Count > 0)
        {
            AmountText = sum.ToString("0.00", CultureInfo.InvariantCulture);
            Purpose = string.Join(", ", DraftItems.Select(i => i.Quantity > 1 ? $"{i.ItemName} x{i.Quantity}" : i.ItemName));
        }
    }

    [RelayCommand]
    private async Task PickProofFromGalleryAsync()
    {
        try
        {
            var photos = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { Title = "Select Proof of Payment", SelectionLimit = 1 });
            var result = photos.FirstOrDefault();
            if (result is null) return;
            await using var stream = await result.OpenReadAsync();
            LocalProofPath = await _proofService.SaveCompressedProofAsync(stream, "payment_proofs", "PROOF");
        }
        catch (Exception ex)
        {
            await ShowAlertAsync("Image Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task CaptureProofCameraAsync()
    {
        try
        {
            if (!MediaPicker.Default.IsCaptureSupported)
            {
                await ShowAlertAsync("Camera Unavailable", "Camera capture is not supported on this device. Use gallery upload instead.");
                return;
            }
            var result = await MediaPicker.Default.CapturePhotoAsync();
            if (result is null) return;
            await using var stream = await result.OpenReadAsync();
            LocalProofPath = await _proofService.SaveCompressedProofAsync(stream, "payment_proofs", "PROOF");
        }
        catch (Exception ex)
        {
            await ShowAlertAsync("Camera Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SavePaymentAsync()
    {
        ErrorText = string.Empty;
        if (_room is null || _section is null) return;

        if (!decimal.TryParse(AmountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0m)
        {
            ErrorText = "Enter a valid amount greater than ₱0.00.";
            return;
        }

        var effectiveMode = IsOtherOnlineMode && !string.IsNullOrWhiteSpace(CustomProviderName)
            ? CustomProviderName.Trim()
            : SelectedMode;

        if (IsBulkMode)
        {
            var players = new List<(string FirstName, string LastName, string? StudentNumber, IReadOnlyList<PaymentItem> Items)>();
            var sharedItems = DraftItems.Count > 0
                ? DraftItems.ToList()
                : new List<PaymentItem>
                {
                    new()
                    {
                        CategoryId = "general",
                        CategoryName = "General",
                        ItemName = string.IsNullOrWhiteSpace(Purpose) ? _section.Name : Purpose.Trim(),
                        Quantity = 1,
                        UnitPrice = amount,
                        LineTotal = amount
                    }
                };
            foreach (var rawLine in (BulkPlayersCsv ?? string.Empty).Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = rawLine.Split(',').Select(x => x.Trim()).ToArray();
                if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[0]) && !string.IsNullOrWhiteSpace(parts[1]))
                {
                    players.Add((parts[0], parts[1], parts.Length >= 3 ? parts[2] : null, sharedItems));
                }
            }
            if (players.Count == 0)
            {
                ErrorText = "Enter at least one player line: FirstName,LastName,IdNo";
                return;
            }
            try
            {
                await RunBusyAsync($"Issuing {players.Count} unique QR receipts...", async () =>
                {
                    var (batch, children) = await _workspace.RecordBulkBatchPaymentsAsync(
                        _room.Id, _section.Id, BulkPayerName, effectiveMode, ReferenceNumber, LocalProofPath, players);
                    _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
                    await ShowAlertAsync("Bulk Receipts Issued", $"Batch {batch.BatchReceiptNo} created {children.Count} uniquely signed receipts.");
                    if (children.Count > 0)
                    {
                        await Shell.Current.GoToAsync($"../ReceiptDetailPage?paymentId={Uri.EscapeDataString(children[0].Id)}");
                    }
                });
            }
            catch (DomainRuleException ex)
            {
                ErrorText = ex.Message;
            }
            return;
        }

        var policy = await _workspace.GetEffectiveIdentityPolicyAsync(_room);
        var (snValid, normSn, snErr) = PaymentValidationHelper.ValidateAndNormalizeIdentity(StudentNumberSuffix, policy);
        if (!snValid)
        {
            ErrorText = snErr!;
            return;
        }

        var (proofValid, proofErr) = PaymentValidationHelper.ValidateOnlineProof(
            effectiveMode, ReferenceNumber, HasProofImage, _room.RequireProofPhotoForOnline);
        if (!proofValid)
        {
            ErrorText = proofErr!;
            return;
        }

        if (DraftItems.Count > 0)
        {
            try
            {
                await RunBusyAsync("Issuing multi-item signed QR receipt...", async () =>
                {
                    var created = await _workspace.RecordMultiItemPaymentAsync(
                        _room.Id, _section.Id, FirstName, LastName, StudentNumberSuffix, DraftItems.ToList(), effectiveMode, ReferenceNumber, LocalProofPath);
                    _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
                    await Shell.Current.GoToAsync($"../ReceiptDetailPage?paymentId={Uri.EscapeDataString(created.Id)}");
                });
            }
            catch (DomainRuleException ex)
            {
                ErrorText = ex.Message;
            }
            return;
        }

        var dup = DuplicatePaymentGuard.CheckDuplicate(
            _sectionPayments, _section.Id, normSn, FirstName, LastName, Purpose, _section.TargetFeeAmount);

        string? overrideReason = null;
        if (dup.HasDuplicate && dup.ExistingPayment is not null)
        {
            if (dup.IsPartialPayment)
            {
                var apply = await ShowConfirmAsync(
                    "Partial Payment Found",
                    $"{dup.ExistingPayment.FullName} has remaining balance {CurrencyFormatter.FormatPhp(dup.ExistingPayment.RemainingBalance)} on receipt {dup.ExistingPayment.ReceiptNo}. Apply {CurrencyFormatter.FormatPhp(amount)} toward remaining balance?",
                    "Apply Toward Balance",
                    "Cancel");
                if (!apply) return;

                await RunBusyAsync("Applying installment...", async () =>
                {
                    var updated = await _workspace.ApplyInstallmentToPartialAsync(
                        _room.Id, dup.ExistingPayment, amount, effectiveMode, ReferenceNumber, LocalProofPath);
                    _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
                    await Shell.Current.GoToAsync($"../ReceiptDetailPage?paymentId={Uri.EscapeDataString(updated.Id)}");
                });
                return;
            }

            var page = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page is null) return;

            var choice = await page.DisplayActionSheetAsync(
                $"Duplicate Payment Blocked — {dup.ExistingPayment.FullName} already paid {CurrencyFormatter.FormatPhp(dup.ExistingPayment.Amount)} ({dup.ExistingPayment.ReceiptNo}) recorded by {dup.ExistingPayment.ActorAttribution} on {CurrencyFormatter.FormatDateTime(dup.ExistingPayment.CreatedAt)}.",
                "Cancel",
                null,
                "View Existing Receipt",
                "Record Separate Item (Override)");

            if (choice == "View Existing Receipt")
            {
                await _workspace.LogDuplicateBlockedAsync(_room.Id, _section.Id, _section.Name, dup.ExistingPayment);
                await Shell.Current.GoToAsync($"../ReceiptDetailPage?paymentId={Uri.EscapeDataString(dup.ExistingPayment.Id)}");
                return;
            }
            if (choice != "Record Separate Item (Override)")
            {
                await _workspace.LogDuplicateBlockedAsync(_room.Id, _section.Id, _section.Name, dup.ExistingPayment);
                return;
            }

            overrideReason = await ShowPromptAsync(
                "Duplicate Override Reason",
                "Enter mandatory reason for recording a separate receipt:",
                "Save Receipt",
                "Cancel",
                "e.g., 2nd shirt order");
            if (string.IsNullOrWhiteSpace(overrideReason) || overrideReason.Trim().Length < 4)
            {
                await ShowAlertAsync("Reason Required", "Override reason must be at least 4 characters.");
                return;
            }
        }

        try
        {
            await RunBusyAsync("Issuing signed QR receipt...", async () =>
            {
                var created = await _workspace.RecordPaymentAsync(
                    _room.Id,
                    _section.Id,
                    FirstName,
                    LastName,
                    StudentNumberSuffix,
                    Purpose,
                    amount,
                    effectiveMode,
                    ReferenceNumber,
                    LocalProofPath,
                    overrideReason);

                _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
                await Shell.Current.GoToAsync($"../ReceiptDetailPage?paymentId={Uri.EscapeDataString(created.Id)}");
            });
        }
        catch (DomainRuleException ex)
        {
            ErrorText = ex.Message;
        }
    }
}

[QueryProperty(nameof(PaymentId), "paymentId")]
public partial class EditReceiptViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IProofImageService _proofService;
    private readonly SyncEngine _syncEngine;

    [ObservableProperty] private string _paymentId = string.Empty;
    [ObservableProperty] private string _receiptNo = string.Empty;
    [ObservableProperty] private string _firstName = string.Empty;
    [ObservableProperty] private string _lastName = string.Empty;
    [ObservableProperty] private string _studentNumberSuffix = string.Empty;
    [ObservableProperty] private string _purpose = string.Empty;
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private string _selectedMode = PaymentValidationHelper.ProviderCash;
    [ObservableProperty] private string _referenceNumber = string.Empty;
    [ObservableProperty] private string? _localProofPath;
    [ObservableProperty] private string _editReason = string.Empty;
    [ObservableProperty] private string _errorText = string.Empty;

    public ObservableCollection<string> QuickReasons { get; } =
    [
        "Typo in Name",
        "Wrong Amount",
        "Wrong Payment Mode",
        "Updated Proof Photo",
        "Wrong Reference ID",
        "Other"
    ];

    public ObservableCollection<string> EnabledModes { get; } = [];
    public bool IsOnlineMode => PaymentValidationHelper.IsOnline(SelectedMode);
    public bool HasProofImage => !string.IsNullOrWhiteSpace(LocalProofPath) && File.Exists(LocalProofPath);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    private Payment? _payment;
    private Room? _room;

    public EditReceiptViewModel(
        ILocalWorkspaceStore store,
        LedgerWorkspaceService workspace,
        IProofImageService proofService,
        SyncEngine syncEngine)
    {
        _store = store;
        _workspace = workspace;
        _proofService = proofService;
        _syncEngine = syncEngine;
    }

    partial void OnSelectedModeChanged(string value) => OnPropertyChanged(nameof(IsOnlineMode));
    partial void OnLocalProofPathChanged(string? value) => OnPropertyChanged(nameof(HasProofImage));
    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(PaymentId)) return;
        _payment = await _store.GetPaymentByIdAsync(PaymentId);
        if (_payment is null) return;
        _room = await _store.GetRoomAsync(_payment.RoomId);
        if (_room is null) return;

        ReceiptNo = _payment.ReceiptNo;
        FirstName = _payment.FirstName;
        LastName = _payment.LastName;
        StudentNumberSuffix = _payment.StudentNumber ?? string.Empty;
        Purpose = _payment.Purpose;
        AmountText = _payment.Amount.ToString("0.00", CultureInfo.InvariantCulture);
        SelectedMode = _payment.PaymentMode;
        ReferenceNumber = _payment.ReferenceNumber ?? string.Empty;
        LocalProofPath = _payment.LocalProofPath;

        EnabledModes.Clear();
        foreach (var m in _room.GetEnabledPaymentModesList())
        {
            EnabledModes.Add(m);
        }
    }

    [RelayCommand]
    private void SelectQuickReason(string reason) => EditReason = reason;

    [RelayCommand]
    private void SelectMode(string mode) => SelectedMode = mode;

    [RelayCommand]
    private async Task PickProofAsync()
    {
        try
        {
            var photos = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { Title = "Select Proof Image", SelectionLimit = 1 });
            var result = photos.FirstOrDefault();
            if (result is null) return;
            await using var stream = await result.OpenReadAsync();
            LocalProofPath = await _proofService.SaveCompressedProofAsync(stream, "payment_proofs", "PROOF");
        }
        catch (Exception ex)
        {
            await ShowAlertAsync("Image Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveChangesAsync()
    {
        ErrorText = string.Empty;
        if (_payment is null || _room is null) return;

        if (!decimal.TryParse(AmountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0m)
        {
            ErrorText = "Enter a valid amount.";
            return;
        }

        try
        {
            await RunBusyAsync("Re-signing receipt...", async () =>
            {
                await _workspace.EditPaymentAsync(
                    _room.Id,
                    _payment.Id,
                    FirstName,
                    LastName,
                    StudentNumberSuffix,
                    Purpose,
                    amount,
                    SelectedMode,
                    ReferenceNumber,
                    LocalProofPath,
                    EditReason);
                _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
                await Shell.Current.GoToAsync("..");
            });
        }
        catch (DomainRuleException ex)
        {
            ErrorText = ex.Message;
        }
    }
}

[QueryProperty(nameof(PaymentId), "paymentId")]
public partial class ReceiptDetailViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IReceiptRendererService _renderer;
    private readonly IGallerySaveService _gallerySave;

    [ObservableProperty] private string _paymentId = string.Empty;
    [ObservableProperty] private string _roomTitle = string.Empty;
    [ObservableProperty] private string _orgSubtitle = string.Empty;
    [ObservableProperty] private string _statusLabel = "PAID";
    [ObservableProperty] private string _statusColorKey = "SuccessColor";
    [ObservableProperty] private bool _isEdited;
    [ObservableProperty] private string _receiptNo = string.Empty;
    [ObservableProperty] private string _amountText = "₱0.00";
    [ObservableProperty] private string _studentName = string.Empty;
    [ObservableProperty] private string _studentNumber = "—";
    [ObservableProperty] private string _folderName = string.Empty;
    [ObservableProperty] private string _purpose = string.Empty;
    [ObservableProperty] private string _paymentMode = string.Empty;
    [ObservableProperty] private string _referenceDisplay = "N/A";
    [ObservableProperty] private string _remainingBalanceText = "₱0.00";
    [ObservableProperty] private bool _isPartial;
    [ObservableProperty] private bool _isVoided;
    [ObservableProperty] private string _voidDetails = string.Empty;
    [ObservableProperty] private string _recordedByText = string.Empty;
    [ObservableProperty] private string _issuedDateText = string.Empty;
    [ObservableProperty] private string _footerNote = string.Empty;
    [ObservableProperty] private string _qrPayload = string.Empty;
    [ObservableProperty] private string? _proofImagePath;
    [ObservableProperty] private bool _hasProofImage;
    [ObservableProperty] private bool _canEditOrVoid;
    [ObservableProperty] private bool _hasLineItems;

    public ObservableCollection<AuditLog> EditHistory { get; } = [];
    public ObservableCollection<PaymentItem> LineItems { get; } = [];

    private Payment? _payment;
    private Room? _room;

    public ReceiptDetailViewModel(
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
        if (string.IsNullOrWhiteSpace(PaymentId)) return;
        _payment = await _store.GetPaymentByIdAsync(PaymentId);
        if (_payment is null) return;
        _room = await _store.GetRoomAsync(_payment.RoomId);
        if (_room is null) return;

        var role = await _workspace.GetCurrentUserRoleAsync(_room);
        CanEditOrVoid = !_room.IsArchived && !_payment.IsVoided && role != RoomRole.Auditor;

        RoomTitle = _room.Name;
        OrgSubtitle = _room.OrganizationSubtitle;
        StatusLabel = _payment.Status.ToString().ToUpperInvariant();
        IsEdited = _payment.IsEdited;
        ReceiptNo = _payment.ReceiptNo;
        AmountText = CurrencyFormatter.FormatPhp(_payment.Amount);
        StudentName = _payment.FullName;
        StudentNumber = string.IsNullOrWhiteSpace(_payment.StudentNumber) ? "—" : _payment.StudentNumber;
        FolderName = _payment.SectionName;
        Purpose = _payment.Purpose;
        PaymentMode = _payment.PaymentMode;

        HasProofImage = !string.IsNullOrWhiteSpace(_payment.LocalProofPath) && File.Exists(_payment.LocalProofPath);
        ProofImagePath = HasProofImage ? _payment.LocalProofPath : null;
        ReferenceDisplay = PaymentValidationHelper.FormatReferenceDisplay(
            _payment.PaymentMode, _payment.ReferenceNumber, HasProofImage || !string.IsNullOrWhiteSpace(_payment.RemoteProofUrl));

        IsPartial = _payment.IsPartial;
        RemainingBalanceText = CurrencyFormatter.FormatPhp(_payment.RemainingBalance);
        IsVoided = _payment.IsVoided;
        VoidDetails = IsVoided
            ? $"Voided on {CurrencyFormatter.FormatDateTime(_payment.VoidedAt ?? 0)}: {_payment.VoidReason}"
            : string.Empty;

        RecordedByText = $"Recorded by {_payment.ActorAttribution}";
        IssuedDateText = CurrencyFormatter.FormatDateTime(_payment.CreatedAt);
        FooterNote = _room.ReceiptFooterNote;
        QrPayload = _payment.QrPayload;

        var logs = await _store.GetAuditLogsAsync(_room.Id);
        EditHistory.Clear();
        foreach (var log in logs.Where(l =>
                     string.Equals(l.ReceiptNo, _payment.ReceiptNo, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(l.ActionType, AuditActions.ReceiptEdited, StringComparison.Ordinal)))
        {
            EditHistory.Add(log);
        }

        var payItems = await _store.GetPaymentItemsAsync(_payment.Id);
        _payment.Items = payItems.ToList();
        LineItems.Clear();
        foreach (var pi in payItems) LineItems.Add(pi);
        HasLineItems = LineItems.Count > 0;
    }

    [RelayCommand]
    private async Task SavePngAsync()
    {
        if (_payment is null || _room is null) return;
        await RunBusyAsync("Rendering receipt PNG...", async () =>
        {
            var png = _renderer.RenderPaymentReceiptPng(_payment, _room);
            var saved = await _gallerySave.SavePngAsync(png, $"{_payment.ReceiptNo}.png");
            await ShowAlertAsync("Receipt Saved", $"Saved PNG receipt to:\n{saved}");
        });
    }

    [RelayCommand]
    private async Task SharePngAsync()
    {
        if (_payment is null || _room is null) return;
        await RunBusyAsync("Preparing receipt image...", async () =>
        {
            var png = _renderer.RenderPaymentReceiptPng(_payment, _room);
            var tempFile = Path.Combine(FileSystem.CacheDirectory, $"{_payment.ReceiptNo}.png");
            await File.WriteAllBytesAsync(tempFile, png);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = $"Receipt {_payment.ReceiptNo}",
                File = new ShareFile(tempFile)
            });
        });
    }

    [RelayCommand]
    private async Task EditReceiptAsync()
    {
        if (_payment is null || !CanEditOrVoid) return;
        await Shell.Current.GoToAsync($"EditReceiptPage?paymentId={Uri.EscapeDataString(_payment.Id)}");
    }

    [RelayCommand]
    private async Task VoidReceiptAsync()
    {
        if (_payment is null || _room is null || !CanEditOrVoid) return;
        var reason = await ShowPromptAsync("Void Receipt", $"Enter mandatory void reason for {_payment.ReceiptNo}:", "Void Receipt", "Cancel", "e.g., Duplicate entry");
        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            await _workspace.VoidPaymentAsync(_room.Id, _payment.Id, reason);
            await LoadAsync();
        }
        catch (DomainRuleException ex)
        {
            await ShowAlertAsync("Cannot Void", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ViewEditHistoryAsync()
    {
        if (EditHistory.Count == 0)
        {
            await ShowAlertAsync("Edit History", "This receipt has never been edited.");
            return;
        }
        var summary = string.Join("\n\n", EditHistory.Select(h =>
            $"{CurrencyFormatter.FormatDateTime(h.CreatedAt)} • {h.ActorAttribution}\n{h.Details}"));
        await ShowAlertAsync("Receipt Edit History", summary);
    }
}

[QueryProperty(nameof(SectionId), "sectionId")]
public partial class AddExpenseViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IProofImageService _proofService;
    private readonly SyncEngine _syncEngine;

    [ObservableProperty] private string _sectionId = string.Empty;
    [ObservableProperty] private string _sectionName = string.Empty;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private ExpenseCategory _selectedCategory = ExpenseCategory.Supplies;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private bool _paidFromCash = true;
    [ObservableProperty] private string? _localProofPath;
    [ObservableProperty] private string _errorText = string.Empty;

    public IReadOnlyList<ExpenseCategory> Categories { get; } = Enum.GetValues<ExpenseCategory>();
    public bool HasProof => !string.IsNullOrWhiteSpace(LocalProofPath) && File.Exists(LocalProofPath);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    private Section? _section;

    public AddExpenseViewModel(
        ILocalWorkspaceStore store,
        LedgerWorkspaceService workspace,
        IProofImageService proofService,
        SyncEngine syncEngine)
    {
        _store = store;
        _workspace = workspace;
        _proofService = proofService;
        _syncEngine = syncEngine;
    }

    partial void OnLocalProofPathChanged(string? value) => OnPropertyChanged(nameof(HasProof));
    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(SectionId)) return;
        _section = await _store.GetSectionAsync(SectionId);
        SectionName = _section?.Name ?? string.Empty;
    }

    [RelayCommand]
    private async Task PickProofAsync()
    {
        try
        {
            var photos = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { Title = "Select Expense Receipt", SelectionLimit = 1 });
            var photo = photos.FirstOrDefault();
            if (photo is null) return;
            await using var stream = await photo.OpenReadAsync();
            LocalProofPath = await _proofService.SaveCompressedProofAsync(stream, "expense_proofs", "EXP");
        }
        catch (Exception ex)
        {
            await ShowAlertAsync("Image Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveExpenseAsync()
    {
        ErrorText = string.Empty;
        if (_section is null) return;
        if (!decimal.TryParse(AmountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0m)
        {
            ErrorText = "Enter a valid expense amount greater than ₱0.00.";
            return;
        }

        try
        {
            await RunBusyAsync("Recording expense...", async () =>
            {
                await _workspace.RecordExpenseAsync(
                    _section.RoomId, _section.Id, Title, amount, SelectedCategory, Notes, PaidFromCash, LocalProofPath);
                _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
                await Shell.Current.GoToAsync("..");
            });
        }
        catch (DomainRuleException ex)
        {
            ErrorText = ex.Message;
        }
    }
}

[QueryProperty(nameof(SectionId), "sectionId")]
public partial class AddDisbursementViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IProofImageService _proofService;
    private readonly SyncEngine _syncEngine;

    [ObservableProperty] private string _sectionId = string.Empty;
    [ObservableProperty] private string _sectionName = string.Empty;
    [ObservableProperty] private DisbursementType _selectedType = DisbursementType.FundRelease;
    [ObservableProperty] private string _payeeName = string.Empty;
    [ObservableProperty] private string _payeeIdentity = string.Empty;
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private string _paymentMode = PaymentValidationHelper.ProviderCash;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private string? _localProofPath;
    [ObservableProperty] private string _errorText = string.Empty;

    public IReadOnlyList<DisbursementType> DisbursementTypes { get; } = Enum.GetValues<DisbursementType>();
    public IReadOnlyList<string> Modes { get; } = [PaymentValidationHelper.ProviderCash, PaymentValidationHelper.ProviderGCash, PaymentValidationHelper.ProviderMaya, PaymentValidationHelper.ProviderBankTransfer];

    private Section? _section;

    public AddDisbursementViewModel(
        ILocalWorkspaceStore store,
        LedgerWorkspaceService workspace,
        IProofImageService proofService,
        SyncEngine syncEngine)
    {
        _store = store;
        _workspace = workspace;
        _proofService = proofService;
        _syncEngine = syncEngine;
    }

    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(SectionId)) return;
        _section = await _store.GetSectionAsync(SectionId);
        SectionName = _section?.Name ?? string.Empty;
    }

    [RelayCommand]
    private async Task PickProofAsync()
    {
        try
        {
            var photos = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { Title = "Select Release Proof", SelectionLimit = 1 });
            var photo = photos.FirstOrDefault();
            if (photo is null) return;
            await using var stream = await photo.OpenReadAsync();
            LocalProofPath = await _proofService.SaveCompressedProofAsync(stream, "disbursement_proofs", "DSB");
        }
        catch (Exception ex)
        {
            await ShowAlertAsync("Image Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveDisbursementAsync()
    {
        ErrorText = string.Empty;
        if (_section is null) return;
        if (!decimal.TryParse(AmountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0m)
        {
            ErrorText = "Enter a valid amount greater than ₱0.00.";
            return;
        }
        try
        {
            await RunBusyAsync("Recording cash release...", async () =>
            {
                await _workspace.RecordDisbursementAsync(
                    _section.RoomId, _section.Id, SelectedType, PayeeName, PayeeIdentity, Reason, amount, PaymentMode, null, LocalProofPath);
                _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
                await Shell.Current.GoToAsync("..");
            });
        }
        catch (DomainRuleException ex)
        {
            ErrorText = ex.Message;
        }
    }
}
