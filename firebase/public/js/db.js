import { initializeApp } from "https://www.gstatic.com/firebasejs/11.0.2/firebase-app.js";
import {
  getAuth,
  createUserWithEmailAndPassword,
  signInWithEmailAndPassword,
  sendEmailVerification,
  sendPasswordResetEmail,
  updateProfile,
  signOut as fbSignOut,
  reload,
  onAuthStateChanged
} from "https://www.gstatic.com/firebasejs/11.0.2/firebase-auth.js";
import {
  getFirestore,
  doc,
  setDoc,
  getDoc,
  getDocs,
  collection,
  query,
  where
} from "https://www.gstatic.com/firebasejs/11.0.2/firebase-firestore.js";
import { nowTicksPair, sha256Hex, DEFAULT_IDENTITY_POLICY } from "./crypto.js?v=7";
import { FIREBASE_CONFIG, CLOUDINARY_CLOUD_NAME, CLOUDINARY_UPLOAD_PRESET } from "./env.js?v=8";

export { CLOUDINARY_CLOUD_NAME, CLOUDINARY_UPLOAD_PRESET };

const fbApp = initializeApp(FIREBASE_CONFIG);
export const fbAuth = getAuth(fbApp);
const fbDb = getFirestore(fbApp);

const DB_NAME = "payment_tracker_web_v1";
const DB_VER = 3;
const STORES = [
  "rooms", "sections", "payments", "expenses", "disbursements", "paymentBatches",
  "roster", "turnovers", "audits", "changeLogs", "orgSettings", "syncOutbox", "secrets"
];

let dbPromise = null;

function openDbAtVersion(version) {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open(DB_NAME, version);
    req.onupgradeneeded = () => {
      const db = req.result;
      for (const s of STORES) {
        if (!db.objectStoreNames.contains(s)) {
          db.createObjectStore(s, { keyPath: "Id" });
        }
      }
    };
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}

function openDb() {
  if (!dbPromise) {
    dbPromise = (async () => {
      let db = await openDbAtVersion(DB_VER);
      const missingStore = STORES.some((s) => !db.objectStoreNames.contains(s));
      if (missingStore) {
        const nextVer = db.version + 1;
        db.close();
        db = await openDbAtVersion(nextVer);
      }
      return db;
    })().catch((err) => {
      dbPromise = null;
      throw err;
    });
  }
  return dbPromise;
}

export async function idbGetAll(storeName) {
  const db = await openDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(storeName, "readonly");
    const req = tx.objectStore(storeName).getAll();
    req.onsuccess = () => resolve(req.result || []);
    req.onerror = () => reject(req.error);
  });
}

export async function idbGet(storeName, id) {
  const db = await openDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(storeName, "readonly");
    const req = tx.objectStore(storeName).get(id);
    req.onsuccess = () => resolve(req.result || null);
    req.onerror = () => reject(req.error);
  });
}

export async function idbPut(storeName, item) {
  const db = await openDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(storeName, "readwrite");
    tx.objectStore(storeName).put(item);
    tx.oncomplete = () => resolve(item);
    tx.onerror = () => reject(tx.error);
  });
}

export async function idbDelete(storeName, id) {
  const db = await openDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(storeName, "readwrite");
    tx.objectStore(storeName).delete(id);
    tx.oncomplete = () => resolve();
    tx.onerror = () => reject(tx.error);
  });
}

export async function idbPutMany(storeName, items) {
  if (!items || !items.length) return;
  const db = await openDb();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(storeName, "readwrite");
    const os = tx.objectStore(storeName);
    for (const item of items) os.put(item);
    tx.oncomplete = () => resolve();
    tx.onerror = () => reject(tx.error);
  });
}

export async function getSecret(roomId) {
  const rec = await idbGet("secrets", `room_secret_${roomId}`);
  return rec ? rec.Value : null;
}

export async function setSecret(roomId, secret) {
  return idbPut("secrets", { Id: `room_secret_${roomId}`, Value: secret });
}

export function onFirebaseAuthChange(cb) {
  return onAuthStateChanged(fbAuth, cb);
}

