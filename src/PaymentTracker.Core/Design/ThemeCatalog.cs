using PaymentTracker.Core.Enums;

namespace PaymentTracker.Core.Design;

public sealed record ThemeTokenSet(
    string SurfaceColor,
    string SurfaceContainerColor,
    string OnSurfaceColor,
    string OnSurfaceMutedColor,
    string PrimaryColor,
    string OnPrimaryColor,
    string AccentColor,
    string OnAccentColor,
    string SuccessColor,
    string WarningColor,
    string DangerColor,
    string OutlineColor,
    string HeroSurfaceColor,
    string OnHeroSurfaceColor);

public sealed record ThemePaletteDefinition(
    ThemePaletteId Id,
    string Name,
    string Description,
    bool IsProOnly,
    string PreviewPrimaryHex,
    string PreviewAccentHex,
    ThemeTokenSet Light,
    ThemeTokenSet Dark,
    ThemeTokenSet AmoledDark);

public static class ContrastCalculator
{
    public static double GetContrastRatio(string hexForeground, string hexBackground)
    {
        var l1 = GetRelativeLuminance(hexForeground);
        var l2 = GetRelativeLuminance(hexBackground);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static double GetRelativeLuminance(string hex)
    {
        var (r, g, b) = ParseHex(hex);
        return 0.2126 * Linearize(r / 255.0) +
               0.7152 * Linearize(g / 255.0) +
               0.0722 * Linearize(b / 255.0);
    }

    private static double Linearize(double channel) =>
        channel <= 0.03928
            ? channel / 12.92
            : Math.Pow((channel + 0.055) / 1.055, 2.4);

    public static (byte R, byte G, byte B) ParseHex(string hex)
    {
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 8)
        {
            clean = clean[2..]; // strip alpha
        }
        if (clean.Length != 6)
        {
            throw new ArgumentException($"Invalid hex color: {hex}", nameof(hex));
        }

        var r = Convert.ToByte(clean[..2], 16);
        var g = Convert.ToByte(clean[2..4], 16);
        var b = Convert.ToByte(clean[4..6], 16);
        return (r, g, b);
    }

    public static string PickAccessibleForeground(string backgroundHex)
    {
        var whiteContrast = GetContrastRatio("#FFFFFF", backgroundHex);
        var darkContrast = GetContrastRatio("#0F172A", backgroundHex);
        return whiteContrast >= darkContrast ? "#FFFFFF" : "#0F172A";
    }
}

public static class ThemeCatalog
{
    // Fixed semantic status colors across ALL palettes so verifier verdicts never change meaning
    public const string LightSuccess = "#15803D";
    public const string LightWarning = "#B45309";
    public const string LightDanger = "#B91C1C";

    public const string DarkSuccess = "#4ADE80";
    public const string DarkWarning = "#FBBF24";
    public const string DarkDanger = "#F87171";

