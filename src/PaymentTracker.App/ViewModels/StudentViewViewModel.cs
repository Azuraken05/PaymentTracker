using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.App.ViewModels;

public partial class StudentViewViewModel : BaseViewModel
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;

    [ObservableProperty] private string _lookupQuery = string.Empty;
    [ObservableProperty] private string _statusHint = "Enter your Student No. or Full Name to view your personal receipts (Read-Only).";
    [ObservableProperty] private bool _hasNoMatches;

    public ObservableCollection<Payment> MatchingPayments { get; } = [];

    public StudentViewViewModel(ILocalWorkspaceStore store, ISessionService session)
    {
        _store = store;
        _session = session;
    }

    public async Task LoadAsync()
    {
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId))
        {
            MatchingPayments.Clear();
            HasNoMatches = true;
            return;
        }

        var room = await _store.GetRoomAsync(roomId);
        var all = await _store.GetPaymentsByRoomAsync(roomId);
        var q = LookupQuery?.Trim() ?? string.Empty;

        var emailPrefix = _session.Current.Email.Split('@').FirstOrDefault()?.Trim() ?? string.Empty;
        var displayName = _session.Current.DisplayName?.Trim() ?? string.Empty;

        IEnumerable<Payment> matches;
        if (!string.IsNullOrEmpty(q))
        {
            matches = all.Where(p => !p.IsDeleted &&
                ((p.StudentNumber ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase) ||
                 p.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)));
            StatusHint = $"Showing receipts matching \"{q}\" (Read-Only).";
        }
        else
        {
            matches = all.Where(p => !p.IsDeleted &&
                ((!string.IsNullOrEmpty(displayName) && p.FullName.Contains(displayName, StringComparison.OrdinalIgnoreCase)) ||
                 (!string.IsNullOrEmpty(emailPrefix) &&
                  (p.FullName.Contains(emailPrefix, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(p.StudentNumber, emailPrefix, StringComparison.OrdinalIgnoreCase)))));
            var idLabel = string.IsNullOrWhiteSpace(room?.OrganizationSubtitle) ? "Student No." : "Student No. / Name";
            StatusHint = $"Read-Only self-view for {(_session.Current.DisplayName ?? "your account")}. Search by {idLabel} above.";
        }

        MatchingPayments.Clear();
        foreach (var p in matches.OrderByDescending(p => p.CreatedAt))
        {
            MatchingPayments.Add(p);
        }
        HasNoMatches = MatchingPayments.Count == 0;
    }

    [RelayCommand]
    private async Task SearchAsync() => await LoadAsync();

    [RelayCommand]
    private async Task OpenReceiptAsync(Payment payment)
    {
        await Shell.Current.GoToAsync($"ReceiptDetailPage?paymentId={Uri.EscapeDataString(payment.Id)}");
    }
}