function formatFirebaseAuthError(err) {
  const code = err?.code || "";
  if (code === "auth/invalid-credential" || code === "auth/user-not-found" || code === "auth/wrong-password") {
    return new Error("Incorrect email or password, or no account exists for this email.");
  }
  if (code === "auth/email-already-in-use") {
    return new Error("An account with this email already exists. Switch to Sign In.");
  }
  if (code === "auth/invalid-email") {
    return new Error("Enter a valid email address.");
  }
  if (code === "auth/weak-password") {
    return new Error("Password is too weak. Use at least 8 characters.");
  }
  if (code === "auth/user-disabled") {
    return new Error("This account has been disabled.");
  }
  if (code === "auth/too-many-requests") {
    return new Error("Too many attempts. Wait a moment and try again.");
  }
  return err instanceof Error ? err : new Error("Authentication request failed.");
}

export async function firebaseRegister(fullName, email, password) {
  if (fbAuth.currentUser) {
    await fbSignOut(fbAuth).catch(() => {});
  }
  try {
    const cleanEmail = email.trim().toLowerCase();
    const cred = await createUserWithEmailAndPassword(fbAuth, cleanEmail, password);
    if (fullName.trim()) {
      await updateProfile(cred.user, { displayName: fullName.trim() });
    }
    await sendEmailVerification(cred.user).catch(() => {});
    await trySyncProfileToFirestore(cred.user, fullName.trim());
    return cred.user;
  } catch (err) {
    throw formatFirebaseAuthError(err);
  }
}

export async function firebaseLogin(email, password) {
  if (fbAuth.currentUser) {
    await fbSignOut(fbAuth).catch(() => {});
  }
  try {
    const cleanEmail = email.trim().toLowerCase();
    const cred = await signInWithEmailAndPassword(fbAuth, cleanEmail, password);
    await reload(cred.user).catch(() => {});
    try {
      const snap = await getDoc(doc(fbDb, "users", cred.user.uid));
      if (snap.exists() && snap.data().isSuspended === true) {
        await fbSignOut(fbAuth);
        throw new Error("Account suspended by administrator.");
      }
    } catch (err) {
      if (err.message && err.message.includes("suspended")) throw err;
    }
    await trySyncProfileToFirestore(cred.user, cred.user.displayName || cleanEmail.split("@")[0]);
    return cred.user;
  } catch (err) {
    throw formatFirebaseAuthError(err);
  }
}

export async function firebaseRefreshVerified() {
  if (!fbAuth.currentUser) return false;
  await reload(fbAuth.currentUser);
  if (fbAuth.currentUser.emailVerified) {
    await trySyncProfileToFirestore(fbAuth.currentUser, fbAuth.currentUser.displayName || "Officer");
  }
  return fbAuth.currentUser.emailVerified;
}

export async function firebaseResendVerification() {
  if (!fbAuth.currentUser) return false;
  try {
    await sendEmailVerification(fbAuth.currentUser);
    return true;
  } catch (err) {
    throw formatFirebaseAuthError(err);
  }
}

export async function firebaseForgotPassword(email) {
  try {
    await sendPasswordResetEmail(fbAuth, email.trim().toLowerCase());
  } catch (err) {
    throw formatFirebaseAuthError(err);
  }
}

export async function firebaseSignOut() {
  await fbSignOut(fbAuth);
}

async function trySyncProfileToFirestore(user, fullName) {
  try {
    await setDoc(doc(fbDb, "users", user.uid), {
      fullName: fullName || user.displayName || "Officer",
      email: (user.email || "").toLowerCase(),
      emailVerified: !!user.emailVerified,
      updatedAt: nowTicksPair().num
    }, { merge: true });
  } catch {
    // Firestore is optional if database hasn't been enabled yet
  }
}

