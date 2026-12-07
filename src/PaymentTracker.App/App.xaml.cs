using PaymentTracker.App.Services;
using PaymentTracker.App.Views;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.App;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private readonly IThemeService _themeService;
    private readonly ISessionService _session;
    private readonly CloudOptions _cloudOptions;
    private readonly IAppLockService _appLock;
    private readonly SyncEngine _syncEngine;
    private readonly IRoomRealtimeClient _realtime;
    private IDispatcherTimer? _syncTimer;

    public App(
        IServiceProvider services,
        IThemeService themeService,
        ISessionService session,
        CloudOptions cloudOptions,
        IAppLockService appLock,
        SyncEngine syncEngine,
        IRoomRealtimeClient realtime)
    {
        InitializeComponent();

        _services = services;
        _themeService = themeService;
        _session = session;
        _cloudOptions = cloudOptions;
        _appLock = appLock;
        _syncEngine = syncEngine;
        _realtime = realtime;

        // Apply saved theme BEFORE first page renders so there is zero flash
        _themeService.ApplySavedTheme();
        RequestedThemeChanged += (_, _) =>
        {
            if (_themeService is ThemeService ts) ts.ApplyCurrent();
        };

        Connectivity.Current.ConnectivityChanged += async (_, e) =>
        {
            var isOnline = e.NetworkAccess == NetworkAccess.Internet;
            _session.SetConnectivity(isOnline ? ConnectivityState.Online : ConnectivityState.Offline);
            if (isOnline)
            {
                await _syncEngine.SynchronizeAsync(true);
            }
        };

        _realtime.RoomChanged += async (_, _) =>
        {
            await _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
        };
        _realtime.MemberRevoked += async (_, roomId) => await _syncEngine.WipeRevokedRoomAsync(roomId);
        _realtime.RoomDeleted += async (_, roomId) => await _syncEngine.WipeRevokedRoomAsync(roomId);

        _syncEngine.ActiveRoomRevoked += (_, _) =>
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                var page = Windows.FirstOrDefault()?.Page;
                if (page is not null)
                {
                    await page.DisplayAlertAsync("Access Removed", "Your access to the active room was revoked or the room was deleted.", "OK");
                }
                if (Shell.Current is not null)
                {
                    await Shell.Current.GoToAsync("//Home");
                }
            });
        };
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        _session.InitializeAsync().GetAwaiter().GetResult();

        Page rootPage;
        if (!_session.Current.IsAuthenticated || string.IsNullOrWhiteSpace(_session.Current.UserId))
        {
            rootPage = new NavigationPage(_services.GetRequiredService<AuthPage>());
        }
        else if (_cloudOptions.IsFirebase && !_session.Current.EmailVerified)
        {
            rootPage = new NavigationPage(_services.GetRequiredService<EmailVerificationPage>());
        }
        else if (_appLock.IsEnabled)
        {
            var lockPage = _services.GetRequiredService<AppLockPage>();
            if (lockPage.BindingContext is ViewModels.AppLockViewModel lockVm)
            {
                lockVm.Unlocked += (_, _) =>
                {
                    var window = Windows.FirstOrDefault();
                    if (window is not null)
                    {
                        window.Page = _services.GetRequiredService<AppShell>();
                    }
                };
            }
            rootPage = lockPage;
        }
        else
        {
            rootPage = _services.GetRequiredService<AppShell>();
        }

        StartForegroundSyncTimer();
        _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);

        return new Window(rootPage);
    }

    protected override void OnSleep()
    {
        base.OnSleep();
        _appLock.OnAppSleep();
        _syncTimer?.Stop();
    }

    protected override void OnResume()
    {
        base.OnResume();
        StartForegroundSyncTimer();
        _ = _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);

        if (_appLock.ShouldRequireUnlockOnResume())
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                if (Shell.Current is not null)
                {
                    await Shell.Current.GoToAsync(nameof(AppLockPage));
                }
            });
        }
    }

    private void StartForegroundSyncTimer()
    {
        if (_syncTimer is null)
        {
            _syncTimer = Dispatcher.CreateTimer();
            _syncTimer.Interval = TimeSpan.FromSeconds(60);
            _syncTimer.Tick += async (_, _) =>
                await _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
        }
        if (!_syncTimer.IsRunning)
        {
            _syncTimer.Start();
        }
    }
}
