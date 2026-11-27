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
  collection
} from "https://www.gstatic.com/firebasejs/11.0.2/firebase-firestore.js";
import { nowTicksPair } from "./crypto.js";

const firebaseConfig = {
  apiKey: "AIzaSyA7T5z5iCBrCYFuWmlO8BLMyPXVzKNcyEs",
  authDomain: "payment-tracker-qr.firebaseapp.com",
  projectId: "payment-tracker-qr",
  storageBucket: "payment-tracker-qr.firebasestorage.app",
  messagingSenderId: "192740316393",
  appId: "1:192740316393:web:c7a4dd3e4644b16126cc78"
};

export const CLOUDINARY_CLOUD_NAME = "mwl6kszh";
export const CLOUDINARY_UPLOAD_PRESET = "payment_proofs_unsigned";

const fbApp = initializeApp(firebaseConfig);
export const fbAuth = getAuth(fbApp);
const fbDb = getFirestore(fbApp);

const DB_NAME = "payment_tracker_web_v1";
const DB_VER = 1;
const STORES = ["rooms", "sections", "payments", "expenses", "roster", "turnovers", "audits", "secrets"];

let dbPromise = null;

function openDb() {
  if (!dbPromise) {
    dbPromise = new Promise((resolve, reject) => {
      const req = indexedDB.open(DB_NAME, DB_VER);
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

    const entSnap = await getDocs(collection(fbDb, "entitlements"));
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