export async function fetchEntitlementSummary(user) {
  if (!user || !user.email) return { label: "Free Cloud", isPro: false };
  try {
    const email = user.email.toLowerCase();
    const domain = email.includes("@") ? email.split("@")[1] : "";
    const now = nowTicksPair().num;

    const entSnap = await getDocs(
      query(collection(fbDb, "entitlements"), where("userId", "==", user.uid))
    );
    for (const d of entSnap.docs) {
      const data = d.data();
      if ((data.userId === user.uid || (data.userEmail || "").toLowerCase() === email) &&
          (!data.expiresAtTicks || Number(data.expiresAtTicks) > now)) {
        return { label: `Pro (${data.source || "Promo"})`, isPro: true };
      }
    }

    if (domain) {
      const licSnap = await getDocs(collection(fbDb, "orgLicenses"));
      for (const d of licSnap.docs) {
        const data = d.data();
        const licDom = String(data.emailDomain || "").replace(/^@/, "").toLowerCase();
        if (data.isActive && licDom === domain && (!data.expiresAtTicks || Number(data.expiresAtTicks) > now)) {
          return { label: `Licensed by ${data.organizationName}`, isPro: true };
        }
      }
    }
  } catch {
    // Ignore when Firestore is not initialized
  }
  return { label: "Free Account", isPro: false };
}

export async function compressImageFile(file) {
  const bitmap = await createImageBitmap(file);
  const maxDim = 1600;
  const scale = Math.min(1, maxDim / Math.max(bitmap.width, bitmap.height));
  const w = Math.max(1, Math.round(bitmap.width * scale));
  const h = Math.max(1, Math.round(bitmap.height * scale));
  const canvas = document.createElement("canvas");
  canvas.width = w;
  canvas.height = h;
  const ctx = canvas.getContext("2d");
  ctx.drawImage(bitmap, 0, 0, w, h);
  bitmap.close();

  const blob = await new Promise((res) => canvas.toBlob(res, "image/jpeg", 0.82));
  const dataUrl = canvas.toDataURL("image/jpeg", 0.82);
  return { blob, dataUrl };
}

export async function uploadProofToCloudinary(blob, roomId) {
  if (!navigator.onLine) return null;
  const safeRoom = String(roomId || "local").replace(/[^a-zA-Z0-9_-]/g, "");
  const form = new FormData();
  form.append("upload_preset", CLOUDINARY_UPLOAD_PRESET);
  form.append("folder", `payment_tracker/proofs/${safeRoom}`);
  form.append("file", blob, `proof_${Date.now()}.jpg`);

  const resp = await fetch(`https://api.cloudinary.com/v1_1/${CLOUDINARY_CLOUD_NAME}/image/upload`, {
    method: "POST",
    body: form
  });
  if (!resp.ok) return null;
  const json = await resp.json();
  return json.secure_url || json.url || null;
}

export const DEFAULT_ORG_CONFIG = {
  Id: "active_org",
  OrgId: "default_org",
  Name: "QR Payment Tracker",
  Subtitle: "Student Treasury & Ledger",
  LogoUrl: "/logo.png?v=2",
  PrimaryColorHex: "#047857",
  LicenseStatus: "Active",
  Seats: 250,
  EmailDomains: "",
  IdentityPolicy: { ...DEFAULT_IDENTITY_POLICY },
  Categories: [
    {
      Id: "cat_props",
      Name: "Props",
      SortOrder: 1,
      IsActive: true,
      Items: [
        { Id: "itm_pompoms", Name: "Pom-poms", DefaultUnitPrice: 120, IsActive: true },
        { Id: "itm_sticker", Name: "Sticker", DefaultUnitPrice: 25, IsActive: true },
        { Id: "itm_banner", Name: "Banner", DefaultUnitPrice: 250, IsActive: true }
      ]
    },
    {
      Id: "cat_shirt",
      Name: "Division Shirt",
      SortOrder: 2,
      IsActive: true,
      Items: [
        { Id: "itm_shirt_s", Name: "Division Shirt (S)", DefaultUnitPrice: 350, IsActive: true },
        { Id: "itm_shirt_m", Name: "Division Shirt (M)", DefaultUnitPrice: 350, IsActive: true },
        { Id: "itm_shirt_l", Name: "Division Shirt (L)", DefaultUnitPrice: 350, IsActive: true },
        { Id: "itm_shirt_xl", Name: "Division Shirt (XL)", DefaultUnitPrice: 380, IsActive: true }
      ]
    },
    {
      Id: "cat_mem",
      Name: "Membership",
      SortOrder: 3,
      IsActive: true,
      Items: [
        { Id: "itm_mem_fee", Name: "Org Membership Fee", DefaultUnitPrice: 150, IsActive: true },
        { Id: "itm_id_lace", Name: "ID Lace", DefaultUnitPrice: 80, IsActive: true }
      ]
    }
  ]
};

