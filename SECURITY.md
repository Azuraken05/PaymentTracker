# Security Policy

QR Payment Tracker handles student money records, signed receipts, and user accounts. Treat the
repository as if it were public even while it is private: never commit a secret, and assume anything
pushed to GitHub can be read, forked, or cached forever.

---

## Supported versions
| Version | Supported |
|---|---|
| Phase 2 (current main) | ✅ |
| Phase 1 only | ⚠️ security fixes only |
| Pre-release branches | ❌ |

## Reporting a vulnerability
Do **not** open a public issue for a security bug. Report privately:
- GitHub → **Security → Report a vulnerability** (Private Vulnerability Reporting), or
- email the maintainer listed in the repo profile.

Include steps to reproduce, affected version/commit, and impact. Expect an acknowledgement within a
few days. Please give us reasonable time to fix before any public disclosure.

---

## Before you push to GitHub — secrets checklist

Run through this **every time** before the first push and before making the repo public.

### 1. Never commit these (this project)
- Firebase **Admin SDK service-account JSON** (e.g. `*-firebase-adminsdk-*.json`) — this is a full
  server credential. Never in the repo.
- `google-services.json` (Android) and `GoogleService-Info.plist` (iOS) — client config; keep out of
  a public repo even though they hold only client keys.
- **Cloudinary API secret** and any media-signing key (server side).
- Development seed credentials (`SERVER_ADMIN_EMAIL` / `SERVER_ADMIN_PASSWORD` in `.env`) — change
  them before any deployment and never ship them in source files.
- Room **signing secrets** / HMAC keys — these live in device SecureStorage at runtime and must
  never appear in source, fixtures, or logs.
- Store-billing keys (Google Play / App Store / Microsoft Store), any JWT signing key, SMTP
  credentials, and database connection strings with passwords.
- `appsettings.Production.json` / `appsettings.*.local.json` holding any of the above, and any
  `.env` file.

### 2. Keep them out with `.gitignore`
Confirm the repo's `.gitignore` contains at least:
```gitignore
# secrets & local config
*.env
.env*
appsettings.*.local.json
appsettings.Production.json
secrets.json
**/firebase-adminsdk*.json
**/serviceAccount*.json
google-services.json
GoogleService-Info.plist

# build output
bin/
obj/
*.user

# local databases & proofs
*.db
*.db-shm
*.db-wal
payment_proofs/
expense_proofs/
```

### 3. Use secret managers, not source
- Local dev: `.env` (gitignored) or `dotnet user-secrets` for the Server project. CI/CD: GitHub
  **Actions secrets** / environment secrets.
- Load config from environment variables in production; keep only non-secret defaults in committed
  `appsettings.json`.
- Firebase Admin SDK: load the service account from an env-var path or secret, never a committed file.

### 4. Scan before and after pushing
- Enable GitHub **Secret Scanning** + **Push Protection** (Settings → Code security). Push Protection
  blocks a commit that contains a known secret pattern.
- Run a local scan first, e.g. `gitleaks detect --source .` or `git secrets --scan`.
- If a secret was **ever committed**, it is compromised: **rotate the key at the provider** (Firebase,
  Cloudinary, billing, admin password) and then purge history with `git filter-repo` or BFG. Removing
  the file in a new commit is **not** enough — the old blob stays in history.

### 5. Check what is about to go public
```powershell
git status
git ls-files | Select-String -Pattern "secret|adminsdk|google-services|\.env|appsettings\.Production"
```
If any match, stop and remove it from the index (`git rm --cached <file>`) before committing.

---

## Repository hardening (GitHub settings)
- **Branch protection** on `main`: require pull-request review, require status checks (CI/tests) to
  pass, and disallow force-push.
- Enable **Dependabot** alerts + security updates, and **CodeQL** code scanning.
- Protect release tags; require signed commits if feasible.
- Least-privilege collaborators; remove access when people leave.

## Application security model (summary)
- **Passwords / room keys:** PBKDF2-HMAC-SHA256 (65,536 iterations, 256-bit, 16-byte salt,
  constant-time compare).
- **Receipts & turnover slips:** HMAC-SHA256 signed; QR verification detects tamper/void.
- **Change History:** append-only, hash-chained for tamper evidence.
- **Admin access:** two tiers (Platform Admin, Org Co-Admin) enforced **server-side** per role claim
  and `OrgId`; unauthorized or cross-org requests return HTTP 403. Role claims are server-signed and
  never derived from client input.
- **Media:** uploaded via server-signed URLs or configured unsigned preset; clients never hold storage secrets.
- **Transport:** HTTPS only.
- **Destructive actions:** delete user/room, void, and disabling a protection require confirmation
  and are audited.

## Dependencies
Keep `.NET`, MAUI, and NuGet/npm packages patched. Review Dependabot PRs promptly. Do not pin to
versions with known CVEs.
