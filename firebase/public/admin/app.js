import { initializeApp } from "https://www.gstatic.com/firebasejs/11.0.2/firebase-app.js";
import {
  getAuth,
  onAuthStateChanged,
  signInWithEmailAndPassword,
  signOut as fbSignOut
} from "https://www.gstatic.com/firebasejs/11.0.2/firebase-auth.js";
import {
  getFirestore,
  collection,
  doc,
  getDoc,
  getDocs,
  setDoc,
  updateDoc,
  deleteDoc,
  writeBatch
} from "https://www.gstatic.com/firebasejs/11.0.2/firebase-firestore.js";

const firebaseConfig = {
  apiKey: "AIzaSyA7T5z5iCBrCYFuWmlO8BLMyPXVzKNcyEs",
  authDomain: "payment-tracker-qr.firebaseapp.com",
  projectId: "payment-tracker-qr",
  storageBucket: "payment-tracker-qr.firebasestorage.app",
  messagingSenderId: "192740316393",
  appId: "1:192740316393:web:c7a4dd3e4644b16126cc78"
};

const app = initializeApp(firebaseConfig);
const auth = getAuth(app);
const db = getFirestore(app);

const state = {
  activeTab: "overview",
  users: [],
  licenses: [],
  entitlements: []
};

function ticksToDate(ticks) {
  if (!ticks) return "—";
  const epochTicks = 621355968000000000;
  const ms = (Number(ticks) - epochTicks) / 10000;
  return new Date(ms).toLocaleString();
}

function nowDotNetTicks() {
  return Date.now() * 10000 + 621355968000000000;
}

const savedTheme = localStorage.getItem("pt_admin_theme");
if (savedTheme) document.documentElement.setAttribute("data-theme", savedTheme);

document.getElementById("theme-toggle-btn").addEventListener("click", () => {
  const html = document.documentElement;
  const next = html.getAttribute("data-theme") === "dark" ? "light" : "dark";
  html.setAttribute("data-theme", next);
  localStorage.setItem("pt_admin_theme", next);
});

document.getElementById("login-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const errEl = document.getElementById("login-error");
  errEl.classList.add("hidden");

  const email = document.getElementById("login-email").value.trim().toLowerCase();
  const password = document.getElementById("login-password").value;
  const bootstrap = document.getElementById("bootstrap-admin").checked;

  try {
    const cred = await signInWithEmailAndPassword(auth, email, password);
    if (bootstrap) {
      const metaRef = doc(db, "meta", "admin_bootstrapped");
      const metaSnap = await getDoc(metaRef);
      if (!metaSnap.exists()) {
        const batch = writeBatch(db);
        batch.set(metaRef, { ownerEmail: email, createdAt: nowDotNetTicks() });
        batch.set(doc(db, "admins", email), { uid: cred.user.uid, email, createdAt: nowDotNetTicks() });
        await batch.commit();
      }
    }

    const adminSnap = await getDoc(doc(db, "admins", email));
    if (!adminSnap.exists()) {
      await fbSignOut(auth);
      throw new Error("Signed in, but this email is not listed in /admins. Check 'First-time setup' if you are the project owner.");
    }
  } catch (err) {
    errEl.textContent = err.message || "Sign-in failed.";
    errEl.classList.remove("hidden");
  }
});

document.getElementById("logout-btn").addEventListener("click", () => fbSignOut(auth));

onAuthStateChanged(auth, async (user) => {
  if (!user || !user.email) {
    document.getElementById("app-shell").classList.add("hidden");
    document.getElementById("login-screen").classList.remove("hidden");
    return;
  }

  try {
    const adminSnap = await getDoc(doc(db, "admins", user.email.toLowerCase()));
    if (!adminSnap.exists()) {
      document.getElementById("app-shell").classList.add("hidden");
      document.getElementById("login-screen").classList.remove("hidden");
      return;
    }
    document.getElementById("admin-identity").textContent = user.email;
    document.getElementById("login-screen").classList.add("hidden");
    document.getElementById("app-shell").classList.remove("hidden");
    await loadActiveTab();
  } catch {
    document.getElementById("app-shell").classList.add("hidden");
    document.getElementById("login-screen").classList.remove("hidden");
  }
});

