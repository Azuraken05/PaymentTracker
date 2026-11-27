# Phase 2 Backend API & SignalR Contract

This document defines the REST and SignalR endpoints implemented by `HttpCloudApi` and `SignalRRoomRealtimeClient` in `PaymentTracker.Data`.
When `CloudOptions.BaseUrl` is empty, the app uses `SimulatedCloudApi` (persisted to `simulated_cloud.db`). When `CloudOptions.BaseUrl` is configured for Phase 2, `HttpCloudApi` and `SignalRRoomRealtimeClient` plug directly into these endpoints.

## Common Headers & Conventions
- **Base URL**: `https://api.paymenttracker.example/v1/`
- **Authorization**: `Authorization: Bearer <accessToken>`
- **Timestamps**: UTC ticks (`Int64`, `DateTime.UtcNow.Ticks`) or ISO-8601 where noted.
- **Money**: JSON decimal numbers (`decimal` on server and client, never `float`/`double`).
- **Standard Error Payload**:
```json
{
  "code": "ROOM_LOCKED",
  "message": "This room is currently locked by the Owner."
}
```
Common HTTP status codes: `400 Bad Request`, `401 Unauthorized` (triggers automatic `/auth/refresh`), `403 Forbidden`, `404 Not Found`, `409 Conflict` (duplicate payment lock), `429 Too Many Requests`.

---

## 1. Authentication

### `POST /auth/register`
Request:
```json
{ "fullName": "Maria Clara", "email": "maria@school.edu.ph", "password": "Password1!" }
```
Response (`200 OK`):
```json
{
  "success": true,
  "userId": "USR-...",
  "displayName": "Maria Clara",
  "email": "maria@school.edu.ph",
  "emailVerified": false,
  "accessToken": "jwt...",
  "refreshToken": "rt...",
  "errorMessage": null
}
```

### `POST /auth/login`
Request: `{ "email": "...", "password": "..." }`
Response (`200 OK` / `401`): `AuthResult` JSON.

### `POST /auth/refresh`
Request: `{ "refreshToken": "..." }`
Response (`200 OK` / `401`): `AuthResult` JSON with rotated tokens.

### `POST /auth/verify-email`
Request: `{ "email": "...", "code": "123456" }`
Response: `200 OK` or `400 Bad Request`.

### `POST /auth/forgot-password`
Request: `{ "email": "..." }`
Response: `202 Accepted`.

### `PATCH /auth/profile` (Authorized)
Request: `{ "fullName": "New Display Name" }`

### `POST /auth/change-password` (Authorized)
Request: `{ "currentPassword": "...", "newPassword": "..." }`

### `DELETE /auth/account` (Authorized)
Request: `{ "password": "..." }`
Response: `204 No Content`.

---

## 2. Rooms

### `GET /rooms` (Authorized)
Returns all active/joined rooms for the authenticated user along with their `RoomMember` record and the room's `signingSecret` (delivered only to `Active` members):
```json
[
  {
    "room": { "id": "...", "name": "CCS Council", "roomKey": "KEY-AB12CD", "isLocked": false, "requireApproval": true, "isArchived": false, "receiptPrefix": "CCS", "enabledPaymentModes": "Cash,GCash,Maya" },
    "membership": { "roomId": "...", "userId": "...", "role": 0, "status": 0 },
    "signingSecret": "64-hex-chars..."
  }
]
```

### `POST /rooms` (Authorized)
Creates a cloud room. Enforces Free tier limit (`2` active rooms unless user has `ProMonthly` / `OrgLicense`).
Request: `{ "room": { ... }, "signingSecret": "..." }`
Response (`201 Created`): `{ "success": true, "room": { ... }, "membership": { ... }, "signingSecret": "..." }`.

### `PATCH /rooms/{id}` (Owner only)
Updates room profile, branding, enabled payment modes, lock state, or archive state.