export async function loadOrgConfig(userEmail = "") {
  let cached = await idbGet("orgSettings", "active_org").catch(() => null);
  if (navigator.onLine && fbAuth.currentUser) {
    try {
      const snap = await getDoc(doc(fbDb, "orgs", "default_org"));
      if (snap.exists()) {
        const d = snap.data();
        const merged = {
          ...DEFAULT_ORG_CONFIG,
          ...d,
          Id: "active_org",
          OrgId: "default_org",
          IdentityPolicy: { ...DEFAULT_ORG_CONFIG.IdentityPolicy, ...(d.IdentityPolicy || {}) },
          Categories: Array.isArray(d.Categories) && d.Categories.length ? d.Categories : DEFAULT_ORG_CONFIG.Categories
        };
        await idbPut("orgSettings", merged);
        return merged;
      }
      const dom = userEmail.includes("@") ? userEmail.split("@")[1].toLowerCase() : "";
      if (dom) {
        const allOrgs = await getDocs(collection(fbDb, "orgs"));
        for (const docSnap of allOrgs.docs) {
          const d = docSnap.data();
          const domains = String(d.EmailDomains || "").toLowerCase().split(",").map((x) => x.trim()).filter(Boolean);
          if (domains.includes(dom)) {
            const merged = {
              ...DEFAULT_ORG_CONFIG,
              ...d,
              Id: "active_org",
              OrgId: docSnap.id,
              IdentityPolicy: { ...DEFAULT_ORG_CONFIG.IdentityPolicy, ...(d.IdentityPolicy || {}) },
              Categories: Array.isArray(d.Categories) && d.Categories.length ? d.Categories : DEFAULT_ORG_CONFIG.Categories
            };
            await idbPut("orgSettings", merged);
            return merged;
          }
        }
      }
    } catch {
      // Offline or Firestore unavailable; fall back cleanly
    }
  }
  return cached ? {
    ...DEFAULT_ORG_CONFIG,
    ...cached,
    IdentityPolicy: { ...DEFAULT_ORG_CONFIG.IdentityPolicy, ...(cached.IdentityPolicy || {}) },
    Categories: Array.isArray(cached.Categories) && cached.Categories.length ? cached.Categories : DEFAULT_ORG_CONFIG.Categories
  } : { ...DEFAULT_ORG_CONFIG };
}

export async function appendChangeLog({
  entityType,
  entityId,
  operation,
  beforeObj = null,
  afterObj = null,
  changedFields = [],
  actorName = "Officer",
  actorRole = "Owner",
  roomId = ""
}) {
  const existing = await idbGetAll("changeLogs");
  existing.sort((a, b) => Number(a.Seq || 0) - Number(b.Seq || 0) || Number(a.CreatedAt || 0) - Number(b.CreatedAt || 0));
  const last = existing[existing.length - 1];
  const prevHash = last?.RowHash || "GENESIS";
  const seq = Number(last?.Seq || 0) + 1;
  const ticks = nowTicksPair();
  const id = `CHG-${Date.now()}-${Math.random().toString(16).slice(2, 8).toUpperCase()}`;
  const beforeJson = beforeObj ? JSON.stringify(beforeObj) : "";
  const afterJson = afterObj ? JSON.stringify(afterObj) : "";
  const fieldsCsv = Array.isArray(changedFields) ? changedFields.join(",") : String(changedFields || "");
  const payload = [id, seq, entityType, entityId, operation, beforeJson, afterJson, fieldsCsv, actorName, actorRole, ticks.str, prevHash].join("|");
  const rowHash = await sha256Hex(payload);

  const row = {
    Id: id,
    Seq: seq,
    RoomId: roomId,
    EntityType: entityType,
    EntityId: String(entityId || ""),
    Operation: operation,
    BeforeJson: beforeJson,
    AfterJson: afterJson,
    ChangedFields: fieldsCsv,
    ActorName: actorName,
    ActorRole: String(actorRole || "Owner"),
    ActorUserId: fbAuth.currentUser?.uid || "",
    DeviceInfo: navigator.userAgent.slice(0, 80),
    CreatedAt: ticks.num,
    _rawCreatedAt: ticks.str,
    PrevHash: prevHash,
    RowHash: rowHash
  };

  await idbPut("changeLogs", row);
  if (navigator.onLine && fbAuth.currentUser) {
    try {
      await setDoc(doc(fbDb, "changeLogs", id), row);
    } catch {
      await idbPut("syncOutbox", { Id: id, Store: "changeLogs", Payload: row, CreatedAt: ticks.num });
    }
  } else {
    await idbPut("syncOutbox", { Id: id, Store: "changeLogs", Payload: row, CreatedAt: ticks.num });
  }
  return row;
}

