<div align="center">
  
# QR Payment Tracker
  
**Student payment tracking · tamper-proof QR receipts · treasury reconciliation**

A cross-platform treasury system for schools and student organizations: record money in and money
out, issue HMAC-signed QR receipts that anyone can verify later, manage an org from a web admin
console, and close the day with cash that always balances.

[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![C#](https://img.shields.io/badge/C%23-13-239120)](https://learn.microsoft.com/dotnet/csharp/)
[![.NET MAUI](https://img.shields.io/badge/.NET%20MAUI-Android%20·%20iOS%20·%20Windows%20·%20macOS-512BD4)](https://dotnet.microsoft.com/apps/maui)
[![Blazor](https://img.shields.io/badge/Blazor-Web%20app%20%26%20Admin-512BD4)](https://dotnet.microsoft.com/apps/aspnet/web-apps/blazor)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-SignalR-512BD4)](https://learn.microsoft.com/aspnet/core/)
[![SQLite](https://img.shields.io/badge/SQLite-offline%20first-003B57)](https://www.sqlite.org/)
[![Platforms](https://img.shields.io/badge/platforms-Android%20·%20iOS%20·%20Windows%20·%20macOS%20·%20Web-34D399)]()

</div>

---

## Table of contents
- [Overview](#overview)
- [Features](#features)
- [Tech stack](#tech-stack)
- [Project layout](#project-layout)
- [Getting started](#getting-started)
- [Roles & access](#roles--access)
- [Admin consoles](#admin-consoles)
- [Security](#security)
- [Monetization](#monetization)
- [Theming & accessibility](#theming--accessibility)
- [Cloud API](#cloud-api)
- [Testing](#testing)
- [Roadmap](#roadmap)
- [License](#license)

---

## Overview

QR Payment Tracker is built for the people who collect money for a division or org. A treasurer
records a payment, the app issues a **tamper-evident QR receipt**, and anyone can scan that receipt
later to confirm it is authentic, voided, or forged. Multiple collectors stay in sync, cash out
(refunds and fund releases) is tracked alongside cash in, and a **cash turnover** flow makes sure the
physical cash that changes hands always reconciles.

It runs on **mobile, desktop, and the web** from one shared codebase, works **offline after sign-in**,
and gives each school/organization its own **web admin console**.

- **Currency:** Philippine Peso (`₱#,##0.00`, `en-PH`), stored as `decimal`.
- **Offline-first:** every ledger table lives in on-device SQLite; cloud sync is additive.
- **Tamper-evident:** receipts and turnover slips are HMAC-SHA256 signed and verifiable on-device.
- **Account required:** sign-in is mandatory; the app then works offline and syncs when back online.

## Features

- **Secure accounts, offline-first** — mandatory email/password or Microsoft sign-in with email
  verification; after the first online sign-in the app records offline and auto-syncs on reconnect
  (connectivity change, resume, and every 60 s in foreground).
- **Multi-item receipts** — one receipt can hold many line items across categories (e.g. Props
  pom-poms + sticker **and** a Division Shirt), priced from an org-defined catalog.
- **Bulk / split receipts** — pay for several players in one entry and issue a **separate, uniquely
  signed QR receipt per player** — each verifies on its own.
- **Tamper-evident QR receipts & verifier** — HMAC-SHA256 signed QR (backward compatible with the
  original Android/Java app), live camera & gallery decoding, paper-ticket PNG export & share, and a
  verifier that returns Authentic / Voided / Tampered.
- **Money in AND money out** — payments (cash in) plus **disbursements/releases** (refunds, fund
  releases, remittances, reimbursements, advances) and categorized expenses; `Net = Gross − Expenses
  − Disbursements`.
- **Duplicate payment guard** — per-item guard blocks accidental double payments, shows the existing
  receipt, and logs every override with a reason.
- **Cash turnover & reconciliation** — denomination counter (`₱1,000` → `₱1`), per-collector
  cash-on-hand, owner confirm/dispute, and signed QR turnover slips.
- **Roster & export** — per-student paid/partial/unpaid roster, merged-subfolder totals, and Excel
  (`.xlsx`) export (Pro).
- **Change History** — append-only, **hash-chained** log of every Create/Update/Delete with
  field-level diffs, filters, per-entity history, and an integrity "Verify log" action.
- **Org configuration (Co-Admin)** — each school/org sets its own **identity format** (student-number
  label/prefix/length/pattern), **category & item catalog**, and **branding**.
- **Web app + two-tier admin console** — the full app runs in the browser; a **Platform Admin**
  (operator) console manages all orgs and a separate **Org Co-Admin** console manages one org.
- **Monetization & theming** — freemium feature gates, store billing, a Home-only AdMob banner, and
  7 WCAG-AA palettes with System/Light/Dark/AMOLED modes.

## Tech stack

| Layer | Technology |
|---|---|
| Mobile/desktop | .NET 10, C# 13, **.NET MAUI** (XAML + MVVM, CommunityToolkit.Mvvm) |
| Web app & admin | **Blazor** (interactive), shared `Core` + components |
| Local data | **SQLite** (`sqlite-net-pcl`), `PRAGMA user_version` migrations, sync outbox |
| QR | `ZXing.Net.Maui` (scan + generate), `ZXing.Net` + SkiaSharp (decode from image) |
| Backend | **ASP.NET Core** (.NET 10) REST API + **SignalR** hub |
| Auth / media | **Firebase Authentication** (+ Microsoft/Entra), **Cloudinary** (server-signed uploads) |
| Export | MiniExcel (`.xlsx`) |
| Tests | xUnit (Core + `WebApplicationFactory` integration) |

## Project layout
```
PaymentTracker.sln
├─ src/PaymentTracker.Core/        # platform-free domain, rules, crypto, themes, export
├─ src/PaymentTracker.Data/        # SQLite repos, migrations, SyncEngine, cloud APIs
├─ src/PaymentTracker.App/         # .NET MAUI app: Android, Windows, iOS/Mac Catalyst
├─ src/PaymentTracker.Web/         # Blazor web app (same app in a browser)
├─ src/PaymentTracker.AdminWeb/    # Blazor admin console (Platform Admin + Org Co-Admin)
├─ src/PaymentTracker.Shared.UI/   # Razor components shared by Web + AdminWeb
├─ src/PaymentTracker.Server/      # ASP.NET Core REST API + SignalR hub
├─ tests/PaymentTracker.Core.Tests/
├─ tests/PaymentTracker.Server.Tests/
├─ firebase/                       # Firestore rules + hosting
└─ docs/                           # API_CONTRACT · ARCHITECTURE · MONETIZATION · THEMING · ADMIN_CONSOLE
```

## Getting started

**Prerequisites:** .NET 10 SDK and the MAUI workloads (`dotnet workload install maui`).

### 1. Run the tests
```powershell
dotnet test PaymentTracker.sln -c Release
```

### 2. Run the server + admin console
```powershell
dotnet run --project src/PaymentTracker.Server/PaymentTracker.Server.csproj
```
- **Admin console:** `http://localhost:5180/`. The dev seed admin is for local use only — **change
  it before any deployment** (see [`SECURITY.md`](SECURITY.md)).
- **MAUI Windows client:** Sign In → **Cloud Server** → `http://localhost:5180`.
- **Android emulator:** use `http://10.0.2.2:5180`.

### 3. Run the web app
```powershell
dotnet run --project src/PaymentTracker.Web/PaymentTracker.Web.csproj
```

### 4. Build the MAUI app
```powershell
dotnet build src/PaymentTracker.App/PaymentTracker.App.csproj -f net10.0-windows10.0.19041.0 -c Debug
dotnet build src/PaymentTracker.App/PaymentTracker.App.csproj -f net10.0-android -c Debug
```
> iOS and Mac Catalyst compile from the same codebase but require a Mac to build.

## Roles & access

| Role | Scope | Capabilities |
|---|---|---|
| **Platform Admin** | Whole platform (operator) | All orgs, issue/revoke licenses + seats, global user directory, platform billing/metrics |
| **Org Co-Admin** | One organization | Admit officers/students, identity format, catalog, branding, org users, org Change History |
| **Owner** | One room | Everything in the room incl. settings, members, security, deletion |
| **Collector** | One room | Folders, payments, expenses, releases, roster, scan, export, void |
| **Auditor** | One room | Read-only + scan/verify |

Controls a role cannot use are hidden and disabled in the UI **and** re-checked in the service layer
(and again on the server).

## Admin consoles

Two tiers, two distinct UIs, both gated on the server (not just by hiding nav):
- **Platform Admin** (`/admin/platform/*`, claim `platformadmin` — a fixed server-side allow-list):
  cross-org operator console.
- **Org Co-Admin** (`/admin/org/*`, claim `coadmin` + `orgId`): the school/org that bought a license,
  scoped to its own org only.

Unauthorized or cross-org/cross-tier requests return HTTP **403**. Each console can edit and delete
users within its scope; deletes are confirmed and audited. See
[`AdminConsole_CoAdmin_Access_Prompt.md`](AdminConsole_CoAdmin_Access_Prompt.md).

## Security

- **Credentials:** PBKDF2-HMAC-SHA256 (65,536 iterations, 256-bit key, 16-byte salt, constant-time
  compare), Android-vector compatible.
- **Receipts/slips:** HMAC-SHA256 signed; QR payload `receiptNo|signature`; tamper/void detected on
  verify.
- **Change History:** append-only, hash-chained for tamper evidence.
- **Admin authz:** server-side per tier + `OrgId`; role claims server-signed, never from client input.
- **Media:** server-signed upload URLs; clients never hold storage secrets.

**Before pushing to GitHub, read [`SECURITY.md`](SECURITY.md)** — it lists the secrets to keep out of
the repo (Firebase service-account JSON, `google-services.json`/plist, Cloudinary secret, seed admin
password, signing/billing keys), a ready `.gitignore`, and how to scan and rotate.

## Monetization

| Capability | Free | Pro |
|---|---|---|
| Active cloud rooms | Up to 2 | Unlimited |
| Members per room | Owner + 2 | Unlimited |
| Excel export | 🔒 | ✅ |
| Custom receipt prefix & footer | 🔒 | ✅ |
| Themes | 3 palettes | All 7 + custom accent |
| Ads | Home banner | None |

- **Room Pro Pass** (`room_pro_semester`) — ₱149 / semester · **Pro Monthly** (`pro_monthly`) — ₱99 /
  month · **Remove Ads** (`remove_ads`) — ₱79 one-time · **Campus / Org License** — provisioned
  server-side ("Licensed by {Org}"). Digital upgrades use native store billing; no in-app GCash/Maya
  for digital unlocks. Expired entitlements never delete data — over-limit rooms become read-only.

## Theming & accessibility

Seven WCAG-AA palettes — Ledger Navy (default), Campus Maroon, Ocean Teal, Forest Sage, Sunset Amber,
Royal Violet, Custom Accent — each with System/Light/Dark and AMOLED Black. Themes swap at runtime
with no restart. All text, inputs, placeholders, and dropdown options stay readable in every theme;
success/warning/danger colors stay fixed so verifier verdicts never change meaning. Every screen is
responsive from phone to desktop to web.

## Cloud API

REST + SignalR, defined in [`docs/API_CONTRACT.md`](docs/API_CONTRACT.md).
```
Auth     POST /auth/register · /auth/login · /auth/refresh · /auth/verify-email
         /auth/forgot-password · /auth/change-password · PATCH /auth/profile · DELETE /auth/account
Orgs     GET/POST /orgs · PATCH /orgs/{id} · members · GET/PUT /orgs/{id}/policy · catalog
Rooms    GET/POST /rooms · PATCH/DELETE /rooms/{id} · POST /rooms/join · /rooms/{id}/rotate
Members  GET /rooms/{id}/members · PATCH/DELETE /rooms/{id}/members/{uid}
Sync     POST /rooms/{id}/sync/push · GET /rooms/{id}/sync/pull?since={cursor}
Realtime SignalR hub /hubs/rooms → RoomChanged · MemberRevoked · RoomDeleted
Media    POST /media/upload-url      Billing  POST /billing/verify · GET /me/entitlements
```

## Testing
```powershell
dotnet test PaymentTracker.sln -c Release
```
Covers: per-item duplicate guard, line-item totals, bulk split = N signed receipts, net with
disbursements, HMAC + Android compatibility, PBKDF2 vectors, migration upgrade (zero loss),
hash-chain verify + tamper detection, role/tier matrix, cross-tier/cross-org 403, room-create sync,
and theme contrast (including dropdown option colors). See [`QA_Checklist.md`](QA_Checklist.md) for
the manual test checklist and [`Requirements_Specification.md`](Requirements_Specification.md) for
the full spec.

## Roadmap
- [x] Phase 1 — MAUI app, local SQLite, QR receipts, cash turnover, theming
- [x] Phase 2 — ASP.NET Core server, SignalR sync, admin console, store-billing verification
- [x] Mandatory accounts, multi-item + bulk receipts, cash-out ledger, two-tier admin, web app,
      Change History, org configuration
- [ ] Push notifications for approvals and turnover disputes
- [ ] PDF statement exports

## License
No license file is included yet. Until a `LICENSE` is added, this project is **"all rights reserved"**
by default — add one (e.g. MIT) to let others use it.

---

<div align="center">
Dates and times are Philippine time · Built with .NET MAUI + Blazor
</div>
