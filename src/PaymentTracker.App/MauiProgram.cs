using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using PaymentTracker.App.Services;
using PaymentTracker.App.ViewModels;
using PaymentTracker.App.Views;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using PaymentTracker.Data.Database;
using PaymentTracker.Data.Services;
using PaymentTracker.Data.Sync;
#if ANDROID || IOS
using Plugin.MauiMtAdmob;
#endif
using ZXing.Net.Maui.Controls;

namespace PaymentTracker.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit()
            .UseBarcodeReader()
#if ANDROID || IOS
            .UseMauiMTAdmob()
#endif
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("PlusJakartaSans-Regular.ttf", "JakartaRegular");
                fonts.AddFont("PlusJakartaSans-Medium.ttf", "JakartaMedium");
                fonts.AddFont("PlusJakartaSans-SemiBold.ttf", "JakartaSemiBold");
                fonts.AddFont("PlusJakartaSans-Bold.ttf", "JakartaBold");
                fonts.AddFont("JetBrainsMono-Regular.ttf", "JetBrainsMonoRegular");
                fonts.AddFont("JetBrainsMono-Medium.ttf", "JetBrainsMonoMedium");
                fonts.AddFont("JetBrainsMono-SemiBold.ttf", "JetBrainsMonoSemiBold");
                fonts.AddFont("JetBrainsMono-Bold.ttf", "JetBrainsMonoBold");
                fonts.AddFont("MaterialSymbolsRounded.ttf", "MaterialSymbols");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        // Configuration
        var savedBaseUrl = Preferences.Default.Get("cloud_api_base_url", string.Empty);
        var cloudOptions = new CloudOptions
        {
            BaseUrl = savedBaseUrl
        };
        builder.Services.AddSingleton(cloudOptions);
        builder.Services.AddSingleton(new MonetizationOptions());

        // Core & Platform Stores
        var localDbPath = Path.Combine(FileSystem.AppDataDirectory, "payment_tracker_v1.db");
        var simCloudDbPath = Path.Combine(FileSystem.AppDataDirectory, "simulated_cloud.db");

        builder.Services.AddSingleton<ISecretStore, MauiSecretStore>();
        builder.Services.AddSingleton<ISessionService, MauiSessionService>();
        builder.Services.AddSingleton<ISyncCursorStore, MauiSyncCursorStore>();
        builder.Services.AddSingleton<IDeviceInfoService, MauiDeviceInfoService>();
        builder.Services.AddSingleton<ILocalWorkspaceStore>(_ => new SqliteWorkspaceStore(localDbPath));

        builder.Services.AddSingleton<IFeatureGate, FeatureGate>();
        builder.Services.AddSingleton<IThemeService, ThemeService>();
        builder.Services.AddSingleton<IAppLockService, AppLockService>();
        builder.Services.AddSingleton<IAdService, MauiAdService>();
        builder.Services.AddSingleton<IGallerySaveService, GallerySaveService>();
        builder.Services.AddSingleton<IReceiptRendererService, SkiaReceiptRendererService>();
        builder.Services.AddSingleton<IProofImageService, SkiaProofImageService>();

        // Cloud API & Realtime (dynamically switches between SimulatedCloudApi and HttpCloudApi + SignalR)
        builder.Services.AddHttpClient<HttpCloudApi>()
            .AddStandardResilienceHandler();
        builder.Services.AddSingleton<SimulatedRealtimeBus>();
        builder.Services.AddSingleton<SignalRRoomRealtimeClient>();
        builder.Services.AddSingleton<SimulatedCloudApi>(sp => new SimulatedCloudApi(
            simCloudDbPath,
            sp.GetRequiredService<ISessionService>(),
            sp.GetRequiredService<SimulatedRealtimeBus>()));
        builder.Services.AddSingleton<IRoomRealtimeClient, RoomRealtimeRouter>();
        builder.Services.AddSingleton<ICloudApi, CloudApiRouter>();

        // Billing: FakeBillingService in DEBUG only; StoreBillingService in Release
#if DEBUG
        builder.Services.AddSingleton<IBillingService, FakeBillingService>();
#else
        builder.Services.AddSingleton<IBillingService, StoreBillingService>();
#endif

        // Domain & Sync Services
        builder.Services.AddSingleton<LedgerWorkspaceService>();
        builder.Services.AddSingleton<JsonBackupService>();
        builder.Services.AddSingleton<AccountUpgradeService>();
        builder.Services.AddSingleton<SyncEngine>();

        // Shell & ViewModels
        builder.Services.AddTransient<AppShell>();
        builder.Services.AddTransient<WelcomeViewModel>();
        builder.Services.AddTransient<AuthViewModel>();
        builder.Services.AddTransient<EmailVerificationViewModel>();
        builder.Services.AddTransient<ForgotPasswordViewModel>();
        builder.Services.AddTransient<HomeViewModel>();
        builder.Services.AddTransient<LedgerViewModel>();
        builder.Services.AddTransient<FolderDetailViewModel>();
        builder.Services.AddTransient<NewPaymentViewModel>();
        builder.Services.AddTransient<EditReceiptViewModel>();
        builder.Services.AddTransient<ReceiptDetailViewModel>();
        builder.Services.AddTransient<AddExpenseViewModel>();
        builder.Services.AddTransient<ScanViewModel>();
        builder.Services.AddTransient<ActivityViewModel>();
        builder.Services.AddTransient<CashCountViewModel>();
        builder.Services.AddTransient<TurnoverDetailViewModel>();
        builder.Services.AddTransient<MeViewModel>();
        builder.Services.AddTransient<RoomSwitcherViewModel>();
        builder.Services.AddTransient<CreateJoinRoomViewModel>();
        builder.Services.AddTransient<RoomSettingsViewModel>();
        builder.Services.AddTransient<ThemeSettingsViewModel>();
        builder.Services.AddTransient<ProfileViewModel>();
        builder.Services.AddTransient<BackupRestoreViewModel>();
        builder.Services.AddTransient<PaywallViewModel>();
        builder.Services.AddTransient<AppLockViewModel>();

        // Pages
        builder.Services.AddTransient<WelcomePage>();
        builder.Services.AddTransient<AuthPage>();
        builder.Services.AddTransient<EmailVerificationPage>();
        builder.Services.AddTransient<ForgotPasswordPage>();
        builder.Services.AddTransient<HomePage>();
        builder.Services.AddTransient<LedgerPage>();
        builder.Services.AddTransient<FolderDetailPage>();
        builder.Services.AddTransient<NewPaymentPage>();
        builder.Services.AddTransient<EditReceiptPage>();
        builder.Services.AddTransient<ReceiptDetailPage>();
        builder.Services.AddTransient<AddExpensePage>();
        builder.Services.AddTransient<ScanPage>();
        builder.Services.AddTransient<ActivityPage>();
        builder.Services.AddTransient<CashCountPage>();
        builder.Services.AddTransient<TurnoverDetailPage>();
        builder.Services.AddTransient<MePage>();
        builder.Services.AddTransient<RoomSwitcherPage>();
        builder.Services.AddTransient<CreateJoinRoomPage>();
        builder.Services.AddTransient<RoomSettingsPage>();
        builder.Services.AddTransient<ThemeSettingsPage>();
        builder.Services.AddTransient<ProfilePage>();
        builder.Services.AddTransient<BackupRestorePage>();
        builder.Services.AddTransient<PaywallPage>();
        builder.Services.AddTransient<AppLockPage>();

        return builder.Build();
    }
}
