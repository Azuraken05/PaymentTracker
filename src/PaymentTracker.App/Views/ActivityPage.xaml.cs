using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class ActivityPage : ContentPage
{
    private readonly ActivityViewModel _vm;

    public ActivityPage(ActivityViewModel viewModel)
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
