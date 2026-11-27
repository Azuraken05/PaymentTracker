using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaymentTracker.Core.Design;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Services;
using PaymentTracker.Data.Sync;

namespace PaymentTracker.App.ViewModels;

public partial class WelcomeViewModel : BaseViewModel
{
    private readonly ISessionService _session;
    private readonly LedgerWorkspaceService _workspace;
    private readonly IServiceProvider _services;

    public WelcomeViewModel(ISessionService session, LedgerWorkspaceService workspace, IServiceProvider services)
    {
        _session = session;
        _workspace = workspace;
        _services = services;
    }

    [RelayCommand]
    private async Task ContinueAsGuestAsync()
    {
        await RunBusyAsync("Setting up local workspace...", async () =>
        {
            await _session.StartGuestAsync();
            await _workspace.EnsureGuestWorkspaceAsync();
            SwitchRootToShell(_services);
        }, "All records stay on this device only");
    }

    [RelayCommand]
    private async Task GoToSignInAsync()
    {
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is not null)
        {
            var authPage = _services.GetRequiredService<Views.AuthPage>();
            window.Page = new NavigationPage(authPage);
        }
    }
}

public partial class AuthViewModel : BaseViewModel
{
    private readonly ICloudApi _cloudApi;
    private readonly ISessionService _session;
    private readonly AccountUpgradeService _upgradeService;
    private readonly SyncEngine _syncEngine;
    private readonly CloudOptions _cloudOptions;
    private readonly IServiceProvider _services;

    [ObservableProperty] private bool _isRegisterMode;
    [ObservableProperty] private bool _isUpgradingFromGuest;
    [ObservableProperty] private string _fullName = string.Empty;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private bool _hidePassword = true;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _passwordStrengthText = string.Empty;

    public string PasswordEyeIcon => HidePassword ? Icons.Visibility : Icons.VisibilityOff;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsSimulatedCloud => _cloudApi.IsSimulated;
    public string ServerChipText => _cloudOptions.IsSimulated ? "Simulated Cloud" : _cloudOptions.BaseUrl;
    public string HeaderTitle => IsUpgradingFromGuest
        ? "Create Account & Keep My Data"
        : (IsRegisterMode ? "Create Free Account" : "Sign In");

    public AuthViewModel(
        ICloudApi cloudApi,
        ISessionService session,
        AccountUpgradeService upgradeService,
        SyncEngine syncEngine,
        CloudOptions cloudOptions,
        IServiceProvider services)
    {
        _cloudApi = cloudApi;
        _session = session;
        _upgradeService = upgradeService;
        _syncEngine = syncEngine;
        _cloudOptions = cloudOptions;
        _services = services;
    }

    [RelayCommand]
    private async Task ConfigureServerUrlAsync()
    {
        var input = await ShowPromptAsync(
            "Cloud Server URL",
            "Enter Phase 2 Server URL (e.g., http://localhost:5180 or http://10.0.2.2:5180), or leave blank for Simulated Cloud:",
            "Save",
            "Cancel",
            "http://localhost:5180",
            _cloudOptions.BaseUrl);
        if (input is null) return;

        var trimmed = input.Trim();
        _cloudOptions.BaseUrl = trimmed;
        Preferences.Default.Set("cloud_api_base_url", trimmed);
        OnPropertyChanged(nameof(IsSimulatedCloud));
        OnPropertyChanged(nameof(ServerChipText));
    }

    partial void OnHidePasswordChanged(bool value) => OnPropertyChanged(nameof(PasswordEyeIcon));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsRegisterModeChanged(bool value) => OnPropertyChanged(nameof(HeaderTitle));
    partial void OnIsUpgradingFromGuestChanged(bool value)
    {
        if (value) IsRegisterMode = true;
        OnPropertyChanged(nameof(HeaderTitle));
    }

