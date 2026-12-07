using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class AddDisbursementPage : ContentPage
{
    private readonly AddDisbursementViewModel _vm;

    public AddDisbursementPage(AddDisbursementViewModel viewModel)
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
