using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class EditReceiptPage : ContentPage
{
    private readonly EditReceiptViewModel _vm;

    public EditReceiptPage(EditReceiptViewModel viewModel)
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
