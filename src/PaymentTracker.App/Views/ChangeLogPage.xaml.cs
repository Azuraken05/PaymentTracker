using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class ChangeLogPage : ContentPage
{
    private readonly ChangeLogViewModel _vm;

    public ChangeLogPage(ChangeLogViewModel viewModel)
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
