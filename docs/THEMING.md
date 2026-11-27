# Theming & "Ledger" Design System

## Typography & Spacing
- **UI Font**: Plus Jakarta Sans (`JakartaRegular`, `JakartaMedium`, `JakartaSemiBold`, `JakartaBold`)
- **Tabular / Monospace Font**: JetBrains Mono (`JetBrainsMonoRegular`, `JetBrainsMonoMedium`, `JetBrainsMonoSemiBold`, `JetBrainsMonoBold`) — used for clock digits, receipt numbers, reference IDs, room keys, and currency figures.
- **Icons**: Google Material Symbols Rounded (`MaterialSymbolsRounded.ttf`) mapped in `PaymentTracker.Core.Design.Icons`. Zero emojis are used anywhere in the UI.
- **Spacing scale**: `4 / 8 / 12 / 16 / 24 / 32`. Card radius `20`, Hero card radius `24`, Chip radius `99`.

## Color Tokens (`DynamicResource`)
All XAML pages bind exclusively to `DynamicResource` keys swapped at runtime by `ThemeService`:
`SurfaceColor`, `SurfaceContainerColor`, `OnSurfaceColor`, `OnSurfaceMutedColor`, `PrimaryColor`, `OnPrimaryColor`, `AccentColor`, `OnAccentColor`, `SuccessColor`, `WarningColor`, `DangerColor`, `OutlineColor`, `HeroSurfaceColor`, `OnHeroSurfaceColor`.

## Palettes & Contrast
- Free palettes: **Ledger Navy** (default), **Campus Maroon**, **Ocean Teal**.
- Pro palettes: **Forest Sage**, **Sunset Amber**, **Royal Violet**, **Custom Accent**.
- Modes: **System / Light / Dark**, plus **AMOLED Pure Black** (`#000000` surface) for Dark mode.
- Semantic verifier colors (`SuccessColor`, `WarningColor`, `DangerColor`) stay fixed across palettes so QR verification verdicts never change meaning.
- All palettes are unit-tested (`ThemeContrastTests`) with WCAG 2.1 contrast ratio >= 4.5:1 for body text and primary/hero labels across Light, Dark, and AMOLED variants.
