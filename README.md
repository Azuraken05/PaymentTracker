# QR Payment Tracker (.NET MAUI Edition + Cloud Server & Admin Console)

Cross-platform student payment tracking, tamper-evident QR receipt verification, and treasury reconciliation system built with **.NET 10**, **C# 13**, **.NET MAUI**, **ASP.NET Core + SignalR**, and **SQLite**.

## Features
- **Two Account Modes**:
  - **Guest (Local)**: Zero sign-in, single local workspace on-device, cash count day-close snapshots, JSON backup/restore, seamless *"Create account & keep my data"* migration.
  - **Cloud Account**: Multi-room collaboration, `KEY-XXXXXX` + PBKDF2-HMAC-SHA256 room credentials, Owner/Collector/Auditor RBAC, approval queue, outbox sync, proof media upload, and real-time SignalR revocation.
- **Phase 2 Online Backend & Admin Web UI (`src/PaymentTracker.Server`)**:
  - Full REST API + SignalR hub (`/hubs/rooms`) matching [docs/API_CONTRACT.md](docs/API_CONTRACT.md).
  - Server-side duplicate payment guard, Void-always-wins conflict resolution, HMAC-signed proof media uploads, store billing verification, and Campus/Org email-domain license auto-provisioning.
  - Built-in **Ledger Admin Console** web UI served at `http://localhost:5180/`.
- **Tamper-Evident QR Receipts & Verifier**: HMAC-SHA256 signed QR receipts (including backward compatibility with the Android Java app), live camera & gallery QR decoding, paper-ticket PNG export & share.
- **Cash Turnover & Shift Reconciliation**: Denomination counter (`₱1,000` down to `₱1`), collector cash-on-hand tracking, Owner confirmation/dispute workflow, and signed QR Turnover Slips.
- **Monetization & Theming**: `IFeatureGate` freemium tiers, store billing abstraction, Home-only adaptive AdMob banner (Android/iOS), 7 WCAG AA palettes + System/Light/Dark/AMOLED modes.

## Project Layout
```
PaymentTracker.sln / PaymentTracker.slnx
├─ src/PaymentTracker.App/            # .NET MAUI App (Views, ViewModels, Controls, Platforms, Resources)
├─ src/PaymentTracker.Core/           # Pure .NET 10 domain models, rules, crypto, themes, Excel export
├─ src/PaymentTracker.Data/           # SQLite repositories, PRAGMA user_version migrations, SyncEngine, Cloud APIs
├─ src/PaymentTracker.Server/         # ASP.NET Core .NET 10 REST API, SignalR Hub, & Ledger Admin Web UI
├─ tests/PaymentTracker.Core.Tests/   # Core & SQLite migration xUnit tests
├─ tests/PaymentTracker.Server.Tests/ # End-to-end WebApplicationFactory integration tests
└─ docs/                              # API_CONTRACT.md, ARCHITECTURE.md, MONETIZATION.md, THEMING.md
```

## Build & Run

### 1. Run All Tests (Core + Server Integration)
```powershell
dotnet test PaymentTracker.sln -c Release
```

### 2. Run the Phase 2 Cloud Server & Admin Console
```powershell
dotnet run --project src/PaymentTracker.Server/PaymentTracker.Server.csproj
```
- Admin Web UI: `http://localhost:5180/` (Default seeded admin: `admin@paymenttracker.local` / `AdminPass2026!`)
- Connect MAUI Windows client: tap **Simulated Cloud** on the Sign In screen (or **Me → Cloud Server**) and enter `http://localhost:5180`.
- Connect Android Emulator client: enter `http://10.0.2.2:5180` (leave blank to switch back to local Simulated Cloud).

### 3. Deploy Firebase Hosting Admin Console (Optional, Spark Free Tier)
The MAUI app connects directly to **Firebase Authentication** (`payment-tracker-qr`) and **Cloudinary** (`mwl6kszh` / `payment_proofs_unsigned`) out of the box while keeping ledger tables offline in SQLite. To host the Admin Console at `https://payment-tracker-qr.web.app`:
```powershell
cd firebase
npm install -g firebase-tools
firebase login
firebase deploy
```
Then open `https://payment-tracker-qr.web.app`, sign in with your Firebase email/password, and check **First-time setup: claim administrator access** on your initial login.

### 4. Build MAUI App (Windows & Android)
```powershell
dotnet build src/PaymentTracker.App/PaymentTracker.App.csproj -f net10.0-windows10.0.19041.0 -c Debug
dotnet build src/PaymentTracker.App/PaymentTracker.App.csproj -f net10.0-android -c Debug
```
