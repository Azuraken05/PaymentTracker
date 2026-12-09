<div align="center">

# QR Payment Tracker

**Student payment tracking · tamper-proof QR receipts · treasury reconciliation**

A cross-platform treasury system for schools and student organizations. Record money in and money out,
issue signed QR receipts that anyone can verify later, manage an organization from a web admin console,
and close the day with cash that balances.

[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![C#](https://img.shields.io/badge/C%23-13-239120)](https://learn.microsoft.com/dotnet/csharp/)
[![.NET MAUI](https://img.shields.io/badge/.NET%20MAUI-Android%20·%20iOS%20·%20Windows%20·%20macOS-512BD4)](https://dotnet.microsoft.com/apps/maui)
[![Blazor](https://img.shields.io/badge/Blazor-Web%20%26%20Admin-512BD4)](https://dotnet.microsoft.com/apps/aspnet/web-apps/blazor)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-SignalR-512BD4)](https://learn.microsoft.com/aspnet/core/)
[![SQLite](https://img.shields.io/badge/SQLite-offline%20first-003B57)](https://www.sqlite.org/)
[![Firebase](https://img.shields.io/badge/Firebase-Auth%20·%20Hosting-FFCA28)](https://firebase.google.com/)

</div>

---

## Table of contents

- [Overview](#overview)
- [Features](#features)
- [Tech stack](#tech-stack)
- [Project structure](#project-structure)
- [Getting started](#getting-started)
- [Configuration](#configuration)
- [Roles and access](#roles-and-access)
- [Ledger Assistant (AI)](#ledger-assistant-ai)
- [Security](#security)
- [Free vs Pro](#free-vs-pro)
- [Theming and accessibility](#theming-and-accessibility)
- [Cloud API](#cloud-api)
- [Testing](#testing)
- [Documentation](#documentation)
- [Roadmap](#roadmap)
- [License](#license)

---

## Overview

QR Payment Tracker is built for the treasurers and collectors who handle money for a class, division
or organization.

1. A collector records a payment.
2. The app issues a **tamper-evident QR receipt**.
3. Anyone can scan that receipt later to see whether it is **Authentic**, **Voided** or **Tampered**.

Several collectors stay in sync. Money going out (refunds, fund releases, expenses) is tracked next to
money coming in, and a **cash turnover** flow checks that the physical cash handed over matches the
ledger.

One codebase runs on **Android, iOS, Windows, macOS and the web**. The app works **offline after the
first sign-in** and syncs when it is back online.

| | |
|---|---|
| **Currency** | Philippine Peso (`₱#,##0.00`, `en-PH`), stored as `decimal` |
| **Offline-first** | Every ledger table lives in on-device SQLite; cloud sync is added on top |
| **Tamper-evident** | Receipts and turnover slips are HMAC-SHA256 signed and verified on-device |
| **Accounts** | Sign-in is required once; after that the app works offline |

## Features

**Payments and receipts**
- **Multi-item receipts** – one receipt can hold several line items from an org-defined catalog
  (for example a Division Shirt plus props).
- **Bulk / split receipts** – pay for several students in one entry and get a separate, uniquely
  signed QR receipt for each.
- **QR verifier** – scan with the camera or decode from a gallery image. Also verifies receipts made
  by the original Android (Java) version of the app.
- **Receipt tickets** – export and share a receipt as a PNG "paper ticket".
- **Duplicate payment guard** – blocks accidental double payments per item, shows the existing receipt,
  and logs every override with a reason.

**Treasury**
- **Money in and money out** – payments, disbursements (refunds, fund releases, remittances,
  reimbursements, advances) and categorized expenses. `Net = Gross − Expenses − Disbursements`.
- **Cash turnover** – denomination counter (₱1,000 down to ₱1), cash on hand per collector,
  owner confirm/dispute, and signed QR turnover slips.
- **Roster and export** – paid / partial / unpaid status per student, subfolder totals, and Excel
  (`.xlsx`) export.
- **Change History** – append-only, hash-chained log of every create / update / delete, with
  field-level diffs and a "Verify log" integrity check.

**Organization and platform**
- **Org configuration** – each school or org sets its own student-number format, item catalog and
  branding.
- **Web app** – the full app runs in the browser (Blazor, plus a Firebase-hosted web build).
- **Two-tier admin console** – a Platform Admin console for all orgs and an Org Co-Admin console for
  one org.
- **Ledger Assistant** – optional AI Q&A over the ledger (see below).
- **App Lock** – fingerprint / biometric lock on supported devices.
- **Backup and restore** – JSON backup of local workspaces.

## Tech stack

| Layer | Technology |
|---|---|
| Mobile / desktop | .NET 10, C# 13, **.NET MAUI** (XAML + MVVM with CommunityToolkit.Mvvm) |
| Web app and admin | **Blazor**, sharing `Core` and Razor components |
| Local data | **SQLite** (`sqlite-net-pcl`), `PRAGMA user_version` migrations, sync outbox |
| QR | `ZXing.Net.Maui` (scan + generate), `ZXing.Net` + SkiaSharp (decode from image) |
| Backend | **ASP.NET Core** REST API + **SignalR** hub, JWT auth, SQLite (WAL) |
| Auth / media | Firebase Authentication, Cloudinary uploads |
| AI (optional) | Groq (answers) + Gemini (embeddings), server-side only |
| Billing / ads | `Plugin.InAppBilling`, `Plugin.MauiMTAdmob` |
| Export | MiniExcel (`.xlsx`) |
| Tests | xUnit, `WebApplicationFactory` integration tests |

## Project structure

```
PaymentTracker.sln
├─ src/
│  ├─ PaymentTracker.Core/        # Platform-free domain models, rules, crypto, themes, export
│  ├─ PaymentTracker.Data/        # SQLite store, migrations, SyncEngine, cloud API clients
│  ├─ PaymentTracker.App/         # .NET MAUI app (Android, iOS, Windows, Mac Catalyst)
│  ├─ PaymentTracker.Web/         # Blazor web version of the app
│  ├─ PaymentTracker.AdminWeb/    # Blazor admin console (Platform Admin + Org Co-Admin)
│  ├─ PaymentTracker.Shared.UI/   # Razor components shared by Web and AdminWeb
│  └─ PaymentTracker.Server/      # ASP.NET Core REST API, SignalR hub, admin console UI
├─ tests/
│  ├─ PaymentTracker.Core.Tests/
│  └─ PaymentTracker.Server.Tests/
├─ firebase/                      # Firestore rules + static web hosting (app + /admin)
├─ docs/                          # Architecture, API contract, admin, monetization, theming
├─ .env.example                   # Template for local secrets
└─ SECURITY.md
```

## Getting started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- MAUI workload: `dotnet workload install maui`
- Android SDK (for Android builds); a Mac with Xcode for iOS / Mac Catalyst builds
- Optional: [Firebase CLI](https://firebase.google.com/docs/cli) to deploy the hosted web build

### 1. Clone and set up secrets

```bash
git clone https://github.com/Azuraken05/PaymentTracker.git
cd PaymentTracker
cp .env.example .env          # then fill in your own values
```

See [Configuration](#configuration) for what each value does. **Never commit `.env`.**

### 2. Run the tests

```bash
dotnet test PaymentTracker.sln -c Release
```

### 3. Run the server (API + admin console)

```bash
dotnet run --project src/PaymentTracker.Server
```

The server listens on `http://localhost:5180` (or `https://localhost:7180` with the `https` profile)
and serves the admin console at `/admin`. The first admin account is created from `SERVER_ADMIN_EMAIL`
and `SERVER_ADMIN_PASSWORD`.

### 4. Run the web app and Blazor admin

```bash
dotnet run --project src/PaymentTracker.Web        # https://localhost:45584
dotnet run --project src/PaymentTracker.AdminWeb   # https://localhost:45583
```

### 5. Build the MAUI app

```bash
# Android
dotnet build src/PaymentTracker.App -f net10.0-android -c Debug

# Windows
dotnet build src/PaymentTracker.App -f net10.0-windows10.0.19041.0 -c Debug
```

> iOS and Mac Catalyst build from the same code but need a Mac.
> Minimum versions: Android 7.0 (API 24), iOS 15, Mac Catalyst 17, Windows 10 1809.

Without a server URL, the app runs against a built-in simulated cloud, so you can try it fully offline.

### 6. (Optional) Deploy the Firebase web build

```bash
cp firebase/public/js/env.example.js firebase/public/js/env.js   # fill in, never commit
cd firebase
firebase deploy
```

## Configuration

All secrets are supplied at runtime and are never committed. The projects read a `.env` file from the
app folder or the repository root (see `.env.example`). Real environment variables and
`appsettings.json` values also work; for the server, a value in `appsettings.json` wins over `.env`.

| Variable | Used by | Purpose |
|---|---|---|
| `FIREBASE_API_KEY`, `FIREBASE_PROJECT_ID`, `FIREBASE_AUTH_DOMAIN`, … | App, Web | Firebase Authentication |
| `CLOUDINARY_CLOUD_NAME`, `CLOUDINARY_UPLOAD_PRESET`, `CLOUDINARY_FOLDER` | App, Web | Proof-photo uploads |
| `PLATFORM_ADMIN_EMAILS` | Admin | Allow-list of Platform Admin accounts |
| `SERVER_JWT_SIGNING_SECRET` | Server | JWT signing key (at least 32 random characters) |
| `SERVER_ADMIN_EMAIL`, `SERVER_ADMIN_PASSWORD` | Server | First admin account for the console |
| `GROQ_API_KEY` | Server | Ledger Assistant answers (optional) |
| `GEMINI_API_KEY` | Server | Ledger Assistant embeddings (optional) |

Other server settings (database path, token lifetimes, Assistant query limits and models) live in
`src/PaymentTracker.Server/appsettings.json` under `ServerOptions`, `AdminSeed` and `AssistantOptions`.

To use `dotnet user-secrets` instead of `.env` for the server:

```bash
dotnet user-secrets init --project src/PaymentTracker.Server
dotnet user-secrets set "ServerOptions:JwtSigningSecret" "<secret>" --project src/PaymentTracker.Server
dotnet user-secrets set "AssistantOptions:Groq:ApiKey"   "<key>"    --project src/PaymentTracker.Server
dotnet user-secrets set "AssistantOptions:Gemini:ApiKey" "<key>"    --project src/PaymentTracker.Server
```

## Roles and access

| Role | Scope | Can do |
|---|---|---|
| **Platform Admin** | Whole platform | All orgs, issue / revoke licenses and seats, global users, billing and metrics |
| **Org Co-Admin** | One organization | Admit officers and students, ID format, catalog, branding, org Change History |
| **Owner** | One room | Everything in the room, including settings, members, security and deletion |
| **Collector** | One room | Folders, payments, expenses, releases, roster, scan, export, void |
| **Auditor** | One room | Read-only, plus scan / verify |

Controls a role cannot use are hidden in the UI **and** checked again in the service layer and on
the server. Admin routes are split by tier (`/admin/platform/*` and `/admin/org/*`); cross-tier or
cross-org requests return HTTP **403**. Details: [`docs/ADMIN_CONSOLE.md`](docs/ADMIN_CONSOLE.md).

## Ledger Assistant (AI)

An **optional, online-only** chat assistant that answers questions about an org's ledger, such as
"How much did Props collect this semester?" or "Who still owes for the division shirt?"

- **Grounded** – money figures come from database queries; the model never calculates or invents
  amounts, and answers cite the records used.
- **Isolated** – every query is filtered on the server by org, room and role.
- **Server-side keys** – API keys never reach the client; the feature is off when offline.
- **Usage limits** – monthly query caps per plan (Free / Pro / Org), set in `AssistantOptions`.
- **Swappable providers** – behind `ILlmProvider` and `IEmbeddingProvider`.

## Security

- **Passwords and room keys:** PBKDF2-HMAC-SHA256 (65,536 iterations, 256-bit key, 16-byte salt,
  constant-time compare).
- **Receipts and slips:** HMAC-SHA256 signed; QR payload `receiptNo|signature`.
- **Change History:** append-only and hash-chained.
- **Admin access:** enforced on the server per tier and org; role claims are server-signed.
- **Media:** signed upload URLs; clients never hold storage secrets.

**Read [`SECURITY.md`](SECURITY.md) before pushing or deploying.** It lists the files that must stay
out of the repo, a `.gitignore` to use, and how to rotate a leaked key.

## Free vs Pro

| Capability | Free | Pro |
|---|---|---|
| Active cloud rooms | Up to 2 | Unlimited |
| Members per room | Owner + 2 | Unlimited |
| Excel export | 🔒 | ✅ |
| Custom receipt prefix and footer | 🔒 | ✅ |
| Ledger Assistant | Limited | Higher cap + cross-room |
| Themes | 3 palettes | All 7 + custom accent |
| Ads | Home banner | None |

Plans: **Room Pro Pass** (₱149 / semester), **Pro Monthly** (₱99 / month), **Remove Ads** (₱79
one-time), and **Campus / Org License** (set up on the server). Purchases use native store billing.
When a plan expires, no data is deleted; rooms over the limit become read-only.
See [`docs/MONETIZATION.md`](docs/MONETIZATION.md).

## Theming and accessibility

Seven WCAG-AA palettes (Ledger Navy, Campus Maroon, Ocean Teal, Forest Sage, Sunset Amber, Royal
Violet, Custom Accent), each with System / Light / Dark / AMOLED modes. Themes switch without a
restart. Success / warning / danger colors stay fixed, so verifier results always mean the same thing.
Layouts adapt from phone to desktop: a tab bar on phones, a side rail on wide screens.
See [`docs/THEMING.md`](docs/THEMING.md).

## Cloud API

REST + SignalR. Full contract: [`docs/API_CONTRACT.md`](docs/API_CONTRACT.md).

```
Auth      POST /auth/register · /auth/login · /auth/refresh · /auth/verify-email
          POST /auth/forgot-password · /auth/change-password
          PATCH /auth/profile · DELETE /auth/account
Orgs      GET/POST /orgs · PATCH /orgs/{id} · members · GET/PUT /orgs/{id}/policy · catalog
Rooms     GET/POST /rooms · PATCH/DELETE /rooms/{id} · POST /rooms/join · /rooms/{id}/rotate
Members   GET /rooms/{id}/members · PATCH/DELETE /rooms/{id}/members/{uid}
Sync      POST /rooms/{id}/sync/push · GET /rooms/{id}/sync/pull?since={cursor}
Realtime  SignalR /hubs/rooms → RoomChanged · MemberRevoked · RoomDeleted
Media     POST /media/upload-url
Billing   POST /billing/verify · GET /me/entitlements
Admin     /api/admin/*
```

## Testing

```bash
dotnet test PaymentTracker.sln -c Release
```

The suites cover the duplicate guard, line-item totals, bulk split receipts, net totals with
disbursements, HMAC signing (including legacy Android receipts), PBKDF2 test vectors, database
migrations with zero data loss, hash-chain tamper detection, the role / tier matrix, cross-org 403s,
sync conflicts, signed media, and the Ledger Assistant.

## Documentation

| Doc | Contents |
|---|---|
| [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) | Solution layout, write pipeline, sync and conflict rules, crypto compatibility |
| [`docs/API_CONTRACT.md`](docs/API_CONTRACT.md) | REST and SignalR endpoints |
| [`docs/ADMIN_CONSOLE.md`](docs/ADMIN_CONSOLE.md) | Platform Admin and Org Co-Admin consoles |
| [`docs/MONETIZATION.md`](docs/MONETIZATION.md) | Plans, feature gates, billing |
| [`docs/THEMING.md`](docs/THEMING.md) | Palettes, modes, contrast rules |
| [`SECURITY.md`](SECURITY.md) | Secrets checklist and vulnerability reporting |

## Roadmap

- [x] MAUI app, local SQLite, QR receipts, cash turnover, theming
- [x] ASP.NET Core server, SignalR sync, admin console, store-billing verification
- [x] Required accounts, multi-item and bulk receipts, money-out ledger, two-tier admin, web app,
      Change History, org configuration, Ledger Assistant
- [ ] Push notifications for approvals and turnover disputes
- [ ] PDF statement export

## License

No license has been chosen yet, so all rights are reserved by default. Add a `LICENSE` file
(for example MIT) if you want others to be able to use, copy or modify this project.

---

<div align="center">
Dates and times are in Philippine time · Built with .NET MAUI, Blazor and ASP.NET Core
</div>