document.querySelectorAll(".nav-item").forEach((btn) => {
  btn.addEventListener("click", () => {
    document.querySelectorAll(".nav-item").forEach((b) => b.classList.remove("active"));
    btn.classList.add("active");
    state.activeTab = btn.getAttribute("data-tab");
    document.querySelectorAll(".tab-panel").forEach((p) => p.classList.add("hidden"));
    document.getElementById(`tab-${state.activeTab}`).classList.remove("hidden");
    loadActiveTab();
  });
});

async function loadActiveTab() {
  if (state.activeTab === "overview") await loadOverview();
  else if (state.activeTab === "users") await loadUsers();
  else if (state.activeTab === "licenses") await loadLicenses();
  else if (state.activeTab === "entitlements") await loadEntitlements();
}

async function fetchCollections() {
  const [usersSnap, licSnap, entSnap] = await Promise.all([
    getDocs(collection(db, "users")),
    getDocs(collection(db, "orgLicenses")),
    getDocs(collection(db, "entitlements"))
  ]);
  state.users = usersSnap.docs.map((d) => ({ id: d.id, ...d.data() }));
  state.licenses = licSnap.docs.map((d) => ({ id: d.id, ...d.data() }));
  state.entitlements = entSnap.docs.map((d) => ({ id: d.id, ...d.data() }));
}

async function loadOverview() {
  await fetchCollections();
  const activeLic = state.licenses.filter((l) => l.isActive).length;
  const verifiedUsers = state.users.filter((u) => u.emailVerified).length;
  const kpis = [
    ["Firebase Users", state.users.length],
    ["Verified Emails", verifiedUsers],
    ["Active Org Licenses", activeLic],
    ["Promo / Entitlements", state.entitlements.length],
    ["Media Storage", "Cloudinary"],
    ["Ledger Database", "Local SQLite"]
  ];
  document.getElementById("kpi-grid").innerHTML = kpis
    .map(([label, val]) => `<div class="kpi-card"><div class="kpi-label">${label}</div><div class="kpi-value">${val}</div></div>`)
    .join("");
}

document.getElementById("refresh-overview-btn").addEventListener("click", loadOverview);

async function loadUsers() {
  await fetchCollections();
  const q = document.getElementById("user-search-input").value.trim().toLowerCase();
  const filtered = state.users.filter((u) =>
    !q ||
    (u.fullName || "").toLowerCase().includes(q) ||
    (u.email || "").toLowerCase().includes(q)
  );
  document.getElementById("users-body").innerHTML = filtered
    .map((u) => `<tr>
      <td><strong>${escapeHtml(u.fullName || "User")}</strong></td>
      <td class="mono">${escapeHtml(u.email)}</td>
      <td>
        ${u.emailVerified ? '<span class="pill ok">VERIFIED</span>' : '<span class="pill warn">UNVERIFIED</span>'}
        ${u.isSuspended ? '<span class="pill bad">SUSPENDED</span>' : ""}
      </td>
      <td>
        <button class="btn btn-secondary btn-sm" onclick="grantUserPromo('${u.id}', '${escapeAttr(u.email)}')">Grant 30d Pro</button>
        <button class="btn btn-danger btn-sm" onclick="toggleSuspend('${u.id}', ${!!u.isSuspended})">${u.isSuspended ? "Restore" : "Suspend"}</button>
      </td>
    </tr>`)
    .join("") || `<tr><td colspan="4" class="muted">No Firebase users synced yet. Sign in from the MAUI app to register users here.</td></tr>`;
}

document.getElementById("user-search-btn").addEventListener("click", loadUsers);

