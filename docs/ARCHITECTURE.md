# Architecture — QR Payment Tracker (.NET MAUI Edition)

## Solution Structure
- **`PaymentTracker.Core`** (`net10.0`, zero MAUI references): Domain models, enums, currency/validation/duplicate/financial/cash-turnover rules, PBKDF2 & HMAC-SHA256 crypto, `FeatureGate`, `ThemeCatalog` + WCAG AA `ContrastCalculator`, `ExcelExportService`, `Icons`, and service interfaces.
- **`PaymentTracker.Data`** (`net10.0`): `sqlite-net-pcl` row mappings (storing `decimal` values as exact invariant strings), `PRAGMA user_version` `DatabaseMigrationRunner` (additive `ALTER TABLE` / `CREATE TABLE IF NOT EXISTS` inside transactions, zero table drops), `SqliteWorkspaceStore`, `JsonBackupService`, `AccountUpgradeService`, `SimulatedCloudApi`, `HttpCloudApi`, `CloudApiRouter`, `SignalRRoomRealtimeClient`, `RoomRealtimeRouter`, and `SyncEngine`.
- **`PaymentTracker.App`** (.NET MAUI `.NET 10`): MVVM Views & ViewModels, `AppShell` responsive navigation (`TabBar` on phones, `FlyoutBehavior.Locked` rail on width >= 840), dynamic `ThemeService`, `SkiaSharp` proof compression & receipt PNG renderer, `ZXing.Net.Maui` camera scanner + `ZXing.Net.Bindings.SkiaSharp` gallery decoder, `Plugin.Fingerprint` App Lock, `Plugin.InAppBilling`, and `Plugin.MauiMTAdmob` (Android/iOS only).
- **`PaymentTracker.Server`** (ASP.NET Core `.NET 10`): SQLite WAL persistence (`ServerDatabase`), JWT Bearer auth + refresh tokens (`JwtTokenService`), SignalR real-time hub (`/hubs/rooms`), HMAC-SHA256 signed media upload/download (`/media/*`), Play/App Store & Org License billing verification (`/billing/verify`), Admin REST API (`/api/admin/*`), and the Ledger Admin Console web UI (`wwwroot/`).
- **`tests/PaymentTracker.Core.Tests`**: xUnit test suite covering Core and Data logic.
- **`tests/PaymentTracker.Server.Tests`**: End-to-end `WebApplicationFactory<Program>` integration tests covering Auth, Rooms, Signed Media, Sync conflict resolution, Admin Console, Org Licenses, and Revocation.

## Write Guard Pipeline
Every domain mutation passes through `LedgerWorkspaceService`:
1. **Role check**: `Owner` / `Collector` / `Auditor` (Auditors are strictly read-only; room security/member changes require `Owner`).
2. **Feature gate & over-limit check**: `IFeatureGate` + `IsRoomOverLimitReadOnly`.
3. **Archived check**: `room.IsArchived == true` blocks all writes while keeping receipts, QR verifier, and exports accessible.
4. **Local SQLite write**: persisted immediately offline-first.
5. **Immutable Audit Log**: appended with `ActorUserId`, `ActorName`, `ActorRole`, `DeviceInfo`.
6. **Sync Outbox**: when `AccountMode == Cloud && !room.IsLocalWorkspace`, enqueues a `SyncOutboxItem`.

## Cryptographic Compatibility with Legacy Android App
- **Room Passwords**: PBKDF2-HMAC-SHA256, 65,536 iterations, 256-bit key, 16-byte Base64 salt, lowercase hex digest, verified via `CryptographicOperations.FixedTimeEquals`.
- **QR Receipts**: Primary MAUI HMAC-SHA256 Base64Url over `receiptNo|sectionId|firstName|lastName|amount|paymentMode|referenceNumber|createdAt` with QR payload `{receiptNo}|{signature}`. `SignatureService.VerifyPaymentSignature` also checks the legacy Android uppercase-hex canonical string `receiptNo|sectionId|firstName|lastName|amount|createdAt` so Android-issued receipts verify seamlessly.
- **Cash Turnover Slips**: Signed with HMAC-SHA256 Base64Url (`TURNOVER|{SlipNo}|{Signature}`) and verifiable in `ScanPage`.

## Sync Engine & Conflict Resolution
- `CloudApiRouter` and `RoomRealtimeRouter` switch dynamically at runtime between `SimulatedCloudApi` (offline/demo default when `CloudOptions.BaseUrl` is empty) and `HttpCloudApi` / `SignalRRoomRealtimeClient` when the user configures a server URL.
- Before pushing outbox items, `SyncEngine` checks `Payment` and `Expense` proof photos with a local file path and missing `RemoteProofUrl`, requests an HMAC-signed upload URL (`ICloudApi.RequestUploadUrlAsync`), uploads the compressed photo (`ICloudApi.UploadMediaAsync`), and updates `RemoteProofUrl`.
- Outbox items push in batches per room with exponential backoff; `PaymentTracker.Server` enforces active member roles, unarchived status, duplicate payment checks, Void-always-wins conflict rules, and broadcasts `RoomChanged` via SignalR `/hubs/rooms`.
- Pull uses a per-room cursor (`ISyncCursorStore`).
- **Last-writer-wins on `UpdatedAt`**, except:
  - `AuditLogs` are strictly append-only.
  - `Voided` payments and expenses **always win** over unvoided edits.
- On `MemberRevoked` / `RoomDeleted`, `SyncEngine.WipeRevokedRoomAsync` deletes the room's signing secret from `ISecretStore` and clears cached local rows for that room.
