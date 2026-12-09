let qrFactoryPromise = null;
let jsQrPromise = null;

async function getQrFactory() {
  if (!qrFactoryPromise) {
    qrFactoryPromise = import("https://cdn.jsdelivr.net/npm/qrcode-generator@1.4.4/+esm")
      .then((m) => m.default || m)
      .catch(() => import("https://esm.sh/qrcode-generator@1.4.4").then((m) => m.default || m))
      .catch(() => {
        qrFactoryPromise = null;
        return null;
      });
  }
  return qrFactoryPromise;
}

export async function getJsQrDecoder() {
  if (!jsQrPromise) {
    jsQrPromise = import("https://cdn.jsdelivr.net/npm/jsqr@1.4.0/+esm")
      .then((m) => m.default || m)
      .catch(() => null);
  }
  return jsQrPromise;
}

export function nowTicksPair() {
  const ticksBig = BigInt(Date.now()) * 10000n + 621355968000000000n;
  const num = Number(ticksBig);
  return { num, str: String(num) };
}

export function formatPhp(amount) {
  const n = Number(amount || 0);
  return "₱" + n.toLocaleString("en-PH", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

export function ticksToDateStr(ticks) {
  if (!ticks) return "—";
  const ms = (Number(ticks) - 621355968000000000) / 10000;
  return new Date(ms).toLocaleString();
}

export function ticksToLocalDateInput(ticks) {
  if (!ticks) return "";
  const ms = (Number(ticks) - 621355968000000000) / 10000;
  const d = new Date(ms);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

export function isSameLocalDay(ticks, date = new Date()) {
  if (!ticks) return false;
  const ms = (Number(ticks) - 621355968000000000) / 10000;
  const d = new Date(ms);
  return d.getFullYear() === date.getFullYear() &&
    d.getMonth() === date.getMonth() &&
    d.getDate() === date.getDate();
}

export function randomHex(byteCount) {
  const arr = new Uint8Array(byteCount);
  crypto.getRandomValues(arr);
  return Array.from(arr, (b) => b.toString(16).padStart(2, "0")).join("");
}

export function generateRoomKey() {
  return "KEY-" + randomHex(3).toUpperCase();
}

export function generateReceiptNo(prefix) {
  const clean = String(prefix || "RCP").replace(/[^a-zA-Z0-9]/g, "").toUpperCase();
  const safePrefix = clean.length >= 2 ? clean.slice(0, 6) : "RCP";
  const now = new Date();
  const ymd = `${now.getFullYear()}${String(now.getMonth() + 1).padStart(2, "0")}${String(now.getDate()).padStart(2, "0")}`;
  return `${safePrefix}-${ymd}-${randomHex(3).toUpperCase()}`;
}

export function generateBatchReceiptNo(prefix) {
  const clean = String(prefix || "RCP").replace(/[^a-zA-Z0-9]/g, "").toUpperCase();
  const safePrefix = clean.length >= 2 ? clean.slice(0, 6) : "RCP";
  const now = new Date();
  const ymd = `${now.getFullYear()}${String(now.getMonth() + 1).padStart(2, "0")}${String(now.getDate()).padStart(2, "0")}`;
  return `${safePrefix}-B-${ymd}-${randomHex(3).toUpperCase()}`;
}

export async function sha256Hex(text) {
  const bytes = new TextEncoder().encode(String(text ?? ""));
  const digest = await crypto.subtle.digest("SHA-256", bytes);
  return Array.from(new Uint8Array(digest), (b) => b.toString(16).padStart(2, "0")).join("");
}

export async function computeLineItemsHash(items) {
  if (!Array.isArray(items) || !items.length) return "";
  const canonical = items
    .map((it) => [
      (it.CategoryName || "").trim(),
      (it.ItemName || "").trim(),
      Number(it.Quantity || 1),
      Number(it.UnitPrice || 0).toFixed(2),
      Number(it.LineTotal || 0).toFixed(2)
    ].join(":"))
    .join(";");
  return sha256Hex(canonical);
}

export function generateTurnoverSlipNo() {
  return generateReceiptNo("TRN");
}

async function hmacSha256Bytes(secret, message) {
  const enc = new TextEncoder();
  const key = await crypto.subtle.importKey(
    "raw",
    enc.encode(secret),
    { name: "HMAC", hash: "SHA-256" },
    false,
    ["sign"]
  );
  const sig = await crypto.subtle.sign("HMAC", key, enc.encode(message));
  return new Uint8Array(sig);
}

function toBase64Url(bytes) {
  let bin = "";
  for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
  return btoa(bin).replace(/=+$/, "").replace(/\+/g, "-").replace(/\//g, "_");
}

function toUpperHex(bytes) {
  return Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("").toUpperCase();
}

function getCreatedAtCanonical(obj) {
  return obj._rawCreatedAt ? String(obj._rawCreatedAt) : String(obj.CreatedAt);
}

async function buildPaymentCanonicalBase(payment) {
  return [
    payment.ReceiptNo,
    payment.SectionId,
    (payment.FirstName || "").trim(),
    (payment.LastName || "").trim(),
    Number(payment.Amount).toFixed(2),
    (payment.PaymentMode || "").trim(),
    (payment.ReferenceNumber || "").trim(),
    getCreatedAtCanonical(payment)
  ].join("|");
}

export async function computePaymentSignature(secret, payment) {
  let canonical = await buildPaymentCanonicalBase(payment);
  if (Array.isArray(payment.Items) && payment.Items.length > 0) {
    canonical += "|" + (await computeLineItemsHash(payment.Items));
  }
  const bytes = await hmacSha256Bytes(secret, canonical);
  return toBase64Url(bytes);
}

export async function computeTurnoverSignature(secret, turnover) {
  const canonical = [
    turnover.SlipNo,
    turnover.RoomId,
    turnover.CollectorId || "",
    Number(turnover.CountedAmount).toFixed(2),
    Number(turnover.Variance).toFixed(2),
    getCreatedAtCanonical(turnover)
  ].join("|");
  const bytes = await hmacSha256Bytes(secret, canonical);
  return toBase64Url(bytes);
}

export async function verifyPaymentSignature(payment, scannedSig, candidateSecrets) {
  if (!scannedSig || !payment.Signature || scannedSig !== payment.Signature) return false;
  const createdStr = getCreatedAtCanonical(payment);
  const unixMs = String(Math.floor((Number(createdStr) - 621355968000000000) / 10000));

  for (const secret of candidateSecrets.filter(Boolean)) {
    const maui = await computePaymentSignature(secret, payment);
    if (maui === scannedSig) return true;

    const v1Sig = toBase64Url(await hmacSha256Bytes(secret, await buildPaymentCanonicalBase(payment)));
    if (v1Sig === scannedSig) return true;

    for (const ts of [createdStr, unixMs]) {
      const legacyCanonical = [
        payment.ReceiptNo,
        payment.SectionId,
        (payment.FirstName || "").trim(),
        (payment.LastName || "").trim(),
        Number(payment.Amount).toFixed(2),
        ts
      ].join("|");
      const legacyHex = toUpperHex(await hmacSha256Bytes(secret, legacyCanonical));
      if (legacyHex === scannedSig) return true;
    }
  }
  return false;
}

export async function verifyTurnoverSignature(turnover, scannedSig, candidateSecrets) {
  if (!scannedSig || !turnover.Signature || scannedSig !== turnover.Signature) return false;
  for (const secret of candidateSecrets.filter(Boolean)) {
    const expected = await computeTurnoverSignature(secret, turnover);
    if (expected === scannedSig) return true;
  }
  return false;
}

export function buildStudentIdentityKey(sectionId, studentNumber, firstName, lastName, purpose, targetFee) {
  const sn = (studentNumber || "").trim();
  const cleanFirst = (firstName || "").trim().toLowerCase().replace(/\s+/g, " ");
  const cleanLast = (lastName || "").trim().toLowerCase().replace(/\s+/g, " ");
  const cleanPurpose = (purpose || "").trim().toLowerCase().replace(/\s+/g, " ");
  const baseId = sn ? `SN|${sn}` : `NAME|${cleanFirst} ${cleanLast}`.trim();
  return Number(targetFee) > 0
    ? `${sectionId}|${baseId}`
    : `${sectionId}|${baseId}|${cleanPurpose}`;
}

export const DEFAULT_IDENTITY_POLICY = {
  Label: "Student No.",
  Prefix: "02000",
  BodyLength: 6,
  CharSet: "Digits",
  Regex: "",
  Required: false,
  Example: "02000123456"
};

export function validateIdentity(input, policy = DEFAULT_IDENTITY_POLICY) {
  const p = { ...DEFAULT_IDENTITY_POLICY, ...(policy || {}) };
  const raw = String(input || "").trim();
  const label = p.Label || "Student No.";
  if (!raw) {
    if (p.Required) {
      return { valid: false, normalized: null, error: `${label} is required.` };
    }
    return { valid: true, normalized: null, error: null };
  }

  if (p.Regex && p.Regex.trim()) {
    try {
      const rx = new RegExp(p.Regex.trim());
      if (!rx.test(raw)) {
        return { valid: false, normalized: null, error: `${label} does not match required format (${p.Example || p.Regex}).` };
      }
      return { valid: true, normalized: raw, error: null };
    } catch {
      // Fallback to rule fields if regex invalid
    }
  }

  const prefix = String(p.Prefix || "").trim();
  const bodyLen = Math.max(0, Number(p.BodyLength || 0));
  const charClass = p.CharSet === "Alnum" ? "[A-Za-z0-9]" : "\\d";

  if (prefix && bodyLen > 0) {
    const bodyRx = new RegExp(`^${charClass}{${bodyLen}}$`);
    if (bodyRx.test(raw)) {
      return { valid: true, normalized: `${prefix}${raw}`, error: null };
    }
    const escapedPrefix = prefix.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
    const fullRx = new RegExp(`^${escapedPrefix}${charClass}{${bodyLen}}$`);
    if (fullRx.test(raw)) {
      return { valid: true, normalized: raw, error: null };
    }
    return {
      valid: false,
      normalized: null,
      error: `${label} must be ${prefix} + ${bodyLen} ${p.CharSet === "Alnum" ? "letters/digits" : "digits"} (e.g. ${p.Example || prefix + "0".repeat(bodyLen)}).`
    };
  }

  if (bodyLen > 0) {
    const rx = new RegExp(`^${charClass}{${bodyLen}}$`);
    if (!rx.test(raw)) {
      return {
        valid: false,
        normalized: null,
        error: `${label} must be ${bodyLen} ${p.CharSet === "Alnum" ? "letters/digits" : "digits"}.`
      };
    }
  }

  return { valid: true, normalized: raw, error: null };
}

export function validateStudentNumber(input, policy = DEFAULT_IDENTITY_POLICY) {
  return validateIdentity(input, policy);
}

export async function pbkdf2HashPassword(password, saltBase64) {
  const enc = new TextEncoder();
  const saltBytes = saltBase64
    ? Uint8Array.from(atob(saltBase64), (c) => c.charCodeAt(0))
    : crypto.getRandomValues(new Uint8Array(16));
  const outSalt = saltBase64 || btoa(String.fromCharCode(...saltBytes));
  const baseKey = await crypto.subtle.importKey("raw", enc.encode(password), "PBKDF2", false, ["deriveBits"]);
  const bits = await crypto.subtle.deriveBits(
    { name: "PBKDF2", salt: saltBytes, iterations: 65536, hash: "SHA-256" },
    baseKey,
    256
  );
  const hashHex = Array.from(new Uint8Array(bits), (b) => b.toString(16).padStart(2, "0")).join("");
  return { saltBase64: outSalt, hashHex };
}

export async function renderQrToCanvas(canvas, text, sizePx = 220) {
  canvas.width = sizePx;
  canvas.height = sizePx;
  const ctx = canvas.getContext("2d");
  ctx.fillStyle = "#ffffff";
  ctx.fillRect(0, 0, sizePx, sizePx);

  const factory = await getQrFactory();
  if (!factory) {
    ctx.fillStyle = "#0f172a";
    ctx.font = "12px monospace";
    ctx.fillText("QR offline", 20, sizePx / 2);
    return;
  }
  const qr = factory(0, "M");
  qr.addData(text);
  qr.make();
  const count = qr.getModuleCount();
  const quiet = 2;
  const cell = sizePx / (count + quiet * 2);
  ctx.fillStyle = "#0f172a";
  for (let r = 0; r < count; r++) {
    for (let c = 0; c < count; c++) {
      if (qr.isDark(r, c)) {
        ctx.fillRect((c + quiet) * cell, (r + quiet) * cell, Math.ceil(cell), Math.ceil(cell));
      }
    }
  }
}

export async function downloadReceiptPng(payment, room, orgBranding = null) {
  const items = Array.isArray(payment.Items) ? payment.Items : [];
  const extraHeight = items.length > 0 ? Math.min(items.length, 6) * 28 + 36 : 0;
  const w = 720;
  const h = 1040 + extraHeight;
  const canvas = document.createElement("canvas");
  canvas.width = w;
  canvas.height = h;
  const ctx = canvas.getContext("2d");

  ctx.fillStyle = "#f8fafc";
  ctx.fillRect(0, 0, w, h);

  ctx.fillStyle = "#ffffff";
  ctx.strokeStyle = "#cbd5e1";
  ctx.lineWidth = 2;
  ctx.beginPath();
  ctx.roundRect(36, 36, w - 72, h - 72, 28);
  ctx.fill();
  ctx.stroke();

  const headerTitle = orgBranding?.Name || room?.Name || "Payment Receipt";
  const headerSub = orgBranding?.Subtitle || room?.OrganizationSubtitle || "Tamper-Evident QR Receipt";
  const accentHex = orgBranding?.PrimaryColorHex || "#047857";

  ctx.fillStyle = "#0f172a";
  ctx.font = "bold 28px 'Plus Jakarta Sans', sans-serif";
  ctx.fillText(headerTitle.slice(0, 28), 72, 102);

  ctx.fillStyle = "#475569";
  ctx.font = "18px 'Plus Jakarta Sans', sans-serif";
  ctx.fillText(headerSub.slice(0, 38), 72, 134);

  const statusText = payment.Status === 2 ? "VOIDED" : payment.Status === 1 ? "PARTIAL" : "PAID";
  ctx.fillStyle = payment.Status === 2 ? "#b91c1c" : payment.Status === 1 ? "#b45309" : accentHex;
  ctx.beginPath();
  ctx.roundRect(w - 200, 74, 128, 42, 21);
  ctx.fill();
  ctx.fillStyle = "#ffffff";
  ctx.font = "bold 17px 'Plus Jakarta Sans', sans-serif";
  ctx.textAlign = "center";
  ctx.fillText(statusText, w - 136, 101);
  ctx.textAlign = "left";

  ctx.fillStyle = "#0f172a";
  ctx.font = "bold 52px 'JetBrains Mono', monospace";
  ctx.fillText(formatPhp(payment.Amount), 72, 218);

  const rows = [
    ["Receipt No.", payment.ReceiptNo],
    ["Student", `${payment.FirstName} ${payment.LastName}`.trim()],
    ["Student No.", payment.StudentNumber || "—"],
    ["Folder", payment.SectionName || "—"],
    ["Purpose", payment.Purpose || "—"],
    ["Mode", payment.PaymentMode || "Cash"],
    ["Reference", payment.ReferenceNumber || (payment.RemoteProofUrl || payment.LocalProofPath ? "Proof Attached" : "N/A")],
    ["Issued", ticksToDateStr(payment.CreatedAt)]
  ];

  let y = 278;
  for (const [k, v] of rows) {
    ctx.fillStyle = "#475569";
    ctx.font = "18px 'Plus Jakarta Sans', sans-serif";
    ctx.textAlign = "left";
    ctx.fillText(k, 72, y);
    ctx.fillStyle = "#0f172a";
    ctx.font = "600 18px 'Plus Jakarta Sans', sans-serif";
    ctx.textAlign = "right";
    ctx.fillText(String(v).slice(0, 34), w - 72, y);
    y += 42;
  }
  if (items.length > 0) {
    ctx.fillStyle = "#475569";
    ctx.font = "bold 15px 'Plus Jakarta Sans', sans-serif";
    ctx.textAlign = "left";
    ctx.fillText("LINE ITEMS", 72, y + 6);
    y += 28;
    for (const it of items.slice(0, 6)) {
      ctx.fillStyle = "#0f172a";
      ctx.font = "16px 'Plus Jakarta Sans', sans-serif";
      ctx.textAlign = "left";
      ctx.fillText(`${it.CategoryName ? it.CategoryName + ": " : ""}${it.ItemName} x${it.Quantity || 1}`.slice(0, 38), 72, y);
      ctx.textAlign = "right";
      ctx.fillText(formatPhp(it.LineTotal), w - 72, y);
      y += 26;
    }
    y += 8;
  }
  ctx.textAlign = "left";

  ctx.setLineDash([8, 8]);
  ctx.strokeStyle = "#cbd5e1";
  ctx.beginPath();
  ctx.moveTo(72, y + 12);
  ctx.lineTo(w - 72, y + 12);
  ctx.stroke();
  ctx.setLineDash([]);

  const qrCanvas = document.createElement("canvas");
  await renderQrToCanvas(qrCanvas, `${payment.ReceiptNo}|${payment.Signature}`, 240);
  ctx.drawImage(qrCanvas, (w - 240) / 2, y + 40, 240, 240);

  ctx.fillStyle = "#475569";
  ctx.font = "16px 'Plus Jakarta Sans', sans-serif";
  ctx.textAlign = "center";
  ctx.fillText(`Recorded by ${payment.ActorName || "Owner"} (${payment.ActorRole === 1 ? "COLLECTOR" : "OWNER"})`, w / 2, y + 314);
  if (room?.ReceiptFooterNote) {
    ctx.fillText(room.ReceiptFooterNote.slice(0, 60), w / 2, y + 344);
  }
  ctx.textAlign = "left";

  const link = document.createElement("a");
  link.download = `${payment.ReceiptNo}.png`;
  link.href = canvas.toDataURL("image/png");
  link.click();
}