window.grantUserPromo = async (uid, email) => {
  const ticks = nowDotNetTicks();
  const expTicks = ticks + 30 * 86400 * 10000000;
  await setDoc(doc(db, "entitlements", `PROMO-${uid}`), {
    userId: uid,
    userEmail: email,
    scope: `User:${uid}`,
    plan: "ProMonthly",
    source: "Promo",
    notes: "30-day Admin Promo",
    expiresAtTicks: expTicks,
    lastVerifiedAt: ticks
  });
  alert(`Granted 30-day Pro Monthly promo to ${email}.`);
};

window.toggleSuspend = async (uid, currentSuspended) => {
  await updateDoc(doc(db, "users", uid), {
    isSuspended: !currentSuspended,
    updatedAt: nowDotNetTicks()
  });
  await loadUsers();
};

async function loadLicenses() {
  await fetchCollections();
  document.getElementById("licenses-body").innerHTML = state.licenses
    .map((l) => `<tr>
      <td><strong>${escapeHtml(l.organizationName)}</strong></td>
      <td class="mono">@${escapeHtml(l.emailDomain)}</td>
      <td class="mono">${l.maxSeats || 250}</td>
      <td>${l.isActive ? '<span class="pill ok">ACTIVE</span>' : '<span class="pill bad">REVOKED</span>'}</td>
      <td>${escapeHtml(l.notes)}</td>
      <td>
        <button class="btn btn-secondary btn-sm" onclick="toggleLicense('${l.id}', ${!l.isActive})">${l.isActive ? "Disable" : "Enable"}</button>
        <button class="btn btn-danger btn-sm" onclick="deleteLicense('${l.id}')">Delete</button>
      </td>
    </tr>`)
    .join("") || `<tr><td colspan="6" class="muted">No org licenses provisioned yet.</td></tr>`;
}

document.getElementById("org-license-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const domain = document.getElementById("lic-domain").value.trim().replace(/^@/, "").toLowerCase();
  const days = Number(document.getElementById("lic-days").value || 0);
  const ticks = nowDotNetTicks();
  await setDoc(doc(db, "orgLicenses", domain.replace(/[^a-z0-9.-]/g, "_")), {
    organizationName: document.getElementById("lic-org").value.trim(),
    emailDomain: domain,
    contactEmail: document.getElementById("lic-contact").value.trim(),
    maxSeats: Number(document.getElementById("lic-seats").value || 250),
    isActive: true,
    expiresAtTicks: days > 0 ? ticks + days * 86400 * 10000000 : null,
    notes: document.getElementById("lic-notes").value.trim(),
    createdAt: ticks
  });
  document.getElementById("org-license-form").reset();
  await loadLicenses();
});

window.toggleLicense = async (id, nextActive) => {
  await updateDoc(doc(db, "orgLicenses", id), { isActive: nextActive });
  await loadLicenses();
};

window.deleteLicense = async (id) => {
  await deleteDoc(doc(db, "orgLicenses", id));
  await loadLicenses();
};

async function loadEntitlements() {
  await fetchCollections();
  document.getElementById("entitlements-body").innerHTML = state.entitlements
    .map((e) => `<tr>
      <td class="mono">${escapeHtml(e.userEmail || e.userId)}</td>
      <td class="mono">${escapeHtml(e.scope)}</td>
      <td><strong>${escapeHtml(e.plan)}</strong></td>
      <td>${escapeHtml(e.source)}</td>
      <td>${escapeHtml(e.notes || "")}</td>
      <td class="mono small">${ticksToDate(e.lastVerifiedAt)}</td>
    </tr>`)
    .join("") || `<tr><td colspan="6" class="muted">No promo grants recorded yet.</td></tr>`;
}

function escapeHtml(str) {
  return String(str ?? "").replace(/[&<>"']/g, (m) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;"
  }[m]));
}

function escapeAttr(str) {
  return escapeHtml(str).replace(/'/g, "\\'");
}
