using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class StudentViewPage : ContentPage
{
    private readonly StudentViewViewModel _vm;

    public StudentViewPage(StudentViewViewModel viewModel)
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