export async function verifyChangeLogChain(logs) {
  const ordered = [...(logs || [])].sort((a, b) => Number(a.Seq || 0) - Number(b.Seq || 0) || Number(a.CreatedAt || 0) - Number(b.CreatedAt || 0));
  let expectedPrev = "GENESIS";
  const brokenIds = [];
  for (const row of ordered) {
    if ((row.PrevHash || "") !== expectedPrev) {
      brokenIds.push(row.Id);
    } else {
      const ts = row._rawCreatedAt ? String(row._rawCreatedAt) : String(row.CreatedAt);
      const payload = [row.Id, row.Seq, row.EntityType, row.EntityId, row.Operation, row.BeforeJson || "", row.AfterJson || "", row.ChangedFields || "", row.ActorName || "", row.ActorRole || "", ts, row.PrevHash || ""].join("|");
      const expectedHash = await sha256Hex(payload);
      if (expectedHash !== row.RowHash) {
        brokenIds.push(row.Id);
      }
    }
    expectedPrev = row.RowHash;
  }
  return { valid: brokenIds.length === 0, total: ordered.length, verified: ordered.length - brokenIds.length, brokenIds };
}

const WORKSPACE_STORE_MAP = {
  Room: "rooms",
  Section: "sections",
  Payment: "payments",
  Expense: "expenses",
  Disbursement: "disbursements",
  RosterStudent: "roster",
  CashTurnover: "turnovers",
  AuditLog: "audits"
};

export async function pushWorkspaceItem(entityType, item, secret = null) {
  if (!item || !item.Id || !WORKSPACE_STORE_MAP[entityType]) return false;
  const docId = `${entityType}_${item.Id}`;
  const payload = {
    roomId: String(item.RoomId || item.Id),
    entityType,
    entityId: String(item.Id),
    updatedAt: Number(item.UpdatedAt || item.CreatedAt || Date.now()),
    payloadJson: JSON.stringify(item),
    ...(secret ? { signingSecret: String(secret) } : {})
  };
  const uid = fbAuth.currentUser?.uid;
  if (navigator.onLine && uid) {
    try {
      await setDoc(doc(fbDb, "userWorkspaces", uid, "items", docId), payload);
      return true;
    } catch {
      // Queue in outbox below
    }
  }
  await idbPut("syncOutbox", {
    Id: `ws_${docId}`,
    Store: "workspace",
    DocId: docId,
    Payload: payload,
    CreatedAt: Number(item.UpdatedAt || item.CreatedAt || Date.now())
  });
  return false;
}