### `DELETE /rooms/{id}` (Owner only, password re-auth)
Request: `{ "password": "..." }`
Broadcasts `RoomDeleted` on SignalR `/hubs/rooms`.

### `POST /rooms/join` (Authorized)
Request: `{ "roomKey": "KEY-AB12CD", "password": "...", "deviceInfo": "Pixel 8" }`
Server verifies PBKDF2-HMAC-SHA256 hash (`65536` iterations), room lock, key expiry, ban status, and Free-tier member cap (`3` members unless room/user is Pro).
Returns `CloudRoomJoinResult` (`signingSecret` is `null` if `status == PendingApproval`).

### `POST /rooms/{id}/rotate` (Owner only)
Request: `{ "newKey": "KEY-...", "newPasswordHash": "...", "newSalt": "...", "newSigningSecret": "...", "keyExpiresAt": null }`

---

## 3. Members

### `GET /rooms/{id}/members` (Authorized member)
Returns `RoomMember[]`.

### `PATCH /rooms/{id}/members/{uid}` (Owner only)
Request: `{ "role": 1, "status": 0 }` (`Role`: `0=Owner, 1=Collector, 2=Auditor`; `Status`: `0=Active, 1=PendingApproval, 2=Banned`).
If `status == Banned`, server broadcasts `MemberRevoked` via SignalR.

### `DELETE /rooms/{id}/members/{uid}` (Owner only)
Removes member and broadcasts `MemberRevoked`.

---

## 4. Sync

### `POST /rooms/{id}/sync/push` (Authorized active member)
Request:
```json
{
  "items": [
    { "id": "...", "roomId": "...", "entityType": "Payment", "entityId": "...", "operation": 0, "payloadJson": "{...}" }
  ]
}
```
Server validates role permissions, enforces duplicate payment lock (`409 Conflict` or `rejectedOutboxIds`), enforces append-only `AuditLog`, and preserves `Voided` precedence.
Response:
```json
{ "acceptedCount": 5, "conflictCount": 0, "newCursor": "639000000000000000", "rejectedOutboxIds": [] }
```

### `GET /rooms/{id}/sync/pull?since={cursor}` (Authorized active member)
Response:
```json
{
  "cursor": "639000000000000000",
  "rooms": [],
  "members": [],
  "sections": [],
  "payments": [],
  "expenses": [],
  "rosterStudents": [],
  "turnovers": [],
  "auditLogs": [],
  "revokedRoomIds": []
}
```

---

## 5. Realtime (SignalR Hub)
- **Hub endpoint**: `/hubs/rooms` (Bearer JWT via `AccessTokenProvider`).
- **Client → Server**: `SubscribeRoom(string roomId)`
- **Server → Client**:
  - `RoomChanged(string roomId)` — client triggers incremental pull.
  - `MemberRevoked(string roomId)` — client wipes room secret & local cached room data immediately.
  - `RoomDeleted(string roomId)` — client wipes room secret & local cached room data immediately.

---

## 6. Media Uploads

### `POST /media/upload-url` (Authorized)
Request: `{ "roomId": "...", "fileName": "PROOF_123.jpg", "contentType": "image/jpeg" }`
Response: `{ "uploadUrl": "https://signed-put-url...", "publicUrl": "https://cdn.../PROOF_123.jpg", "headersJson": null }`
The client never holds Cloudinary, S3, or storage API secrets.

---

## 7. Billing & Entitlements

### `POST /billing/verify` (Authorized)
Request: `{ "productId": "room_pro_semester | pro_monthly | remove_ads", "platform": "Android | iOS | WinUI", "purchaseToken": "...", "roomId": "..." }`
Server verifies token with Google Play Developer API / App Store Server API / Microsoft Store, persists entitlement, and returns `{ "success": true, "entitlement": { ... } }`.

### `GET /me/entitlements` (Authorized)
Returns `Entitlement[]` (including any externally provisioned `OrgLicense` records).
