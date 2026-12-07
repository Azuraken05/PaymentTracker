using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class MePage : ContentPage
{
    private readonly MeViewModel _vm;

    public MePage(MeViewModel viewModel)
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