    public static readonly IReadOnlyList<ThemePaletteDefinition> Palettes =
    [
        new(
            ThemePaletteId.LedgerNavy,
            "Ledger Navy",
            "Default fintech slate navy with emerald accents",
            IsProOnly: false,
            PreviewPrimaryHex: "#0F172A",
            PreviewAccentHex: "#10B981",
            Light: new(
                SurfaceColor: "#F8FAFC",
                SurfaceContainerColor: "#FFFFFF",
                OnSurfaceColor: "#0F172A",
                OnSurfaceMutedColor: "#475569",
                PrimaryColor: "#0F172A",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#047857",
                OnAccentColor: "#FFFFFF",
                SuccessColor: LightSuccess,
                WarningColor: LightWarning,
                DangerColor: LightDanger,
                OutlineColor: "#CBD5E1",
                HeroSurfaceColor: "#0F172A",
                OnHeroSurfaceColor: "#F8FAFC"),
            Dark: new(
                SurfaceColor: "#0B1120",
                SurfaceContainerColor: "#131C31",
                OnSurfaceColor: "#F1F5F9",
                OnSurfaceMutedColor: "#94A3B8",
                PrimaryColor: "#10B981",
                OnPrimaryColor: "#022C22",
                AccentColor: "#10B981",
                OnAccentColor: "#022C22",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#24324B",
                HeroSurfaceColor: "#172542",
                OnHeroSurfaceColor: "#F8FAFC"),
            AmoledDark: new(
                SurfaceColor: "#000000",
                SurfaceContainerColor: "#0E1422",
                OnSurfaceColor: "#F8FAFC",
                OnSurfaceMutedColor: "#94A3B8",
                PrimaryColor: "#10B981",
                OnPrimaryColor: "#022C22",
                AccentColor: "#10B981",
                OnAccentColor: "#022C22",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#1E293B",
                HeroSurfaceColor: "#0F172A",
                OnHeroSurfaceColor: "#F8FAFC")),

        new(
            ThemePaletteId.CampusMaroon,
            "Campus Maroon",
            "Classic university maroon and warm gold",
            IsProOnly: false,
            PreviewPrimaryHex: "#7F1D1D",
            PreviewAccentHex: "#D4A017",
            Light: new(
                SurfaceColor: "#FAF8F7",
                SurfaceContainerColor: "#FFFFFF",
                OnSurfaceColor: "#1C1917",
                OnSurfaceMutedColor: "#57534E",
                PrimaryColor: "#7F1D1D",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#92400E",
                OnAccentColor: "#FFFFFF",
                SuccessColor: LightSuccess,
                WarningColor: LightWarning,
                DangerColor: LightDanger,
                OutlineColor: "#D6D3D1",
                HeroSurfaceColor: "#5C1313",
                OnHeroSurfaceColor: "#FEF2F2"),
            Dark: new(
                SurfaceColor: "#140D0E",
                SurfaceContainerColor: "#211517",
                OnSurfaceColor: "#F5F5F4",
                OnSurfaceMutedColor: "#A8A29E",
                PrimaryColor: "#B91C1C",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#FBBF24",
                OnAccentColor: "#451A03",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#3B2629",
                HeroSurfaceColor: "#3F1214",
                OnHeroSurfaceColor: "#FEF2F2"),
            AmoledDark: new(
                SurfaceColor: "#000000",
                SurfaceContainerColor: "#140B0C",
                OnSurfaceColor: "#F5F5F4",
                OnSurfaceMutedColor: "#A8A29E",
                PrimaryColor: "#B91C1C",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#FBBF24",
                OnAccentColor: "#451A03",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#2F1B1D",
                HeroSurfaceColor: "#2D0B0D",
                OnHeroSurfaceColor: "#FEF2F2")),

        new(
            ThemePaletteId.OceanTeal,
            "Ocean Teal",
            "Deep coastal teal paired with crisp sky blue",
            IsProOnly: false,
            PreviewPrimaryHex: "#0F766E",
            PreviewAccentHex: "#38BDF8",
            Light: new(
                SurfaceColor: "#F4FAFA",
                SurfaceContainerColor: "#FFFFFF",
                OnSurfaceColor: "#0F172A",
                OnSurfaceMutedColor: "#475569",
                PrimaryColor: "#0F766E",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#0369A1",
                OnAccentColor: "#FFFFFF",
                SuccessColor: LightSuccess,
                WarningColor: LightWarning,
                DangerColor: LightDanger,
                OutlineColor: "#CBD5E1",
                HeroSurfaceColor: "#115E59",
                OnHeroSurfaceColor: "#F0FDFA"),
            Dark: new(
                SurfaceColor: "#071517",
                SurfaceContainerColor: "#0E2226",
                OnSurfaceColor: "#F0FDFA",
                OnSurfaceMutedColor: "#99B3B8",
                PrimaryColor: "#5EEAD4",
                OnPrimaryColor: "#042F2E",
                AccentColor: "#38BDF8",
                OnAccentColor: "#082F49",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#1D3B40",
                HeroSurfaceColor: "#0F3438",
                OnHeroSurfaceColor: "#F0FDFA"),
            AmoledDark: new(
                SurfaceColor: "#000000",
                SurfaceContainerColor: "#08171A",
                OnSurfaceColor: "#F0FDFA",
                OnSurfaceMutedColor: "#99B3B8",
                PrimaryColor: "#5EEAD4",
                OnPrimaryColor: "#042F2E",
                AccentColor: "#38BDF8",
                OnAccentColor: "#082F49",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#163034",
                HeroSurfaceColor: "#0A272B",
                OnHeroSurfaceColor: "#F0FDFA")),

        new(
            ThemePaletteId.ForestSage,
            "Forest Sage",
            "Botanical evergreen with soft sage highlights",
            IsProOnly: true,
            PreviewPrimaryHex: "#14532D",
            PreviewAccentHex: "#86EFAC",
            Light: new(
                SurfaceColor: "#F6FAF7",
                SurfaceContainerColor: "#FFFFFF",
                OnSurfaceColor: "#0F1F14",
                OnSurfaceMutedColor: "#475E4E",
                PrimaryColor: "#14532D",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#166534",
                OnAccentColor: "#FFFFFF",
                SuccessColor: LightSuccess,
                WarningColor: LightWarning,
                DangerColor: LightDanger,
                OutlineColor: "#C8DAD0",
                HeroSurfaceColor: "#14532D",
                OnHeroSurfaceColor: "#F0FDF4"),
            Dark: new(
                SurfaceColor: "#08140C",
                SurfaceContainerColor: "#102216",
                OnSurfaceColor: "#ECFDF5",
                OnSurfaceMutedColor: "#93B09D",
                PrimaryColor: "#86EFAC",
                OnPrimaryColor: "#052E16",
                AccentColor: "#4ADE80",
                OnAccentColor: "#052E16",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#1E3B27",
                HeroSurfaceColor: "#143720",
                OnHeroSurfaceColor: "#F0FDF4"),
            AmoledDark: new(
                SurfaceColor: "#000000",
                SurfaceContainerColor: "#0A170E",
                OnSurfaceColor: "#ECFDF5",
                OnSurfaceMutedColor: "#93B09D",
                PrimaryColor: "#86EFAC",
                OnPrimaryColor: "#052E16",
                AccentColor: "#4ADE80",
                OnAccentColor: "#052E16",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#183020",
                HeroSurfaceColor: "#0F2918",
                OnHeroSurfaceColor: "#F0FDF4")),

        new(
            ThemePaletteId.SunsetAmber,
            "Sunset Amber",
            "Warm espresso rust and amber gold",
            IsProOnly: true,
            PreviewPrimaryHex: "#7C2D12",
            PreviewAccentHex: "#F59E0B",
            Light: new(
                SurfaceColor: "#FFFBF7",
                SurfaceContainerColor: "#FFFFFF",
                OnSurfaceColor: "#1F140E",
                OnSurfaceMutedColor: "#5C473C",
                PrimaryColor: "#7C2D12",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#B45309",
                OnAccentColor: "#FFFFFF",
                SuccessColor: LightSuccess,
                WarningColor: LightWarning,
                DangerColor: LightDanger,
                OutlineColor: "#E2D2C5",
                HeroSurfaceColor: "#7C2D12",
                OnHeroSurfaceColor: "#FFF7ED"),
            Dark: new(
                SurfaceColor: "#160D09",
                SurfaceContainerColor: "#241610",
                OnSurfaceColor: "#FFF7ED",
                OnSurfaceMutedColor: "#BCA497",
                PrimaryColor: "#F59E0B",
                OnPrimaryColor: "#1C1917",
                AccentColor: "#F59E0B",
                OnAccentColor: "#1C1917",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#3D261C",
                HeroSurfaceColor: "#4A1B0B",
                OnHeroSurfaceColor: "#FFF7ED"),
            AmoledDark: new(
                SurfaceColor: "#000000",
                SurfaceContainerColor: "#160D09",
                OnSurfaceColor: "#FFF7ED",
                OnSurfaceMutedColor: "#BCA497",
                PrimaryColor: "#F59E0B",
                OnPrimaryColor: "#1C1917",
                AccentColor: "#F59E0B",
                OnAccentColor: "#1C1917",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#321F16",
                HeroSurfaceColor: "#361308",
                OnHeroSurfaceColor: "#FFF7ED")),

        new(
            ThemePaletteId.RoyalViolet,
            "Royal Violet",
            "Deep plum indigo with soft lilac accents",
            IsProOnly: true,
            PreviewPrimaryHex: "#3B0764",
            PreviewAccentHex: "#C084FC",
            Light: new(
                SurfaceColor: "#FAF7FE",
                SurfaceContainerColor: "#FFFFFF",
                OnSurfaceColor: "#1A1026",
                OnSurfaceMutedColor: "#56486B",
                PrimaryColor: "#3B0764",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#6B21A8",
                OnAccentColor: "#FFFFFF",
                SuccessColor: LightSuccess,
                WarningColor: LightWarning,
                DangerColor: LightDanger,
                OutlineColor: "#D8CCE8",
                HeroSurfaceColor: "#3B0764",
                OnHeroSurfaceColor: "#FAF5FF"),
            Dark: new(
                SurfaceColor: "#11081B",
                SurfaceContainerColor: "#1D102C",
                OnSurfaceColor: "#FAF5FF",
                OnSurfaceMutedColor: "#AE9CC4",
                PrimaryColor: "#7C3AED",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#C084FC",
                OnAccentColor: "#2E1065",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#34204D",
                HeroSurfaceColor: "#2B0C4B",
                OnHeroSurfaceColor: "#FAF5FF"),
            AmoledDark: new(
                SurfaceColor: "#000000",
                SurfaceContainerColor: "#12091C",
                OnSurfaceColor: "#FAF5FF",
                OnSurfaceMutedColor: "#AE9CC4",
                PrimaryColor: "#7C3AED",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#C084FC",
                OnAccentColor: "#2E1065",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#29183D",
                HeroSurfaceColor: "#200838",
                OnHeroSurfaceColor: "#FAF5FF")),

        new(
            ThemePaletteId.CustomAccent,
            "Custom Accent",
            "Neutral ledger surfaces with your custom accent color",
            IsProOnly: true,
            PreviewPrimaryHex: "#1E293B",
            PreviewAccentHex: "#2563EB",
            Light: new(
                SurfaceColor: "#F8FAFC",
                SurfaceContainerColor: "#FFFFFF",
                OnSurfaceColor: "#0F172A",
                OnSurfaceMutedColor: "#475569",
                PrimaryColor: "#1D4ED8",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#1D4ED8",
                OnAccentColor: "#FFFFFF",
                SuccessColor: LightSuccess,
                WarningColor: LightWarning,
                DangerColor: LightDanger,
                OutlineColor: "#CBD5E1",
                HeroSurfaceColor: "#0F172A",
                OnHeroSurfaceColor: "#F8FAFC"),
            Dark: new(
                SurfaceColor: "#0F1115",
                SurfaceContainerColor: "#181B22",
                OnSurfaceColor: "#F1F5F9",
                OnSurfaceMutedColor: "#94A3B8",
                PrimaryColor: "#2563EB",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#60A5FA",
                OnAccentColor: "#0F172A",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#2A2F3B",
                HeroSurfaceColor: "#181C26",
                OnHeroSurfaceColor: "#F8FAFC"),
            AmoledDark: new(
                SurfaceColor: "#000000",
                SurfaceContainerColor: "#101218",
                OnSurfaceColor: "#F8FAFC",
                OnSurfaceMutedColor: "#94A3B8",
                PrimaryColor: "#2563EB",
                OnPrimaryColor: "#FFFFFF",
                AccentColor: "#60A5FA",
                OnAccentColor: "#0F172A",
                SuccessColor: DarkSuccess,
                WarningColor: DarkWarning,
                DangerColor: DarkDanger,
                OutlineColor: "#222631",
                HeroSurfaceColor: "#11151E",
                OnHeroSurfaceColor: "#F8FAFC"))
    ];

