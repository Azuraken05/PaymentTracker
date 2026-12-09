using PaymentTracker.App.Views;

namespace PaymentTracker.App;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        Routing.RegisterRoute(nameof(FolderDetailPage), typeof(FolderDetailPage));
        Routing.RegisterRoute(nameof(NewPaymentPage), typeof(NewPaymentPage));
        Routing.RegisterRoute(nameof(EditReceiptPage), typeof(EditReceiptPage));
        Routing.RegisterRoute(nameof(ReceiptDetailPage), typeof(ReceiptDetailPage));
        Routing.RegisterRoute(nameof(AddExpensePage), typeof(AddExpensePage));
        Routing.RegisterRoute(nameof(AddDisbursementPage), typeof(AddDisbursementPage));
        Routing.RegisterRoute(nameof(ChangeLogPage), typeof(ChangeLogPage));
        Routing.RegisterRoute(nameof(CashCountPage), typeof(CashCountPage));
        Routing.RegisterRoute(nameof(TurnoverDetailPage), typeof(TurnoverDetailPage));
        Routing.RegisterRoute(nameof(RoomSwitcherPage), typeof(RoomSwitcherPage));
        Routing.RegisterRoute(nameof(CreateJoinRoomPage), typeof(CreateJoinRoomPage));
        Routing.RegisterRoute(nameof(RoomSettingsPage), typeof(RoomSettingsPage));
        Routing.RegisterRoute(nameof(ThemeSettingsPage), typeof(ThemeSettingsPage));
        Routing.RegisterRoute(nameof(ProfilePage), typeof(ProfilePage));
        Routing.RegisterRoute(nameof(BackupRestorePage), typeof(BackupRestorePage));
        Routing.RegisterRoute(nameof(PaywallPage), typeof(PaywallPage));
        Routing.RegisterRoute(nameof(AppLockPage), typeof(AppLockPage));
        Routing.RegisterRoute(nameof(AssistantChatPage), typeof(AssistantChatPage));
        Routing.RegisterRoute(nameof(StudentViewPage), typeof(StudentViewPage));

        SizeChanged += OnShellSizeChanged;
    }

    private void OnShellSizeChanged(object? sender, EventArgs e)
    {
        // On tablets/desktop (width >= 840), switch to left locked navigation rail
        FlyoutBehavior = Width >= 840 ? FlyoutBehavior.Locked : FlyoutBehavior.Disabled;
    }
}
