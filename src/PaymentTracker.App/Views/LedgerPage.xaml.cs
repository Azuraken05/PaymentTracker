using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class LedgerPage : ContentPage
{
    private readonly LedgerViewModel _vm;

    public LedgerPage(LedgerViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _vm = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.LoadAsync();
    }
}
