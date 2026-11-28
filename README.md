<div align="center">

<img src="brand/icon-256.png" alt="QR Payment Tracker" width="128" height="128">

# QR Payment Tracker

**Student payment tracking · tamper-proof QR receipts · treasury reconciliation**

A cross-platform treasury app for student organizations: record fees, issue HMAC-signed QR receipts that can be verified later, and close the day with cash that always balances.

[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![C#](https://img.shields.io/badge/C%23-13-239120)](https://learn.microsoft.com/dotnet/csharp/)
[![.NET MAUI](https://img.shields.io/badge/.NET%20MAUI-Android%20·%20iOS%20·%20Windows%20·%20macOS-512BD4)](https://dotnet.microsoft.com/apps/maui)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-SignalR-512BD4)](https://learn.microsoft.com/aspnet/core/)
[![SQLite](https://img.shields.io/badge/SQLite-local%20first-003B57)](https://www.sqlite.org/)
[![Platforms](https://img.shields.io/badge/platforms-Android%20·%20iOS%20·%20Windows%20·%20macOS%20·%20Web-34D399)]()

</div>

---

## Table of contents

- [Overview](#overview)
- [Features](#features)
- [Screens](#screens)
- [Tech stack](#tech-stack)
- [Project layout](#project-layout)
- [Getting started](#getting-started)
  - [1. Run the tests](#1-run-the-tests)
  - [2. Run the cloud server & admin console](#2-run-the-cloud-server--admin-console)
  - [3. Deploy the Firebase admin console (optional)](#3-deploy-the-firebase-admin-console-optional)
  - [4. Build the MAUI app](#4-build-the-maui-app)
- [Account modes](#account-modes)
- [Roles & permissions](#roles--permissions)
- [Security](#security)
- [Monetization](#monetization)
- [Theming](#theming)
- [Cloud API](#cloud-api)
- [Testing](#testing)
- [Roadmap](#roadmap)
- [License](#license)

---

## Overview

QR Payment Tracker is built for the people who collect money for a division or org: a treasurer records a payment, the app issues a **tamper-evident QR receipt**, and anyone can scan that receipt later to confirm it is authentic, voided, or forged. Multiple collectors stay in sync, and a **cash turnover** flow makes sure the physical cash that changes hands always reconciles.

It runs **offline first** on a single device, or signed in with a **cloud account** for multi-room, multi-officer collaboration.

- **Currency:** Philippine Peso (`₱#,##0.00`, `en-PH`), stored as `decimal`.
- **Offline-first:** every ledger table lives in on-device SQLite; cloud sync is additive.
- **Tamper-evident:** receipts are HMAC-SHA256 signed and verifiable on-device.

## Features

- **Two account modes**
  - **Guest (local):** no sign-in, a single on-device workspace, cash-count day-close snapshots, JSON backup/restore, and a seamless *"Create account & keep my data"* migration.
  - **Cloud account:** multi-room collaboration, `KEY-XXXXXX` + PBKDF2-HMAC-SHA256 room credentials, Owner/Collector/Auditor roles, an approval queue, outbox sync, proof-media upload, and real-time SignalR revocation.
- **Tamper-evident QR receipts & verifier** — HMAC-SHA256 signed QR receipts (backward compatible with the original Android/Java app), live camera & gallery QR decoding, and paper-ticket PNG export & share.
- **Duplicate payment guard** — blocks accidental double payments, shows the existing receipt, and logs every override with a reason.
- **Cash turnover & shift reconciliation** — denomination counter (`₱1,000` → `₱1`), per-collector cash-on-hand tracking, owner confirm/dispute workflow, and signed QR turnover slips.
- **Expenses, roster & export** — categorized expenses, per-student paid/partial/unpaid roster, merged-subfolder totals, and Excel (`.xlsx`) export (Pro).
- **Audit trail** — append-only log of every room, member, folder, payment, expense, receipt, export, and security action.
- **Phase 2 online backend & admin web UI** (`src/PaymentTracker.Server`) — full REST API + SignalR hub, server-side duplicate guard, void-always-wins conflict resolution, HMAC-signed media uploads, store-billing verification, and campus/org email-domain license provisioning, with a built-in **Ledger Admin Console** at `http://localhost:5180/`.
- **Monetization & theming** — freemium feature gates, store billing abstraction, a Home-only AdMob banner (Android/iOS), and 7 WCAG-AA color palettes with System/Light/Dark/AMOLED modes.

## Screens

| Welcome | Record | Receipt | Verify | Reconcile |
|---|---|---|---|---|
| Guest vs. Cloud | New payment | QR paper ticket | Authentic / Voided / Tampered | Cash count & turnover |

> Add screenshots to `docs/screenshots/` and link them here.

## Tech stack

| Layer | Technology |
|---|---|
| App | .NET 10, C# 13, **.NET MAUI** (XAML + MVVM, CommunityToolkit.Mvvm) |
| Local data | **SQLite** (`sqlite-net-pcl`), `PRAGMA user_version` migrations, sync outbox |
| QR | `ZXing.Net.Maui` (scan + generate), `ZXing.Net` + SkiaSharp (decode from image) |
| Backend | **ASP.NET Core** (.NET 10) REST API + **SignalR** hub |
| Auth / media | **Firebase Authentication**, **Cloudinary** (server-signed proof uploads) |
| Export | MiniExcel (`.xlsx`) |
| Tests | xUnit (Core + `WebApplicationFactory` integration) |

## Project layout

```
PaymentTracker.sln / PaymentTracker.slnx
├─ src/PaymentTracker.App/            # .NET MAUI app: Views, ViewModels, Controls, Platforms, Resources
├─ src/PaymentTracker.Core/           # Pure .NET 10 domain models, rules, crypto, themes, Excel export
├─ src/PaymentTracker.Data/           # SQLite repositories, migrations, SyncEngine, cloud APIs
├─ src/PaymentTracker.Server/         # ASP.NET Core REST API, SignalR hub, Ledger Admin web UI
├─ tests/PaymentTracker.Core.Tests/   # Core & SQLite migration tests
├─ tests/PaymentTracker.Server.Tests/ # End-to-end WebApplicationFactory integration tests
├─ firebase/                          # Firestore rules + admin console hosting
└─ docs/                              # API_CONTRACT.md, ARCHITECTURE.md, MONETIZATION.md, THEMING.md
```

## Getting started

**Prerequisites:** .NET 10 SDK, and the MAUI workloads (`dotnet workload install maui`).

### 1. Run the tests

```powershell
dotnet test PaymentTracker.sln -c Release
```

### 2. Run the cloud server & admin console

```powershell
dotnet run --project src/PaymentTracker.Server/PaymentTracker.Server.csproj
```

- **Admin web UI:** `http://localhost:5180/` — default seeded admin `admin@paymenttracker.local` / `AdminPass2026!` *(change this before any real deployment).*
- **MAUI Windows client:** tap **Simulated Cloud** on the Sign In screen (or **Me → Cloud Server**) and enter `http://localhost:5180`.
- **Android emulator client:** enter `http://10.0.2.2:5180` (leave blank to fall back to the local simulated cloud).

### 3. Deploy the Firebase admin console (optional)

The app connects directly to **Firebase Authentication** and **Cloudinary** out of the box while keeping ledger tables offline in SQLite. To host the admin console:

```powershell
cd firebase
npm install -g firebase-tools
firebase login
firebase deploy
```

Then open your Firebase Hosting URL, sign in, and check **First-time setup: claim administrator access** on your first login.

### 4. Build the MAUI app

```powershell
dotnet build src/PaymentTracker.App/PaymentTracker.App.csproj -f net10.0-windows10.0.19041.0 -c Debug
dotnet build src/PaymentTracker.App/PaymentTracker.App.csproj -f net10.0-android -c Debug
```

> iOS and Mac Catalyst compile from the same codebase but require a Mac to build.

## Account modes

| | Guest (local) | Cloud account |
|---|---|---|
| Sign-in | None | Email + password (verified) |
| Storage | On-device SQLite only | SQLite + cloud sync |
| Rooms | 1 local workspace | Multiple, with members |
| Collaboration | — | Roles, approval queue, real-time sync |
| Upgrade path | *"Create account & keep my data"* migrates the local workspace to the cloud | — |

## Roles & permissions

| Role | Capabilities |
|---|---|
| **Owner** | Everything, including room settings, members, security, and deletion |
| **Collector** | Folders, payments, expenses, roster, scan, export, void |
| **Auditor** | Read-only + scan/verify |

Controls the role cannot use are hidden and disabled in the UI **and** re-checked in the service layer (and again on the server in cloud mode).

## Security

- **Room credentials:** `KEY-XXXXXX` room key + password, hashed with **PBKDF2-HMAC-SHA256** (65,536 iterations, 256-bit key, 16-byte salt, constant-time compare). Compatible with the original Android `PBKDF2WithHmacSHA256` vectors.
- **Receipt signing:** `HMAC-SHA256(roomSecret, receiptNo|sectionId|firstName|lastName|amount|paymentMode|referenceNumber|createdAt)`, Base64Url; QR payload is `receiptNo|signature`.
- **Real-time revocation:** when the server reports a member removed/banned or a room deleted, the client wipes that room's secrets and cached data.
- **Media:** proof images are uploaded via **server-signed URLs** — the client never holds storage secrets.

## Monetization

Default prices (configured in `MonetizationOptions`, not hard-coded in views):

| Capability | Guest (local) | Free cloud | Pro |
|---|---|---|---|
| Storage | On-device only | Cloud sync | Cloud sync |
| Active cloud rooms | 1 local workspace | Up to 2 | Unlimited |
| Members per room | Self | Owner + 2 officers | Unlimited |
| Excel export | 🔒 | 🔒 | ✅ |
| Custom receipt prefix & footer | 🔒 | 🔒 | ✅ |
| Cash turnover approvals | Self count only | ✅ | ✅ |
| Themes | 3 palettes | 3 palettes | All 7 + custom accent |
| Ads | Home banner | Home banner | None |

- **Room Pro Pass** (`room_pro_semester`) — ₱149 / semester (unlocks Pro for everyone in one room)
- **Pro Monthly** (`pro_monthly`) — ₱99 / month (all rooms you own)
- **Remove Ads** (`remove_ads`) — ₱79 one-time
- **Campus / Org License** — provisioned server-side; the app shows *"Licensed by {Org}"*

Digital upgrades use native store billing (Google Play / App Store / Microsoft Store). There is no in-app GCash/Maya checkout for digital unlocks. Expired entitlements never delete or hide data — over-limit rooms become read-only until upgraded or archived.

## Theming

Seven WCAG-AA palettes — **Ledger Navy** (default), Campus Maroon, Ocean Teal, Forest Sage, Sunset Amber, Royal Violet, and Custom Accent — each with System / Light / Dark and an **AMOLED Black** mode. Themes swap at runtime with no restart; success/warning/danger colors stay fixed so verifier verdicts never change meaning.

## Cloud API

REST + SignalR, defined in [`docs/API_CONTRACT.md`](docs/API_CONTRACT.md).

```
Auth     POST /auth/register · /auth/login · /auth/refresh · /auth/verify-email
         /auth/forgot-password · /auth/change-password · PATCH /auth/profile · DELETE /auth/account
Rooms    GET/POST /rooms · PATCH/DELETE /rooms/{id} · POST /rooms/join · /rooms/{id}/rotate
Members  GET /rooms/{id}/members · PATCH/DELETE /rooms/{id}/members/{uid}
Sync     POST /rooms/{id}/sync/push · GET /rooms/{id}/sync/pull?since={cursor}
Realtime SignalR hub /hubs/rooms → RoomChanged · MemberRevoked · RoomDeleted
Media    POST /media/upload-url   Billing  POST /billing/verify · GET /me/entitlements
```

## Testing

```powershell
dotnet test PaymentTracker.sln -c Release
```

- `PaymentTracker.Core.Tests` — duplicate guard, online-proof rule, HMAC signing/verification (incl. Android compatibility), PBKDF2 vectors, money math with merged subfolders, feature-gate matrix, migration upgrade, theme contrast.
- `PaymentTracker.Server.Tests` — end-to-end `WebApplicationFactory` integration tests.

## Roadmap

- [x] Phase 1 — MAUI app, local SQLite, QR receipts, cash turnover, theming
- [x] Phase 2 — ASP.NET Core server, SignalR sync, admin console, store-billing verification
- [ ] Push notifications for approvals and turnover disputes
- [ ] Report exports (PDF statements)

## License

No license file is included yet. Until a `LICENSE` is added, this project is **"all rights reserved"** by default — add one (e.g. MIT) to let others use it.

---

<div align="center">
Dates and times are Philippine time · Built with .NET MAUI
</div>
