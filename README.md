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
- [Configuration](#configuration)
- [Roles & access](#roles--access)
- [Admin consoles](#admin-consoles)
- [Ledger Assistant (AI)](#ledger-assistant-ai)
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
  verification; after the first online sign-in the app records offline and auto-syncs on reconnect.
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
  console manages all orgs and a separate **Org Co-Admin** console manages one org.
- **Ledger Assistant (AI)** — optional, online-only natural-language Q&A over an org's ledger,
  subscription-gated (see below).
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
| Auth / media | Firebase Authentication (+ Microsoft/Entra), Cloudinary (server-signed uploads) |
| AI (optional) | Groq (generation) + Gemini (embeddings), server-side only |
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
The admin console is served by the Server project on its local URL. Create the first admin and all
secrets through configuration — see [Configuration](#configuration) and [`SECURITY.md`](SECURITY.md).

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

## Configuration

All secrets are supplied at runtime, never committed. Use `dotnet user-secrets` in development and
environment variables in production.

| Setting | Purpose |
|---|---|
| Firebase credentials | Authentication |
| Cloudinary credentials | Proof-image upload (server-signed) |
| `Groq:ApiKey` | Ledger Assistant generation (optional) |
| `Gemini:ApiKey` | Ledger Assistant embeddings (optional) |
| Admin bootstrap | First admin account for the console |

```powershell
dotnet user-secrets init   --project src/PaymentTracker.Server/PaymentTracker.Server.csproj
dotnet user-secrets set "Groq:ApiKey"   "<key>" --project src/PaymentTracker.Server/PaymentTracker.Server.csproj
dotnet user-secrets set "Gemini:ApiKey" "<key>" --project src/PaymentTracker.Server/PaymentTracker.Server.csproj
```

Do not place keys, passwords, or service-account files in the repository. See [`SECURITY.md`](SECURITY.md)
for the full list and the `.gitignore` to use.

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
users within its scope; deletes are confirmed and audited.

## Ledger Assistant (AI)

An **optional, online-only** assistant that answers natural-language questions over an org's ledger
("How much did Props collect this semester?", "Who still owes the division shirt?"). It opens from a
chat button in the bottom-right corner.

- **Grounded:** all money figures come from deterministic database queries — the model never computes
  or invents amounts; answers cite the real records used.
- **Isolated:** every query is filtered server-side by org, room, and role; one org can never see
  another's data.
- **Server-side only:** the model API key stays on the server; disabled when offline.
- **Subscription-gated:** the free tier is limited (query cap, current room only); Pro/Org plans
  raise the cap and add cross-room queries and scheduled insights.
- **Providers:** Groq (generation) + Gemini (embeddings), swappable behind `ILlmProvider` /
  `IEmbeddingProvider`.

## Security

- **Credentials:** PBKDF2-HMAC-SHA256 (65,536 iterations, 256-bit key, 16-byte salt, constant-time
  compare), Android-vector compatible.
- **Receipts/slips:** HMAC-SHA256 signed; QR payload `receiptNo|signature`; tamper/void detected on
  verify.
- **Change History:** append-only, hash-chained for tamper evidence.
- **Admin authz:** server-side per tier + `OrgId`; role claims server-signed, never from client input.
- **Media:** server-signed upload URLs; clients never hold storage secrets.

**Before pushing to GitHub, read [`SECURITY.md`](SECURITY.md)** — it lists the secrets to keep out of
the repo, a ready `.gitignore`, and how to scan and rotate.

## Monetization

| Capability | Free | Pro |
|---|---|---|
| Active cloud rooms | Up to 2 | Unlimited |
| Members per room | Owner + 2 | Unlimited |
| Excel export | 🔒 | ✅ |
| Custom receipt prefix & footer | 🔒 | ✅ |
| Ledger Assistant | Limited | Higher cap + cross-room |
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
hash-chain verify + tamper detection, role/tier matrix, cross-tier/cross-org 403, and room-create
sync. See `QA_Checklist.md` for the manual test checklist.

## Roadmap
- [x] MAUI app, local SQLite, QR receipts, cash turnover, theming
- [x] ASP.NET Core server, SignalR sync, admin console, store-billing verification
- [x] Mandatory accounts, multi-item + bulk receipts, cash-out ledger, two-tier admin, web app,
      Change History, org configuration, Ledger Assistant
- [ ] Push notifications for approvals and turnover disputes
- [ ] PDF statement exports

## License
No license file is included yet. Until a `LICENSE` is added, this project is **"all rights reserved"**
by default — add one (e.g. MIT) to let others use it.

---

<div align="center">
Dates and times are Philippine time · Built with .NET MAUI + Blazor
</div>