    public static ThemeTokenSet ResolveTokens(
        ThemePaletteId paletteId,
        bool isDark,
        bool isAmoledBlack,
        string? customAccentHex = null)
    {
        var def = Palettes.FirstOrDefault(p => p.Id == paletteId) ?? Palettes[0];
        var baseSet = !isDark
            ? def.Light
            : (isAmoledBlack ? def.AmoledDark : def.Dark);

        if (paletteId == ThemePaletteId.CustomAccent && !string.IsNullOrWhiteSpace(customAccentHex))
        {
            var safeAccent = NormalizeAccessibleCustomColor(customAccentHex, isDark);
            var onAccent = ContrastCalculator.PickAccessibleForeground(safeAccent);
            return baseSet with
            {
                PrimaryColor = safeAccent,
                OnPrimaryColor = onAccent,
                AccentColor = safeAccent,
                OnAccentColor = onAccent
            };
        }

        return baseSet;
    }

    private static string NormalizeAccessibleCustomColor(string hex, bool isDark)
    {
        try
        {
            var (r, g, b) = ContrastCalculator.ParseHex(hex);
            var normalized = $"#{r:X2}{g:X2}{b:X2}";
            // Ensure chosen accent has >= 4.5:1 against either white or dark text
            var fg = ContrastCalculator.PickAccessibleForeground(normalized);
            if (ContrastCalculator.GetContrastRatio(fg, normalized) >= 4.5)
            {
                return normalized;
            }
        }
        catch
        {
            // Fall through to safe default
        }
        return isDark ? "#60A5FA" : "#1D4ED8";
    }
}
