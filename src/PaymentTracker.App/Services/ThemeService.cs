using PaymentTracker.Core.Design;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Services;

namespace PaymentTracker.App.Services;

public sealed class ThemeService : IThemeService
{
    private const string KeyPalette = "theme_palette_id";
    private const string KeyMode = "theme_mode";
    private const string KeyAmoled = "theme_amoled_black";
    private const string KeyCustomAccent = "theme_custom_accent";

    private ResourceDictionary? _activeTokenDictionary;
    private string? _lastAppliedSignature;

    public ThemePaletteId CurrentPalette { get; private set; }
    public ThemeMode CurrentMode { get; private set; }
    public bool IsAmoledBlack { get; private set; }
    public string CustomAccentHex { get; private set; } = "#2563EB";

    public event EventHandler? ThemeChanged;

    public void ApplySavedTheme()
    {
        CurrentPalette = (ThemePaletteId)Preferences.Default.Get(KeyPalette, (int)ThemePaletteId.LedgerNavy);
        CurrentMode = (ThemeMode)Preferences.Default.Get(KeyMode, (int)ThemeMode.System);
        IsAmoledBlack = Preferences.Default.Get(KeyAmoled, false);
        CustomAccentHex = Preferences.Default.Get(KeyCustomAccent, "#2563EB");

        ApplyCurrent();
    }

    public void SetTheme(ThemePaletteId palette, ThemeMode mode, bool isAmoledBlack, string? customAccentHex = null)
    {
        CurrentPalette = palette;
        CurrentMode = mode;
        IsAmoledBlack = isAmoledBlack;
        if (!string.IsNullOrWhiteSpace(customAccentHex))
        {
            CustomAccentHex = customAccentHex;
        }

        Preferences.Default.Set(KeyPalette, (int)CurrentPalette);
        Preferences.Default.Set(KeyMode, (int)CurrentMode);
        Preferences.Default.Set(KeyAmoled, IsAmoledBlack);
        Preferences.Default.Set(KeyCustomAccent, CustomAccentHex);

        ApplyCurrent();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyCurrent()
    {
        var app = Application.Current;
        if (app is null) return;

        app.UserAppTheme = CurrentMode switch
        {
            ThemeMode.Light => AppTheme.Light,
            ThemeMode.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };

        var isDark = CurrentMode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => app.RequestedTheme == AppTheme.Dark
        };

        var tokens = ThemeCatalog.ResolveTokens(CurrentPalette, isDark, IsAmoledBlack, CustomAccentHex);
        var signature = $"{CurrentPalette}|{isDark}|{IsAmoledBlack}|{tokens.PrimaryColor}";
        if (!string.Equals(_lastAppliedSignature, signature, StringComparison.Ordinal))
        {
            var dict = BuildDictionary(tokens);
            var merged = app.Resources.MergedDictionaries;
            if (_activeTokenDictionary is null)
            {
                merged.Add(dict);
                _activeTokenDictionary = dict;
            }
            else
            {
                foreach (var kv in dict)
                {
                    _activeTokenDictionary[kv.Key] = kv.Value;
                }
            }

            foreach (var kv in dict)
            {
                app.Resources[kv.Key] = kv.Value;
            }
            _lastAppliedSignature = signature;
        }

#if ANDROID
        if (Platform.CurrentActivity is MainActivity mainActivity)
        {
            mainActivity.ApplySystemBarColors(tokens.SurfaceColor, tokens.SurfaceContainerColor, isDark);
        }
#endif
    }

    private static ResourceDictionary BuildDictionary(ThemeTokenSet t) => new()
    {
        ["SurfaceColor"] = Color.FromArgb(t.SurfaceColor),
        ["SurfaceContainerColor"] = Color.FromArgb(t.SurfaceContainerColor),
        ["OnSurfaceColor"] = Color.FromArgb(t.OnSurfaceColor),
        ["OnSurfaceMutedColor"] = Color.FromArgb(t.OnSurfaceMutedColor),
        ["PrimaryColor"] = Color.FromArgb(t.PrimaryColor),
        ["OnPrimaryColor"] = Color.FromArgb(t.OnPrimaryColor),
        ["AccentColor"] = Color.FromArgb(t.AccentColor),
        ["OnAccentColor"] = Color.FromArgb(t.OnAccentColor),
        ["SuccessColor"] = Color.FromArgb(t.SuccessColor),
        ["WarningColor"] = Color.FromArgb(t.WarningColor),
        ["DangerColor"] = Color.FromArgb(t.DangerColor),
        ["OutlineColor"] = Color.FromArgb(t.OutlineColor),
        ["HeroSurfaceColor"] = Color.FromArgb(t.HeroSurfaceColor),
        ["OnHeroSurfaceColor"] = Color.FromArgb(t.OnHeroSurfaceColor)
    };
}
