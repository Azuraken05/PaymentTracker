using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class CashCountPage : ContentPage
{
    private readonly CashCountViewModel _vm;

    public CashCountPage(CashCountViewModel viewModel)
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