    partial void OnPasswordChanged(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            PasswordStrengthText = string.Empty;
            return;
        }
        var (_, label) = RoomSecurityService.GetPasswordStrength(value);
        var err = RoomSecurityService.ValidatePasswordStrength(value);
        PasswordStrengthText = err is null ? $"Strength: {label}" : $"Strength: {label} — {err}";
    }

    [RelayCommand]
    private void ToggleMode(string mode)
    {
        ErrorMessage = string.Empty;
        IsRegisterMode = string.Equals(mode, "register", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void TogglePasswordVisibility() => HidePassword = !HidePassword;

    [RelayCommand]
    private async Task SubmitAsync()
    {
        ErrorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(Email) || !Email.Contains('@'))
        {
            ErrorMessage = "Enter a valid email address.";
            return;
        }

        if (IsRegisterMode)
        {
            if (string.IsNullOrWhiteSpace(FullName))
            {
                ErrorMessage = "Full Name is required (shown in audit logs).";
                return;
            }
            var passErr = RoomSecurityService.ValidatePasswordStrength(Password);
            if (passErr is not null)
            {
                ErrorMessage = passErr;
                return;
            }
            if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
            {
                ErrorMessage = "Passwords do not match.";
                return;
            }
        }
        else if (string.IsNullOrEmpty(Password))
        {
            ErrorMessage = "Password is required.";
            return;
        }

        await RunBusyAsync(IsRegisterMode ? "Creating account..." : "Signing in...", async () =>
        {
            var result = IsRegisterMode
                ? await _cloudApi.RegisterAsync(FullName, Email, Password)
                : await _cloudApi.LoginAsync(Email, Password);

            if (!result.Success)
            {
                ErrorMessage = result.ErrorMessage ?? "Authentication failed.";
                return;
            }

            await _session.SetCloudSessionAsync(result);

            if (IsUpgradingFromGuest)
            {
                await _upgradeService.MigrateGuestWorkspaceToCloudAsync(Password);
            }

            if (IsRegisterMode && !result.EmailVerified)
            {
                var window = Application.Current?.Windows.FirstOrDefault();
                if (window?.Page is NavigationPage nav)
                {
                    var verifyPage = _services.GetRequiredService<Views.EmailVerificationPage>();
                    await nav.PushAsync(verifyPage);
                    return;
                }
            }

            await _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
            SwitchRootToShell(_services);
        });
    }

    [RelayCommand]
    private async Task ForgotPasswordAsync()
    {
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window?.Page is NavigationPage nav)
        {
            await nav.PushAsync(_services.GetRequiredService<Views.ForgotPasswordPage>());
        }
    }

    [RelayCommand]
    private void BackToWelcome()
    {
        if (IsUpgradingFromGuest)
        {
            SwitchRootToShell(_services);
            return;
        }
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is not null)
        {
            window.Page = _services.GetRequiredService<Views.WelcomePage>();
        }
    }
}

public partial class EmailVerificationViewModel : BaseViewModel
{
    private readonly ICloudApi _cloudApi;
    private readonly ISessionService _session;
    private readonly SyncEngine _syncEngine;
    private readonly IServiceProvider _services;

    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public string Email => _session.Current.Email;
    public bool IsSimulated => _cloudApi.IsSimulated;

    public EmailVerificationViewModel(
        ICloudApi cloudApi,
        ISessionService session,
        SyncEngine syncEngine,
        IServiceProvider services)
    {
        _cloudApi = cloudApi;
        _session = session;
        _syncEngine = syncEngine;
        _services = services;
    }

    [RelayCommand]
    private async Task VerifyAsync()
    {
        if (string.IsNullOrWhiteSpace(Code))
        {
            StatusMessage = "Enter the 6-digit verification code.";
            return;
        }

        await RunBusyAsync("Verifying email...", async () =>
        {
            var ok = await _cloudApi.VerifyEmailAsync(Email, Code);
            if (!ok)
            {
                StatusMessage = "Invalid code. (In simulated cloud, use 123456.)";
                return;
            }

            var token = await _session.GetAccessTokenAsync();
            var refresh = await _session.GetRefreshTokenAsync();
            await _session.SetCloudSessionAsync(new AuthResult(
                true,
                _session.Current.UserId,
                _session.Current.DisplayName,
                _session.Current.Email,
                true,
                token,
                refresh));

            await _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
            SwitchRootToShell(_services);
        });
    }

    [RelayCommand]
    private async Task SkipForNowAsync()
    {
        await _syncEngine.SynchronizeAsync(Connectivity.Current.NetworkAccess == NetworkAccess.Internet);
        SwitchRootToShell(_services);
    }
}

public partial class ForgotPasswordViewModel : BaseViewModel
{
    private readonly ICloudApi _cloudApi;
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _feedback = string.Empty;

    public ForgotPasswordViewModel(ICloudApi cloudApi)
    {
        _cloudApi = cloudApi;
    }

    [RelayCommand]
    private async Task SendResetAsync()
    {
        if (string.IsNullOrWhiteSpace(Email) || !Email.Contains('@'))
        {
            Feedback = "Enter a valid email address.";
            return;
        }

        await RunBusyAsync("Sending reset link...", async () =>
        {
            await _cloudApi.ForgotPasswordAsync(Email);
            Feedback = "If an account exists for that email, reset instructions have been sent.";
        });
    }
}
