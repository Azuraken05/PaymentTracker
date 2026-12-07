# Co-Admin Console & Organization Governance (`PaymentTracker.AdminWeb`)

## Roles Hierarchy
1. **Co-Admin (`OrgRole.CoAdmin`)**: Organization/school administrator that purchased the license.
   - Admits (`Pending` -> `OfficerApproved`), promotes, or bans organization members within seat limits.
   - Defines `IdentityFormatPolicy` (custom field label, prefix, length, Digits/Alnum, optional regex, required flag).
   - Manages the organization **Category & Item Catalog** (`Categories` + `CatalogItems` with default unit prices) pushed to rooms.
   - Configures org branding (name, subtitle, allowed domains, primary hex, logo URL) and inspects org-wide financials and hash-chained CRUD logs.
2. **Owner (`RoomRole.Owner`)**: Full control inside assigned rooms, including closing reconciliation periods and approving cash releases when `RequireApprovalForRelease` is enabled.
3. **Collector (`RoomRole.Collector`)**: Records multi-item/bulk payments, expenses, cash releases/refunds, QR scans, exports, and voids.
4. **Auditor (`RoomRole.Auditor`)**: Read-only access + QR verification + CRUD Tracker inspection.

## Microsoft / Entra Domain Authentication Note (§8.4)
- When an organization's `.edu` or corporate domain is hosted on Microsoft/Entra, officers sign in via the Microsoft provider which sets `emailVerified = true` immediately (no separate verification email is sent).
- Organization license domain matching and Co-Admin admit-list approval still gate organization rooms cleanly.

## Phase-2 Stubs (Requires Remote Multi-Tenant Server When Online Org Sync Moves Off Local/Firebase)
- `HttpCloudApi` / `FirebaseCloudinaryCloudApi` default interface implementations for `/orgs/{id}/*` endpoints return local defaults when offline or when Phase-2 ASP.NET Core `/orgs` endpoints are not yet deployed; `SimulatedCloudApi` persists all Org, Member, Policy, and Catalog state locally in SQLite so the entire Admin Console works end-to-end today.
- Remote email receipt delivery and scheduled email nudges (Phase 2 SMTP/SendGrid server jobs).
