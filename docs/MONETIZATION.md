# Monetization & Feature Gating

## Plans & Pricing (`MonetizationOptions`)
| Capability | Guest (Local) | Free Cloud | Pro |
|---|---|---|---|
| Storage | On-device SQLite only | Cloud sync | Cloud sync |
| Active Cloud Rooms | 1 local workspace | Up to 2 | Unlimited (`ProMonthly` / `OrgLicense`) |
| Members per Room | Self (`Owner`) | Owner + 2 officers | Unlimited |
| Excel Export (`.xlsx`) | Locked | Locked | Unlocked |
| Custom Receipt Prefix & Footer | Locked | Locked | Unlocked |
| Cash Turnover Approvals | Self cash count only | Unlocked | Unlocked |
| Themes | 3 free palettes | 3 free palettes | All 7 palettes + Custom Accent |
| Ads | Banner on Home | Banner on Home | None |

Default prices configured in `MonetizationOptions`:
- **Room Pro Pass** (`room_pro_semester`): ₱149 / semester (unlocks Pro for all members inside one room)
- **Pro Monthly** (`pro_monthly`): ₱99 / month (unlocks Pro across all rooms owned by the user)
- **Remove Ads** (`remove_ads`): ₱79 one-time
- **Campus / Org License**: provisioned server-side (`EntitlementSource.OrgLicense`); app displays *"Licensed by {Org name}"*.

## Store Policy & Billing Security
- Digital upgrades use native store billing (`IBillingService` -> `Plugin.InAppBilling` for Google Play / App Store / Microsoft Store). No in-app GCash/Maya checkout links exist for digital unlocks.
- Purchase tokens are sent to `POST /billing/verify` (Phase 2).
- `FakeBillingService` is compiled **only** under `#if DEBUG` and displays an explicit *"TEST PURCHASE MODE (DEBUG BUILD ONLY)"* banner; Release builds compile only `StoreBillingService` and never grant Pro from client-only flags.
- Safe downgrade: expired entitlements never delete or hide data; over-limit extra cloud rooms become read-only until upgraded or archived.

## Ads (`IAdService`)
- Adaptive banner rendered via `AdBannerView` (`Plugin.MauiMTAdmob`) on **HomePage only** on Android/iOS, using Google's official test ad unit IDs in Debug.
- Never shown on Scan, New Payment, Edit Receipt, Receipt Detail, or dialogs.
- No-op on Windows and Mac Catalyst; hidden for Pro and Remove Ads users.
