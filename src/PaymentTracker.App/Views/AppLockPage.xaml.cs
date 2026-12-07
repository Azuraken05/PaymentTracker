using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class AppLockPage : ContentPage
{
    private readonly AppLockViewModel _vm;

    public AppLockPage(AppLockViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _vm = viewModel;
        _vm.Unlocked += OnUnlocked;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await _vm.UnlockCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private async void OnUnlocked(object? sender, EventArgs e)
    {
        try
        {
            if (Shell.Current is not null && Shell.Current.Navigation.ModalStack.Contains(this))
            {
                await Shell.Current.Navigation.PopModalAsync();
            }
            else if (Shell.Current is not null && Navigation.NavigationStack.Contains(this))
            {
                await Shell.Current.GoToAsync("..");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
