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

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"Unobserved task exception: {args.Exception}");
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"Unhandled domain exception: {args.ExceptionObject}");
        };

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
            try
            {
                var isOnline = e.NetworkAccess == NetworkAccess.Internet;
                _session.SetConnectivity(isOnline ? ConnectivityState.Online : ConnectivityState.Offline);
                if (isOnline)
                {
                    await _syncEngine.SynchronizeAsync(true);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Connectivity sync failed: {ex}");
            }
        };

        _realtime.RoomChanged += async (_, _) =>
        {
            try
            {
                await _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Realtime sync failed: {ex}");
            }
        };
        _realtime.MemberRevoked += async (_, roomId) => await _syncEngine.WipeRevokedRoomAsync(roomId);
        _realtime.RoomDeleted += async (_, roomId) => await _syncEngine.WipeRevokedRoomAsync(roomId);

        _syncEngine.ActiveRoomRevoked += (_, _) =>
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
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
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"ActiveRoomRevoked UI error: {ex}");
                }
            });
        };
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        try
        {
            _session.InitializeAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Session init fallback: {ex}");
        }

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
        _ = SafeSyncAsync();

        return new Window(rootPage);
    }

    private async Task SafeSyncAsync()
    {
        try
        {
            await _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Background sync failed: {ex}");
        }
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
        _ = SafeSyncAsync();

        if (_appLock.ShouldRequireUnlockOnResume())
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    if (Shell.Current is not null)
                    {
                        await Shell.Current.GoToAsync(nameof(AppLockPage));
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Resume unlock nav error: {ex}");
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
            _syncTimer.Tick += async (_, _) => await SafeSyncAsync();
        }
        if (!_syncTimer.IsRunning)
        {
            _syncTimer.Start();
        }
    }
}
