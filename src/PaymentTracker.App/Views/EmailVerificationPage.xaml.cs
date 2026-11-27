using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class EmailVerificationPage : ContentPage
{
    public EmailVerificationPage(EmailVerificationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