export async function pullAllWorkspaceItems() {
  if (!navigator.onLine || !fbAuth.currentUser) return { pulled: 0, updated: 0, remoteKeys: new Set() };
  const uid = fbAuth.currentUser.uid;
  const snap = await getDocs(collection(fbDb, "userWorkspaces", uid, "items"));
  let pulled = 0;
  let updated = 0;
  const remoteKeys = new Set();

  for (const d of snap.docs) {
    pulled++;
    remoteKeys.add(d.id);
    const data = d.data() || {};
    const entityType = data.entityType;
    const store = WORKSPACE_STORE_MAP[entityType];
    if (!store || !data.payloadJson) continue;
    let remote;
    try {
      remote = JSON.parse(data.payloadJson);
    } catch {
      continue;
    }
    if (!remote || !remote.Id) continue;

    const local = await idbGet(store, remote.Id);
    const remoteTs = Number(remote.UpdatedAt || remote.CreatedAt || 0);
    const localTs = Number(local?.UpdatedAt || local?.CreatedAt || 0);
    let shouldApply = !local;
    if (!shouldApply) {
      if (entityType === "Room") {
        shouldApply = (Boolean(remote.IsDeleted) && !local.IsDeleted) || remoteTs >= localTs;
      } else if (entityType === "Payment" || entityType === "Expense" || entityType === "Disbursement") {
        const remoteVoid = Number(remote.Status) === 1;
        const localVoid = Number(local.Status) === 1;
        shouldApply = (remoteVoid && !localVoid) || (!localVoid && remoteTs >= localTs);
      } else {
        shouldApply = remoteTs >= localTs;
      }
    }

    if (shouldApply) {
      await idbPut(store, remote);
      updated++;
    }
    if (entityType === "Room" && data.signingSecret) {
      const existingSecret = await getSecret(remote.Id);
      if (!existingSecret) {
        await setSecret(remote.Id, data.signingSecret);
      }
    }
  }

  return { pulled, updated, remoteKeys };
}

export async function syncWorkspaceAll() {
  if (!navigator.onLine || !fbAuth.currentUser) {
    return { pulled: 0, updated: 0, pushed: 0 };
  }
  await flushSyncOutbox();
  const { pulled, updated, remoteKeys } = await pullAllWorkspaceItems();
  let pushed = 0;

  const hasRemoteRoom = [...remoteKeys].some((k) => k.startsWith("Room_"));
  let localSectionsCache = null;
  let localPaymentsCache = null;
  let localExpensesCache = null;
  let localDisbursementsCache = null;

  for (const [entityType, store] of Object.entries(WORKSPACE_STORE_MAP)) {
    const localRows = await idbGetAll(store).catch(() => []);
    for (const row of localRows) {
      if (!row || !row.Id) continue;
      const key = `${entityType}_${row.Id}`;
      if (!remoteKeys.has(key)) {
        if (row.IsDeleted) continue;
        if (entityType === "Room" && hasRemoteRoom && String(row.Name || "").trim().toLowerCase() === "personal ledger") {
          localSectionsCache ??= await idbGetAll("sections").catch(() => []);
          localPaymentsCache ??= await idbGetAll("payments").catch(() => []);
          localExpensesCache ??= await idbGetAll("expenses").catch(() => []);
          localDisbursementsCache ??= await idbGetAll("disbursements").catch(() => []);
          const hasData =
            localSectionsCache.some((s) => s.RoomId === row.Id && !s.IsDeleted) ||
            localPaymentsCache.some((p) => p.RoomId === row.Id && !p.IsDeleted) ||
            localExpensesCache.some((e) => e.RoomId === row.Id && !e.IsDeleted) ||
            localDisbursementsCache.some((d) => d.RoomId === row.Id && !d.IsDeleted);
          if (!hasData) {
            row.IsDeleted = true;
            row.UpdatedAt = Date.now() * 10000 + 621355968000000000;
            await idbPut("rooms", row);
            continue;
          }
        }
        const secret = entityType === "Room" ? await getSecret(row.Id) : null;
        if (await pushWorkspaceItem(entityType, row, secret)) {
          pushed++;
        }
      }
    }
  }

  return { pulled, updated, pushed };
}

export async function flushSyncOutbox() {
  const items = await idbGetAll("syncOutbox").catch(() => []);
  if (!navigator.onLine || !fbAuth.currentUser || !items.length) return items.length;
  let remaining = items.length;
  for (const item of items) {
    try {
      if (item.Store === "changeLogs") {
        await setDoc(doc(fbDb, "changeLogs", item.Id), item.Payload);
      } else if (item.Store === "workspace" && item.DocId) {
        await setDoc(doc(fbDb, "userWorkspaces", fbAuth.currentUser.uid, "items", item.DocId), item.Payload);
      }
      await idbDelete("syncOutbox", item.Id);
      remaining--;
    } catch {
      // Keep queued if still failing
    }
  }
  return remaining;
}
