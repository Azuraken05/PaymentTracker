using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.App.ViewModels;

public sealed record AssistantChatMessage(
    bool IsUser,
    string Text,
    IReadOnlyList<AssistantCitation> Citations,
    bool HasCitations)
{
    public bool IsBot => !IsUser;
}

public partial class AssistantChatViewModel : BaseViewModel
{
    private readonly IAssistantClient _assistant;
    private readonly ISessionService _session;

    [ObservableProperty] private string _questionText = string.Empty;
    [ObservableProperty] private string _quotaBadgeText = "Loading...";
    [ObservableProperty] private bool _isOnline = true;
    [ObservableProperty] private bool _isOffline = false;
    [ObservableProperty] private bool _needsConsent = false;
    [ObservableProperty] private bool _canAsk = true;
    [ObservableProperty] private string _disabledReason = string.Empty;
    [ObservableProperty] private bool _hasDisabledReason;
    [ObservableProperty] private bool _showUpgradeCta;

    public ObservableCollection<AssistantChatMessage> Messages { get; } = [];
    public ObservableCollection<string> StarterQuestions { get; } =
    [
        "How much did we collect in total?",
        "Who still owes fees in our folders?",
        "Show refunds and disbursements",
        "Top collection categories"
    ];

    public AssistantChatViewModel(IAssistantClient assistant, ISessionService session)
    {
        _assistant = assistant;
        _session = session;
    }

    public async Task LoadAsync()
    {
        IsOnline = Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
        IsOffline = !IsOnline;
        HasDisabledReason = false;
        ShowUpgradeCta = false;

        if (IsOffline)
        {
            QuotaBadgeText = "Offline";
            CanAsk = false;
            DisabledReason = "Ledger Assistant needs an internet connection.";
            HasDisabledReason = true;
            return;
        }

        if (!_session.Current.IsAuthenticated)
        {
            QuotaBadgeText = "Sign In Required";
            CanAsk = false;
            DisabledReason = "Sign in to use Ledger Assistant.";
            HasDisabledReason = true;
            return;
        }

        var quota = await _assistant.GetQuotaAsync(_session.Current.ActiveRoomId, _session.Current.ActiveOrgId);
        ApplyQuota(quota);
    }

    private void ApplyQuota(AssistantQuotaInfo quota)
    {
        var remaining = Math.Max(0, quota.Limit - quota.Used);
        QuotaBadgeText = $"{remaining} / {quota.Limit} left · {quota.PlanLabel}";
        NeedsConsent = !quota.ConsentAccepted && quota.Enabled;

        if (!quota.Enabled)
        {
            CanAsk = false;
            DisabledReason = quota.DisabledReason ?? "Ledger Assistant is unavailable.";
            HasDisabledReason = true;
        }
        else if (quota.Used >= quota.Limit)
        {
            CanAsk = false;
            DisabledReason = $"Monthly limit ({quota.Limit}) reached for {quota.PlanLabel}. Upgrade for more queries.";
            HasDisabledReason = true;
            ShowUpgradeCta = true;
        }
        else
        {
            CanAsk = !NeedsConsent;
            HasDisabledReason = false;
        }
    }

    [RelayCommand]
    private async Task AcceptConsentAsync()
    {
        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            await ShowAlertAsync("Offline", "Ledger Assistant needs an internet connection.");
            return;
        }

        await RunBusyAsync("Enabling assistant...", async () =>
        {
            var ok = await _assistant.AcceptConsentAsync(_session.Current.ActiveOrgId);
            if (ok)
            {
                await LoadAsync();
            }
            else
            {
                await ShowAlertAsync("Unavailable", "Could not save consent. Check your Ledger Server connection in Me -> Cloud Server.");
            }
        });
    }

    [RelayCommand]
    private async Task AskStarterAsync(string prompt)
    {
        QuestionText = prompt;
        await SendAsync();
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        var q = QuestionText.Trim();
        if (string.IsNullOrWhiteSpace(q)) return;

        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
        {
            await ShowAlertAsync("Offline", "Ledger Assistant needs an internet connection.");
            return;
        }

        QuestionText = string.Empty;
        Messages.Add(new AssistantChatMessage(true, q.Trim(), [], false));

        await RunBusyAsync("Asking ledger...", async () =>
        {
            try
            {
                var req = new AssistantAskRequest(q, _session.Current.ActiveRoomId, _session.Current.ActiveOrgId, false);
                var (ok, resp, code, err) = await _assistant.AskAsync(req);
                if (ok && resp is not null)
                {
                    ApplyQuota(resp.Quota);
                    Messages.Add(new AssistantChatMessage(false, (resp.Answer ?? string.Empty).Trim(), resp.Citations, resp.Citations.Count > 0));
                }
                else
                {
                    if (code == 429)
                    {
                        ShowUpgradeCta = true;
                        CanAsk = false;
                    }
                    DisabledReason = err ?? "Could not answer your question right now.";
                    HasDisabledReason = true;
                    Messages.Add(new AssistantChatMessage(false, DisabledReason, [], false));
                }
            }
            catch (Exception ex)
            {
                var msg = $"Could not reach Ledger Assistant ({ex.Message}).";
                Messages.Add(new AssistantChatMessage(false, msg, [], false));
            }
        });
    }

    [RelayCommand]
    private async Task OpenCitationAsync(AssistantCitation citation)
    {
        if (citation.EntityType == "Payment" && !string.IsNullOrWhiteSpace(citation.Id))
        {
            await Shell.Current.GoToAsync($"ReceiptDetailPage?paymentId={Uri.EscapeDataString(citation.Id)}");
            return;
        }
        if (!string.IsNullOrWhiteSpace(citation.SectionId))
        {
            await Shell.Current.GoToAsync($"FolderDetailPage?sectionId={Uri.EscapeDataString(citation.SectionId)}");
            return;
        }
        await Shell.Current.GoToAsync("//Ledger");
    }

    [RelayCommand]
    private async Task OpenPaywallAsync() => await Shell.Current.GoToAsync("PaywallPage");
}
