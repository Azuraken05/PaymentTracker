using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class BackupRestorePage : ContentPage
{
    public BackupRestorePage(BackupRestoreViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
