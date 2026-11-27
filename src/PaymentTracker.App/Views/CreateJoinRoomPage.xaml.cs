using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class CreateJoinRoomPage : ContentPage
{
    public CreateJoinRoomPage(CreateJoinRoomViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
