using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class TurnoverDetailPage : ContentPage
{
    private readonly TurnoverDetailViewModel _vm;

    public TurnoverDetailPage(TurnoverDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _vm = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try { await _vm.LoadAsync(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
