using CommunityToolkit.Mvvm.ComponentModel;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.App.ViewModels;

public abstract partial class BaseViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyMessage = "Working...";

    [ObservableProperty]
    private string _busySubmessage = string.Empty;

    public bool HasBusySubmessage => !string.IsNullOrWhiteSpace(BusySubmessage);

    partial void OnBusySubmessageChanged(string value) => OnPropertyChanged(nameof(HasBusySubmessage));

    protected async Task RunBusyAsync(string message, Func<Task> action, string submessage = "")
    {
        if (IsBusy) return;
        try
        {
            BusyMessage = message;
            BusySubmessage = submessage;
            IsBusy = true;
            await action();
        }
        finally
        {
            IsBusy = false;
            BusySubmessage = string.Empty;
        }
    }

    protected static async Task ShowAlertAsync(string title, string message, string cancel = "OK")
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is not null)
        {
            await page.DisplayAlertAsync(title, message, cancel);
        }
    }

    protected static async Task<bool> ShowConfirmAsync(string title, string message, string accept = "Confirm", string cancel = "Cancel")
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is null) return false;
        return await page.DisplayAlertAsync(title, message, accept, cancel);
    }

    protected static async Task<string?> ShowPromptAsync(string title, string message, string accept = "Confirm", string cancel = "Cancel", string placeholder = "", string initialValue = "")
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is null) return null;
        return await page.DisplayPromptAsync(title, message, accept, cancel, placeholder, initialValue: initialValue);
    }

    protected static async Task HandleFeatureGateFailureAsync(FeatureGateResult gate)
    {
        if (gate.Status == FeatureGateStatus.RequiresAccount)
        {
            var goAuth = await ShowConfirmAsync(
                "Free Account Required",
                gate.Message ?? "Create a free account to unlock cloud features.",
                "Create Account",
                "Not Now");
            if (goAuth)
            {
                await Shell.Current.GoToAsync("PaywallPage");
            }
            return;
        }

        await Shell.Current.GoToAsync("PaywallPage");
    }

    protected static void SwitchRootToShell(IServiceProvider services)
    {
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is not null)
        {
            window.Page = services.GetRequiredService<AppShell>();
        }
    }
}
