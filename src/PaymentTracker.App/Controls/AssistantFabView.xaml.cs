using PaymentTracker.App.Views;

namespace PaymentTracker.App.Controls;

public partial class AssistantFabView : ContentView
{
    public AssistantFabView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        UpdateVisualState();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;
        Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
        UpdateVisualState();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;
    }

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(UpdateVisualState);
    }

    private void UpdateVisualState()
    {
        try
        {
            if (FabBorder is null) return;
            var online = Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
            FabBorder.Opacity = online ? 1.0 : 0.48;
            ToolTipProperties.SetText(FabBorder, online
                ? "Ask your ledger"
                : "Ledger Assistant needs an internet connection.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private async void OnFabTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
            {
                if (Shell.Current is not null)
                {
                    await Shell.Current.DisplayAlertAsync("Ledger Assistant Offline", "Ledger Assistant needs an internet connection.", "OK");
                }
                return;
            }
            if (Shell.Current is not null)
            {
                await Shell.Current.GoToAsync(nameof(AssistantChatPage));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
