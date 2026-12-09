import { initializeApp } from "https://www.gstatic.com/firebasejs/11.0.2/firebase-app.js";
import {
  getAuth,
  onAuthStateChanged,
  signInWithEmailAndPassword,
  sendPasswordResetEmail,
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
  query,
  where
} from "https://www.gstatic.com/firebasejs/11.0.2/firebase-firestore.js";
import { DEFAULT_IDENTITY_POLICY, sha256Hex, validateIdentity } from "/js/crypto.js?v=6";
import { DEFAULT_ORG_CONFIG, verifyChangeLogChain } from "/js/db.js?v=6";
import { exportChangeLogsCsv } from "/js/export.js?v=6";
import { FIREBASE_CONFIG } from "/js/env.js?v=8";

const app = initializeApp(FIREBASE_CONFIG);
const auth = getAuth(app);
const db = getFirestore(app);

const state = {
  isPlatformAdmin: false,
  isCoAdmin: false,
  coAdminOrgId: null,
  actingOrgId: null,
  tier: "platform", // "platform" | "org"
  activeTab: "plat-orgs",
  orgs: [],
  users: [],
  licenses: [],
  entitlements: [],
  members: [],
  changeLogs: [],
  orgConfig: structuredClone(DEFAULT_ORG_CONFIG)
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

function activeOrgId() {
  return state.actingOrgId || state.coAdminOrgId || "default_org";
}

function showAdmModal(html) {
  document.getElementById("adm-modal-body").innerHTML = html;
  document.getElementById("adm-modal-root").classList.remove("hidden");
}

function closeAdmModal() {
  document.getElementById("adm-modal-root").classList.add("hidden");
  document.getElementById("adm-modal-body").innerHTML = "";
}

document.getElementById("adm-modal-root").addEventListener("click", (e) => {
  if (e.target.id === "adm-modal-root") closeAdmModal();
});

const savedTheme = localStorage.getItem("pt_admin_theme");
if (savedTheme) document.documentElement.setAttribute("data-theme", savedTheme);

document.getElementById("theme-toggle-btn").addEventListener("click", () => {
  const html = document.documentElement;
  const next = html.getAttribute("data-theme") === "dark" ? "light" : "dark";
  html.setAttribute("data-theme", next);
  localStorage.setItem("pt_admin_theme", next);
});

async function resolveUserTiers(user) {
  const email = (user.email || "").toLowerCase();
  let isPlatform = false;
  let coAdminOrgId = null;

  try {
    const admSnap = await getDoc(doc(db, "admins", email));
    isPlatform = admSnap.exists();
  } catch {
    isPlatform = false;
  }

  try {
    const memQ = query(
      collection(db, "orgMembers"),
      where("userEmail", "==", email),
      where("role", "==", "CoAdmin")
    );
    const snap = await getDocs(memQ);
    const active = snap.docs.find((d) => d.data().isDeleted !== true && !d.data().isSuspended && d.data().orgId);
    if (active) coAdminOrgId = active.data().orgId;
  } catch {
    coAdminOrgId = null;
  }

  state.isPlatformAdmin = isPlatform;
  state.coAdminOrgId = coAdminOrgId;
  state.isCoAdmin = !!coAdminOrgId;
}

function applyTierChrome() {
  const user = auth.currentUser;
  const sidebar = document.getElementById("admin-sidebar");
  const navPlat = document.getElementById("nav-platform");
  const navOrg = document.getElementById("nav-org");
  const btnToPlat = document.getElementById("btn-switch-platform");
  const btnToOrg = document.getElementById("btn-switch-org");
  const banner = document.getElementById("tier-banner");

  if (state.tier === "platform") {
    sidebar.className = "sidebar platform-rail";
    navPlat.classList.remove("hidden");
    navOrg.classList.add("hidden");
    document.getElementById("sidebar-title").textContent = "Platform Operator";
    document.getElementById("admin-identity").textContent = user?.email || "Platform Admin";
    banner.className = "tier-banner platform";
    document.getElementById("tier-banner-left").textContent = "Tier A · Platform Operator Scope (All Organizations & Global Users)";
    document.getElementById("tier-banner-right").textContent = user?.email || "";
    btnToPlat.classList.add("hidden");
    btnToOrg.classList.toggle("hidden", !state.isCoAdmin);
  } else {
    sidebar.className = "sidebar org-rail";
    navPlat.classList.add("hidden");
    navOrg.classList.remove("hidden");
    const orgName = state.orgConfig?.Name || activeOrgId();
    const actorLabel = user?.displayName ? `${user.displayName} (${user.email})` : (user?.email || "Co-Admin");
    document.getElementById("sidebar-title").textContent = orgName;
    document.getElementById("admin-identity").textContent = actorLabel;
    banner.className = "tier-banner org";
    document.getElementById("tier-banner-left").innerHTML = `Tier B · Org Co-Admin Scope: <strong>${escapeHtml(orgName)}</strong>`;
    document.getElementById("tier-banner-right").textContent = `Co-Admin: ${actorLabel}`;
    btnToPlat.classList.toggle("hidden", !state.isPlatformAdmin);
    btnToOrg.classList.add("hidden");
  }

  document.querySelectorAll(".nav-item").forEach((b) => {
    b.classList.toggle("active", b.getAttribute("data-tab") === state.activeTab);
  });
  document.querySelectorAll(".tab-panel").forEach((p) => p.classList.add("hidden"));
  document.getElementById(`tab-${state.activeTab}`)?.classList.remove("hidden");
}

function selectTier(tier, targetOrgId = null) {
  if (tier === "platform" && !state.isPlatformAdmin) {
    alert("403 Forbidden: Org Co-Admins cannot access Platform Operator routes.");
    return;
  }
  if (tier === "org" && !state.isCoAdmin && !(state.isPlatformAdmin && targetOrgId)) {
    alert("403 Forbidden: No organization Co-Admin scope assigned.");
    return;
  }
  state.tier = tier;
  if (tier === "platform") {
    state.actingOrgId = null;
    state.activeTab = "plat-orgs";
  } else {
    state.actingOrgId = targetOrgId || state.coAdminOrgId;
    state.activeTab = "org-overview";
  }
  applyTierChrome();
  loadActiveTab();
}

async function enterAdminShell(user) {
  await resolveUserTiers(user);
  if (!state.isPlatformAdmin && !state.isCoAdmin) {
    document.getElementById("login-screen").classList.add("hidden");
    document.getElementById("app-shell").classList.add("hidden");
    document.getElementById("forbidden-msg").textContent =
      `Account ${user.email} is signed in, but is neither a Platform Admin nor an Organization Co-Admin (403 Forbidden).`;
    document.getElementById("forbidden-screen").classList.remove("hidden");
    return;
  }

  document.getElementById("forbidden-screen").classList.add("hidden");
  document.getElementById("login-error").classList.add("hidden");
  document.getElementById("login-screen").classList.add("hidden");
  document.getElementById("app-shell").classList.remove("hidden");

  if (state.isPlatformAdmin) {
    selectTier("platform");
  } else {
    selectTier("org", state.coAdminOrgId);
  }
}

document.getElementById("login-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const errEl = document.getElementById("login-error");
  errEl.classList.add("hidden");

  const rawEmail = document.getElementById("login-email").value.trim().toLowerCase();
  const email = rawEmail === "admin" ? "admin@paymenttracker.app" : rawEmail;
  const password = document.getElementById("login-password").value;

  try {
    const cred = await signInWithEmailAndPassword(auth, email, password);
    await enterAdminShell(cred.user);
  } catch (err) {
    errEl.textContent = err.message || "Sign-in failed.";
    errEl.classList.remove("hidden");
  }
});

document.getElementById("logout-btn").addEventListener("click", () => fbSignOut(auth));
document.getElementById("forbidden-signout").addEventListener("click", () => fbSignOut(auth));
document.getElementById("btn-switch-platform").addEventListener("click", () => selectTier("platform"));
document.getElementById("btn-switch-org").addEventListener("click", () => selectTier("org", state.coAdminOrgId));

onAuthStateChanged(auth, async (user) => {
  if (!user || !user.email) {
    document.getElementById("app-shell").classList.add("hidden");
    document.getElementById("forbidden-screen").classList.add("hidden");
    document.getElementById("login-screen").classList.remove("hidden");
    return;
  }
  await enterAdminShell(user);
});

document.querySelectorAll(".nav-item").forEach((btn) => {
  btn.addEventListener("click", () => {
    const nextTab = btn.getAttribute("data-tab");
    if (nextTab.startsWith("plat-") && !state.isPlatformAdmin) {
      alert("403 Forbidden: Platform Admin access required.");
      return;
    }
    state.activeTab = nextTab;
    applyTierChrome();
    loadActiveTab();
  });
});

async function loadActiveTab() {
  if (state.activeTab.startsWith("plat-") && !state.isPlatformAdmin) return;
  if (state.activeTab === "plat-orgs") await loadPlatformOrgs();
  else if (state.activeTab === "plat-licenses") await loadLicenses();
  else if (state.activeTab === "plat-users") await loadUsers();
  else if (state.activeTab === "plat-billing") await loadEntitlements();
  else if (state.activeTab === "plat-metrics") await loadPlatformMetrics();
  else if (state.activeTab === "org-overview") await loadOrgOverview();
  else if (state.activeTab === "org-members") await loadOrgMembers();
  else if (state.activeTab === "org-policy") await loadPolicy();
  else if (state.activeTab === "org-catalog") await loadCatalog();
  else if (state.activeTab === "org-branding") await loadBranding();
  else if (state.activeTab === "org-tracker") await loadTracker();
}

async function fetchPlatformData() {
  const [orgsSnap, usersSnap, licSnap, entSnap, chgSnap] = await Promise.all([
    getDocs(collection(db, "orgs")).catch(() => ({ docs: [] })),
    getDocs(collection(db, "users")).catch(() => ({ docs: [] })),
    getDocs(collection(db, "orgLicenses")).catch(() => ({ docs: [] })),
    getDocs(collection(db, "entitlements")).catch(() => ({ docs: [] })),
    getDocs(collection(db, "changeLogs")).catch(() => ({ docs: [] }))
  ]);
  state.orgs = orgsSnap.docs.map((d) => ({ id: d.id, ...d.data() }));
  state.users = usersSnap.docs.map((d) => ({ id: d.id, ...d.data() }));
  state.licenses = licSnap.docs.map((d) => ({ id: d.id, ...d.data() }));
  state.entitlements = entSnap.docs.map((d) => ({ id: d.id, ...d.data() }));
  state.changeLogs = chgSnap.docs.map((d) => ({ id: d.id, ...d.data() })).sort((a, b) => Number(b.CreatedAt || 0) - Number(a.CreatedAt || 0));
}

async function fetchOrgData() {
  const orgId = activeOrgId();
  const [orgSnap, memSnap, chgSnap] = await Promise.all([
    getDoc(doc(db, "orgs", orgId)).catch(() => null),
    getDocs(query(collection(db, "orgMembers"), where("orgId", "==", orgId))).catch(() => ({ docs: [] })),
    getDocs(query(collection(db, "changeLogs"), where("orgId", "==", orgId))).catch(() => ({ docs: [] }))
  ]);
  state.members = memSnap.docs.map((d) => ({ id: d.id, ...d.data() })).filter((m) => m.isDeleted !== true);
  state.changeLogs = chgSnap.docs.map((d) => ({ id: d.id, ...d.data() })).sort((a, b) => Number(b.CreatedAt || 0) - Number(a.CreatedAt || 0));
  if (orgSnap && orgSnap.exists()) {
    const d = orgSnap.data();
    state.orgConfig = {
      ...structuredClone(DEFAULT_ORG_CONFIG),
      ...d,
      IdentityPolicy: { ...DEFAULT_IDENTITY_POLICY, ...(d.IdentityPolicy || {}) },
      Categories: Array.isArray(d.Categories) && d.Categories.length ? d.Categories : structuredClone(DEFAULT_ORG_CONFIG.Categories)
    };
  } else {
    state.orgConfig = { ...structuredClone(DEFAULT_ORG_CONFIG), Name: orgId };
  }
  if (state.tier === "org") {
    document.getElementById("sidebar-title").textContent = state.orgConfig.Name || orgId;
    document.getElementById("tier-banner-left").innerHTML = `Tier B · Org Co-Admin Scope: <strong>${escapeHtml(state.orgConfig.Name || orgId)}</strong>`;
  }
}

async function logAdminChange(orgId, entityType, entityId, operation, beforeObj, afterObj, changedFields, reason = null) {
  const ticks = nowDotNetTicks();
  const id = `ADM-${Date.now()}-${Math.random().toString(16).slice(2, 7).toUpperCase()}`;
  const ordered = [...state.changeLogs].sort((a, b) => Number(a.Seq || 0) - Number(b.Seq || 0));
  const last = ordered[ordered.length - 1];
  const prevHash = last?.RowHash || "GENESIS";
  const seq = Number(last?.Seq || 0) + 1;
  const beforeJson = beforeObj ? JSON.stringify(beforeObj) : "";
  const afterJson = afterObj ? JSON.stringify(afterObj) : "";
  const fieldsCsv = Array.isArray(changedFields) ? changedFields.join(",") : String(changedFields || "");
  const actorName = auth.currentUser?.displayName || auth.currentUser?.email || "Admin";
  const actorRole = state.tier === "platform" ? "platformadmin" : "coadmin";
  const ts = String(ticks);
  const rowHash = await sha256Hex([id, seq, entityType, entityId, operation, beforeJson, afterJson, fieldsCsv, actorName, actorRole, ts, prevHash].join("|"));
  const row = {
    Id: id,
    Seq: seq,
    orgId: orgId || null,
    EntityType: entityType,
    EntityId: String(entityId),
    Operation: operation,
    BeforeJson: beforeJson,
    AfterJson: afterJson,
    ChangedFields: fieldsCsv,
    ActorName: actorName,
    ActorRole: actorRole,
    ActorUserId: auth.currentUser?.uid || "",
    Reason: reason || null,
    CreatedAt: ticks,
    _rawCreatedAt: ts,
    PrevHash: prevHash,
    RowHash: rowHash
  };
  await setDoc(doc(db, "changeLogs", id), row);
}

/* ==================== PLATFORM ADMIN VIEWS ==================== */
async function loadPlatformOrgs() {
  await fetchPlatformData();
  document.getElementById("plat-orgs-body").innerHTML = state.orgs.map((o) => `
    <tr>
      <td><strong>${escapeHtml(o.Name || o.id)}</strong><div class="small muted">${escapeHtml(o.Subtitle || "")}</div></td>
      <td class="mono small">${escapeHtml(o.EmailDomains || "—")}</td>
      <td class="mono">${o.Seats || 250}</td>
      <td><span class="pill ${o.LicenseStatus === "Suspended" || o.LicenseStatus === "Revoked" ? "bad" : "ok"}">${escapeHtml(o.LicenseStatus || "Active")}</span></td>
      <td>
        <div class="row-gap">
          <button type="button" class="btn btn-primary btn-sm" data-manage-org="${o.id}">Manage Org</button>
          <button type="button" class="btn btn-secondary btn-sm" data-assign-co="${o.id}">Assign Co-Admin</button>
          <button type="button" class="btn btn-danger btn-sm" data-toggle-org="${o.id}" data-cur-st="${escapeAttr(o.LicenseStatus || "Active")}">${o.LicenseStatus === "Suspended" ? "Activate" : "Suspend"}</button>
        </div>
      </td>
    </tr>`).join("") || `<tr><td colspan="5" class="muted">No organizations provisioned yet.</td></tr>`;

  document.querySelectorAll("[data-manage-org]").forEach((b) => b.addEventListener("click", () => {
    selectTier("org", b.getAttribute("data-manage-org"));
  }));
  document.querySelectorAll("[data-toggle-org]").forEach((b) => b.addEventListener("click", async () => {
    const id = b.getAttribute("data-toggle-org");
    const next = b.getAttribute("data-cur-st") === "Suspended" ? "Active" : "Suspended";
    await updateDoc(doc(db, "orgs", id), { LicenseStatus: next, UpdatedAt: nowDotNetTicks() });
    await logAdminChange(id, "Org", id, "Update", { LicenseStatus: b.getAttribute("data-cur-st") }, { LicenseStatus: next }, ["LicenseStatus"]);
    await loadPlatformOrgs();
  }));
  document.querySelectorAll("[data-assign-co]").forEach((b) => b.addEventListener("click", () => {
    const orgId = b.getAttribute("data-assign-co");
    showAdmModal(`
      <h3 style="margin:0;">Assign Co-Admin to ${escapeHtml(orgId)}</h3>
      <input type="email" id="mdl-co-email" placeholder="coadmin@school.edu.ph" required />
      <input type="text" id="mdl-co-name" placeholder="Co-Admin Full Name" required />
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mdl-cancel">Cancel</button>
        <button type="button" class="btn btn-accent" id="mdl-save-co">Assign Co-Admin</button>
      </div>
    `);
    document.getElementById("mdl-cancel").addEventListener("click", closeAdmModal);
    document.getElementById("mdl-save-co").addEventListener("click", async () => {
      const email = document.getElementById("mdl-co-email").value.trim().toLowerCase();
      const name = document.getElementById("mdl-co-name").value.trim();
      if (!email.includes("@")) return;
      const docId = `${orgId}_${email}`;
      const payload = { orgId, userId: auth.currentUser?.uid || "", userName: name || email, userEmail: email, role: "CoAdmin", isDeleted: false, approvedBy: auth.currentUser?.email, approvedAt: nowDotNetTicks() };
      await setDoc(doc(db, "orgMembers", docId), payload);
      await logAdminChange(orgId, "OrgMember", docId, "Update", null, payload, ["role"]);
      closeAdmModal();
      alert(`Assigned ${email} as Co-Admin for ${orgId}.`);
    });
  }));
}

document.getElementById("btn-plat-refresh").addEventListener("click", loadPlatformOrgs);
document.getElementById("plat-org-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const name = document.getElementById("po-name").value.trim();
  const orgId = `org-${name.toLowerCase().replace(/[^a-z0-9]/g, "").slice(0, 12) || Date.now()}`;
  const payload = {
    Name: name,
    Subtitle: "Organization Portal",
    LogoUrl: "/logo.png?v=2",
    PrimaryColorHex: "#047857",
    EmailDomains: document.getElementById("po-domains").value.trim(),
    Seats: Number(document.getElementById("po-seats").value || 250),
    LicenseStatus: "Active",
    IdentityPolicy: DEFAULT_IDENTITY_POLICY,
    Categories: DEFAULT_ORG_CONFIG.Categories,
    UpdatedAt: nowDotNetTicks()
  };
  await setDoc(doc(db, "orgs", orgId), payload);
  const coEmail = document.getElementById("po-coadmin").value.trim().toLowerCase();
  if (coEmail && coEmail.includes("@")) {
    await setDoc(doc(db, "orgMembers", `${orgId}_${coEmail}`), {
      orgId, userId: "", userName: coEmail.split("@")[0], userEmail: coEmail, role: "CoAdmin", isDeleted: false, approvedBy: auth.currentUser?.email, approvedAt: nowDotNetTicks()
    });
  }
  await logAdminChange(orgId, "Org", orgId, "Create", null, { Name: name, Seats: payload.Seats }, ["Name", "Seats"]);
  document.getElementById("plat-org-form").reset();
  await loadPlatformOrgs();
});

async function loadUsers() {
  await fetchPlatformData();
  const q = document.getElementById("user-search-input").value.trim().toLowerCase();
  const filtered = state.users.filter((u) => !q || (u.fullName || "").toLowerCase().includes(q) || (u.email || "").toLowerCase().includes(q));
  document.getElementById("users-body").innerHTML = filtered.map((u) => `
    <tr>
      <td><strong>${escapeHtml(u.fullName || "User")}</strong></td>
      <td class="mono">${escapeHtml(u.email)}</td>
      <td>
        ${u.emailVerified ? '<span class="pill ok">VERIFIED</span>' : '<span class="pill warn">UNVERIFIED</span>'}
        ${u.isSuspended ? '<span class="pill bad">SUSPENDED</span>' : ""}
      </td>
      <td>
        <div class="row-gap">
          <button type="button" class="btn btn-secondary btn-sm" data-plat-edit="${u.id}">Edit</button>
          <button type="button" class="btn btn-accent btn-sm" data-plat-promo="${u.id}" data-plat-email="${escapeAttr(u.email)}">+30d Pro</button>
          <button type="button" class="btn btn-danger btn-sm" data-plat-del="${u.id}">Delete</button>
        </div>
      </td>
    </tr>`).join("") || `<tr><td colspan="4" class="muted">No Firebase users synced yet.</td></tr>`;

  document.querySelectorAll("[data-plat-promo]").forEach((b) => b.addEventListener("click", async () => {
    const uid = b.getAttribute("data-plat-promo");
    const email = b.getAttribute("data-plat-email");
    const ticks = nowDotNetTicks();
    await setDoc(doc(db, "entitlements", `PROMO-${uid}`), { userId: uid, userEmail: email, scope: `User:${uid}`, plan: "ProMonthly", source: "Promo", notes: "30-day Admin Promo", expiresAtTicks: ticks + 30 * 86400 * 10000000, lastVerifiedAt: ticks });
    alert(`Granted 30-day Pro promo to ${email}.`);
  }));

  document.querySelectorAll("[data-plat-edit]").forEach((b) => b.addEventListener("click", () => {
    const u = state.users.find((x) => x.id === b.getAttribute("data-plat-edit"));
    if (!u) return;
    showAdmModal(`
      <h3 style="margin:0;">Edit Platform User</h3>
      <label class="field"><span>Full Name</span><input type="text" id="eu-name" value="${escapeAttr(u.fullName || "")}" /></label>
      <label class="field"><span>Email (triggers unverified if changed)</span><input type="email" id="eu-email" value="${escapeAttr(u.email || "")}" /></label>
      <label class="checkbox-row"><input type="checkbox" id="eu-ver" ${u.emailVerified ? "checked" : ""} /><span>Email Verified</span></label>
      <label class="checkbox-row"><input type="checkbox" id="eu-susp" ${u.isSuspended ? "checked" : ""} /><span>Suspended</span></label>
      <label class="checkbox-row"><input type="checkbox" id="eu-plat" /><span>Grant Platform Admin (/admins)</span></label>
      <label class="checkbox-row"><input type="checkbox" id="eu-reset" /><span>Send Password Reset Email</span></label>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="eu-cancel">Cancel</button>
        <button type="button" class="btn btn-primary" id="eu-save">Save Changes</button>
      </div>
    `);
    document.getElementById("eu-cancel").addEventListener("click", closeAdmModal);
    document.getElementById("eu-save").addEventListener("click", async () => {
      const nextName = document.getElementById("eu-name").value.trim();
      const nextEmail = document.getElementById("eu-email").value.trim().toLowerCase();
      const emailChanged = nextEmail !== (u.email || "").toLowerCase();
      const nextVer = emailChanged ? false : document.getElementById("eu-ver").checked;
      const nextSusp = document.getElementById("eu-susp").checked;
      await updateDoc(doc(db, "users", u.id), { fullName: nextName, email: nextEmail, emailVerified: nextVer, isSuspended: nextSusp, updatedAt: nowDotNetTicks() });
      if (document.getElementById("eu-plat").checked) {
        await setDoc(doc(db, "admins", nextEmail), { uid: u.id, email: nextEmail, createdAt: nowDotNetTicks() });
      }
      if (document.getElementById("eu-reset").checked) {
        await sendPasswordResetEmail(auth, nextEmail).catch(() => {});
      }
      await logAdminChange(null, "User", u.id, "Update", { fullName: u.fullName, email: u.email, isSuspended: u.isSuspended }, { fullName: nextName, email: nextEmail, emailVerified: nextVer, isSuspended: nextSusp }, ["fullName", "email", "emailVerified", "isSuspended"]);
      closeAdmModal();
      await loadUsers();
    });
  }));

  document.querySelectorAll("[data-plat-del]").forEach((b) => b.addEventListener("click", () => {
    const u = state.users.find((x) => x.id === b.getAttribute("data-plat-del"));
    if (!u) return;
    if (u.id === auth.currentUser?.uid || (u.email || "").toLowerCase() === (auth.currentUser?.email || "").toLowerCase()) {
      alert("Guard rail: You cannot delete your own signed-in admin account.");
      return;
    }
    showAdmModal(`
      <h3 style="margin:0;color:var(--danger);">Delete User Permanently</h3>
      <p style="margin:0;">Delete <strong>${escapeHtml(u.fullName || u.email)}</strong> (<span class="mono">${escapeHtml(u.email)}</span>)? This deletes their global profile/memberships and <strong>cannot be undone</strong>.</p>
      <label class="field"><span>Type <strong>${escapeHtml(u.email)}</strong> to confirm:</span><input type="text" id="du-confirm" placeholder="${escapeAttr(u.email)}" /></label>
      <label class="field"><span>Reason (optional)</span><input type="text" id="du-reason" placeholder="Reason for audit log" /></label>
      <div class="row-between">
        <div class="row-gap">
          <button type="button" class="btn btn-primary" id="du-cancel" autofocus>Cancel</button>
          <button type="button" class="btn btn-secondary" id="du-suspend">Suspend Instead</button>
        </div>
        <button type="button" class="btn btn-danger" id="du-confirm-btn" disabled>Delete permanently</button>
      </div>
    `);
    document.getElementById("du-cancel").focus();
    document.getElementById("du-cancel").addEventListener("click", closeAdmModal);
    document.getElementById("du-confirm").addEventListener("input", (e) => {
      document.getElementById("du-confirm-btn").disabled = e.target.value.trim().toLowerCase() !== (u.email || "").toLowerCase();
    });
    document.getElementById("du-suspend").addEventListener("click", async () => {
      await updateDoc(doc(db, "users", u.id), { isSuspended: true, updatedAt: nowDotNetTicks() });
      await logAdminChange(null, "User", u.id, "Update", { isSuspended: false }, { isSuspended: true }, ["isSuspended"]);
      closeAdmModal();
      await loadUsers();
    });
    document.getElementById("du-confirm-btn").addEventListener("click", async () => {
      const reason = document.getElementById("du-reason").value.trim();
      await deleteDoc(doc(db, "users", u.id));
      await logAdminChange(null, "User", u.id, "Delete", { email: u.email, fullName: u.fullName }, null, ["AccountDeleted"], reason);
      closeAdmModal();
      await loadUsers();
    });
  }));
}
document.getElementById("user-search-btn").addEventListener("click", loadUsers);

async function loadLicenses() {
  await fetchPlatformData();
  document.getElementById("licenses-body").innerHTML = state.licenses.map((l) => `
    <tr>
      <td><strong>${escapeHtml(l.organizationName)}</strong></td>
      <td class="mono">@${escapeHtml(l.emailDomain)}</td>
      <td class="mono">${l.maxSeats || 250}</td>
      <td>${l.isActive ? '<span class="pill ok">ACTIVE</span>' : '<span class="pill bad">REVOKED</span>'}</td>
      <td>${escapeHtml(l.notes)}</td>
      <td>
        <div class="row-gap">
          <button type="button" class="btn btn-secondary btn-sm" data-lic-tog="${l.id}" data-lic-act="${!!l.isActive}">${l.isActive ? "Disable" : "Enable"}</button>
          <button type="button" class="btn btn-danger btn-sm" data-lic-del="${l.id}">Delete</button>
        </div>
      </td>
    </tr>`).join("") || `<tr><td colspan="6" class="muted">No org licenses provisioned yet.</td></tr>`;
  document.querySelectorAll("[data-lic-tog]").forEach((b) => b.addEventListener("click", async () => {
    await updateDoc(doc(db, "orgLicenses", b.getAttribute("data-lic-tog")), { isActive: b.getAttribute("data-lic-act") !== "true" });
    await loadLicenses();
  }));
  document.querySelectorAll("[data-lic-del]").forEach((b) => b.addEventListener("click", async () => {
    await deleteDoc(doc(db, "orgLicenses", b.getAttribute("data-lic-del")));
    await loadLicenses();
  }));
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

async function loadEntitlements() {
  await fetchPlatformData();
  document.getElementById("entitlements-body").innerHTML = state.entitlements.map((e) => `
    <tr>
      <td class="mono">${escapeHtml(e.userEmail || e.userId)}</td>
      <td class="mono">${escapeHtml(e.scope)}</td>
      <td><strong>${escapeHtml(e.plan)}</strong></td>
      <td>${escapeHtml(e.source)}</td>
      <td>${escapeHtml(e.notes || "")}</td>
      <td class="mono small">${ticksToDate(e.lastVerifiedAt)}</td>
    </tr>`).join("") || `<tr><td colspan="6" class="muted">No promo grants recorded yet.</td></tr>`;
}

async function loadPlatformMetrics() {
  await fetchPlatformData();
  const kpis = [
    ["Total Organizations", state.orgs.length],
    ["Global Firebase Users", state.users.length],
    ["Active Org Licenses", state.licenses.filter((l) => l.isActive).length],
    ["Active Promos", state.entitlements.length],
    ["Global Change Events", state.changeLogs.length]
  ];
  document.getElementById("plat-kpi-grid").innerHTML = kpis.map(([l, v]) => `<div class="kpi-card"><div class="kpi-label">${l}</div><div class="kpi-value">${v}</div></div>`).join("");
}

/* ==================== ORG CO-ADMIN VIEWS ==================== */
async function loadOrgOverview() {
  await fetchOrgData();
  document.getElementById("org-ov-title").textContent = `${state.orgConfig.Name || activeOrgId()} — Overview`;
  const activeCount = state.members.filter((m) => m.role === "OfficerApproved" || m.role === "CoAdmin").length;
  const catItems = state.orgConfig.Categories.reduce((s, c) => s + (c.Items?.length || 0), 0);
  const kpis = [
    ["Admitted Members", `${activeCount} / ${state.orgConfig.Seats || 250}`],
    ["Pending Requests", state.members.filter((m) => m.role === "Pending").length],
    ["Identity Policy", state.orgConfig.IdentityPolicy?.Example || "Custom"],
    ["Catalog Items", `${state.orgConfig.Categories.length} cats · ${catItems} items`],
    ["Org Change History", state.changeLogs.length]
  ];
  document.getElementById("org-kpi-grid").innerHTML = kpis.map(([l, v]) => `<div class="kpi-card"><div class="kpi-label">${escapeHtml(l)}</div><div class="kpi-value">${escapeHtml(v)}</div></div>`).join("");
}

async function loadOrgMembers() {
  await fetchOrgData();
  const orgId = activeOrgId();
  document.getElementById("org-mem-sub").textContent = `Scoped strictly to ${state.orgConfig.Name || orgId}`;
  const activeCount = state.members.filter((m) => m.role === "OfficerApproved" || m.role === "CoAdmin").length;
  document.getElementById("seat-counter-pill").textContent = `${activeCount} / ${state.orgConfig.Seats || 250} seats`;

  document.getElementById("members-body").innerHTML = state.members.map((m) => {
    const cls = m.role === "Banned" ? "bad" : m.role === "Pending" ? "warn" : "ok";
    return `<tr>
      <td><strong>${escapeHtml(m.userName || "Member")}</strong></td>
      <td class="mono">${escapeHtml(m.userEmail)}</td>
      <td><span class="pill ${cls}">${escapeHtml(m.role)}</span></td>
      <td>
        <div class="row-gap">
          ${m.role === "Pending" ? `<button type="button" class="btn btn-accent btn-sm" data-org-admit="${m.id}">Admit</button>` : ""}
          <button type="button" class="btn btn-secondary btn-sm" data-org-edit="${m.id}">Edit</button>
          <button type="button" class="btn btn-danger btn-sm" data-org-rem="${m.id}">Remove</button>
        </div>
      </td>
    </tr>`;
  }).join("") || `<tr><td colspan="4" class="muted">No members inside this organization yet.</td></tr>`;

  document.querySelectorAll("[data-org-admit]").forEach((b) => b.addEventListener("click", async () => {
    const id = b.getAttribute("data-org-admit");
    await updateDoc(doc(db, "orgMembers", id), { role: "OfficerApproved", approvedBy: auth.currentUser?.email, approvedAt: nowDotNetTicks() });
    await logAdminChange(orgId, "OrgMember", id, "Update", { role: "Pending" }, { role: "OfficerApproved" }, ["role"]);
    await loadOrgMembers();
  }));

  document.querySelectorAll("[data-org-edit]").forEach((b) => b.addEventListener("click", () => {
    const m = state.members.find((x) => x.id === b.getAttribute("data-org-edit"));
    if (!m) return;
    if (m.role === "CoAdmin" && !state.isPlatformAdmin) {
      alert("Guard rail: Only a Platform Admin can edit or demote a Co-Admin seat.");
      return;
    }
    showAdmModal(`
      <h3 style="margin:0;">Edit Org User</h3>
      <label class="field"><span>Display Name</span><input type="text" id="om-name" value="${escapeAttr(m.userName || "")}" /></label>
      <label class="field"><span>Email</span><input type="email" id="om-email" value="${escapeAttr(m.userEmail || "")}" /></label>
      <label class="field"><span>Org Role</span>
        <select id="om-role">
          <option value="OfficerApproved" ${m.role === "OfficerApproved" ? "selected" : ""}>OfficerApproved</option>
          <option value="Pending" ${m.role === "Pending" ? "selected" : ""}>Pending</option>
          <option value="Banned" ${m.role === "Banned" ? "selected" : ""}>Banned (Suspended)</option>
          ${state.isPlatformAdmin ? `<option value="CoAdmin" ${m.role === "CoAdmin" ? "selected" : ""}>CoAdmin (Platform Admin Only)</option>` : ""}
        </select>
      </label>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="om-cancel">Cancel</button>
        <button type="button" class="btn btn-primary" id="om-save">Save Changes</button>
      </div>
    `);
    document.getElementById("om-cancel").addEventListener("click", closeAdmModal);
    document.getElementById("om-save").addEventListener("click", async () => {
      const nextRole = document.getElementById("om-role").value;
      if (nextRole === "CoAdmin" && !state.isPlatformAdmin) {
        alert("Forbidden: Co-Admins cannot grant CoAdmin role.");
        return;
      }
      const nextName = document.getElementById("om-name").value.trim();
      const nextEmail = document.getElementById("om-email").value.trim().toLowerCase();
      await updateDoc(doc(db, "orgMembers", m.id), { userName: nextName, userEmail: nextEmail, role: nextRole, approvedBy: auth.currentUser?.email, approvedAt: nowDotNetTicks() });
      await logAdminChange(orgId, "OrgMember", m.id, "Update", { userName: m.userName, role: m.role }, { userName: nextName, role: nextRole }, ["userName", "userEmail", "role"]);
      closeAdmModal();
      await loadOrgMembers();
    });
  }));

  document.querySelectorAll("[data-org-rem]").forEach((b) => b.addEventListener("click", async () => {
    const m = state.members.find((x) => x.id === b.getAttribute("data-org-rem"));
    if (!m) return;
    if ((m.userEmail || "").toLowerCase() === (auth.currentUser?.email || "").toLowerCase()) {
      alert("Guard rail: You cannot remove yourself from the organization.");
      return;
    }
    const coCount = state.members.filter((x) => x.role === "CoAdmin").length;
    if (m.role === "CoAdmin" && coCount <= 1) {
      alert("Guard rail: Cannot remove the last active Co-Admin of an organization.");
      return;
    }
    if (m.role === "CoAdmin" && !state.isPlatformAdmin) {
      alert("Guard rail: Only a Platform Admin can remove a Co-Admin seat.");
      return;
    }
    const targetIsPlat = await getDoc(doc(db, "admins", (m.userEmail || "").toLowerCase())).then((s) => s.exists()).catch(() => false);
    if (targetIsPlat && !state.isPlatformAdmin) {
      alert("Guard rail: A Co-Admin cannot remove a Platform Admin account.");
      return;
    }

    showAdmModal(`
      <h3 style="margin:0;color:var(--danger);">Remove User from ${escapeHtml(state.orgConfig.Name || orgId)}</h3>
      <p style="margin:0;">Remove <strong>${escapeHtml(m.userName || m.userEmail)}</strong> (<span class="mono">${escapeHtml(m.userEmail)}</span>) from this organization, freeing 1 seat? (Global Firebase account remains intact.)</p>
      <label class="field"><span>Type <strong>${escapeHtml(m.userEmail)}</strong> to confirm:</span><input type="text" id="rm-confirm" placeholder="${escapeAttr(m.userEmail)}" /></label>
      <label class="field"><span>Reason (optional)</span><input type="text" id="rm-reason" placeholder="Reason for audit log" /></label>
      <div class="row-between">
        <div class="row-gap">
          <button type="button" class="btn btn-primary" id="rm-cancel" autofocus>Cancel</button>
          <button type="button" class="btn btn-secondary" id="rm-suspend">Suspend Instead</button>
        </div>
        <button type="button" class="btn btn-danger" id="rm-del-btn" disabled>Delete permanently</button>
      </div>
    `);
    document.getElementById("rm-cancel").focus();
    document.getElementById("rm-cancel").addEventListener("click", closeAdmModal);
    document.getElementById("rm-confirm").addEventListener("input", (e) => {
      document.getElementById("rm-del-btn").disabled = e.target.value.trim().toLowerCase() !== (m.userEmail || "").toLowerCase();
    });
    document.getElementById("rm-suspend").addEventListener("click", async () => {
      await updateDoc(doc(db, "orgMembers", m.id), { role: "Banned", approvedAt: nowDotNetTicks() });
      await logAdminChange(orgId, "OrgMember", m.id, "Update", { role: m.role }, { role: "Banned" }, ["role"]);
      closeAdmModal();
      await loadOrgMembers();
    });
    document.getElementById("rm-del-btn").addEventListener("click", async () => {
      const reason = document.getElementById("rm-reason").value.trim();
      await updateDoc(doc(db, "orgMembers", m.id), { isDeleted: true, approvedAt: nowDotNetTicks() });
      await logAdminChange(orgId, "OrgMember", m.id, "Delete", { userEmail: m.userEmail, role: m.role }, null, ["RemovedFromOrg"], reason);
      closeAdmModal();
      await loadOrgMembers();
    });
  }));
}

document.getElementById("member-add-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const orgId = activeOrgId();
  const userName = document.getElementById("mem-name").value.trim();
  const userEmail = document.getElementById("mem-email").value.trim().toLowerCase();
  const role = document.getElementById("mem-role").value;
  if (role === "CoAdmin" && !state.isPlatformAdmin) { alert("Only Platform Admin can assign CoAdmin."); return; }
  const docId = `${orgId}_${userEmail}`;
  const payload = { orgId, userId: "", userName, userEmail, role, isDeleted: false, approvedBy: auth.currentUser?.email, approvedAt: nowDotNetTicks() };
  await setDoc(doc(db, "orgMembers", docId), payload);
  await logAdminChange(orgId, "OrgMember", docId, "Create", null, payload, ["userName", "userEmail", "role"]);
  document.getElementById("member-add-form").reset();
  await loadOrgMembers();
});

async function saveOrgConfigDoc(changedFields, beforeSnap) {
  const orgId = activeOrgId();
  const payload = {
    Name: state.orgConfig.Name,
    Subtitle: state.orgConfig.Subtitle,
    LogoUrl: state.orgConfig.LogoUrl,
    PrimaryColorHex: state.orgConfig.PrimaryColorHex,
    EmailDomains: state.orgConfig.EmailDomains,
    Seats: Number(state.orgConfig.Seats || 250),
    LicenseStatus: state.orgConfig.LicenseStatus || "Active",
    IdentityPolicy: state.orgConfig.IdentityPolicy,
    Categories: state.orgConfig.Categories,
    UpdatedAt: nowDotNetTicks()
  };
  await setDoc(doc(db, "orgs", orgId), payload, { merge: true });
  await logAdminChange(orgId, "OrgConfig", orgId, "Update", beforeSnap, payload, changedFields);
}

async function loadPolicy() {
  await fetchOrgData();
  const p = state.orgConfig.IdentityPolicy || DEFAULT_IDENTITY_POLICY;
  document.getElementById("pol-label").value = p.Label || "Student No.";
  document.getElementById("pol-prefix").value = p.Prefix || "";
  document.getElementById("pol-len").value = Number(p.BodyLength || 0);
  document.getElementById("pol-charset").value = p.CharSet || "Digits";
  document.getElementById("pol-regex").value = p.Regex || "";
  document.getElementById("pol-example").value = p.Example || "";
  document.getElementById("pol-required").checked = !!p.Required;
}

function readPolicyFromInputs() {
  return {
    Label: document.getElementById("pol-label").value.trim() || "Student No.",
    Prefix: document.getElementById("pol-prefix").value.trim(),
    BodyLength: Number(document.getElementById("pol-len").value || 0),
    CharSet: document.getElementById("pol-charset").value,
    Regex: document.getElementById("pol-regex").value.trim(),
    Example: document.getElementById("pol-example").value.trim(),
    Required: document.getElementById("pol-required").checked
  };
}

document.getElementById("policy-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const before = { IdentityPolicy: state.orgConfig.IdentityPolicy };
  state.orgConfig.IdentityPolicy = readPolicyFromInputs();
  await saveOrgConfigDoc(["IdentityPolicy"], before);
  const msg = document.getElementById("policy-save-msg");
  msg.textContent = "Identity format policy saved for this organization.";
  msg.classList.remove("hidden");
});

document.getElementById("pol-test-btn").addEventListener("click", () => {
  const res = validateIdentity(document.getElementById("pol-test-input").value, readPolicyFromInputs());
  const out = document.getElementById("pol-test-result");
  out.textContent = res.valid ? `Valid -> ${res.normalized || "(blank allowed)"}` : res.error;
  out.style.color = res.valid ? "var(--success)" : "var(--danger)";
});

function renderCatalogList() {
  const root = document.getElementById("catalog-list");
  root.innerHTML = state.orgConfig.Categories.map((cat, cIdx) => `
    <div class="card stack">
      <div class="row-between">
        <strong>${escapeHtml(cat.Name)} (${cat.Items?.length || 0} items)</strong>
        <button type="button" class="btn btn-danger btn-sm" data-del-cat="${cIdx}">Delete Category</button>
      </div>
      <div class="table-wrap">
        <table>
          <thead><tr><th>Item Name</th><th>Default Unit Price</th><th>Action</th></tr></thead>
          <tbody>
            ${(cat.Items || []).map((it, iIdx) => `<tr><td><strong>${escapeHtml(it.Name)}</strong></td><td class="mono">₱${Number(it.DefaultUnitPrice || 0).toFixed(2)}</td><td><button type="button" class="btn btn-danger btn-sm" data-del-item="${cIdx}:${iIdx}">Remove</button></td></tr>`).join("") || `<tr><td colspan="3" class="muted">No items yet.</td></tr>`}
          </tbody>
        </table>
      </div>
      <form class="row-gap" data-add-item-form="${cIdx}">
        <input type="text" placeholder="Item name" required data-item-name="${cIdx}" style="flex:1;min-width:180px;" />
        <input type="number" step="0.01" min="0" value="0" required data-item-price="${cIdx}" style="width:120px;" />
        <button type="submit" class="btn btn-secondary btn-sm">+ Add Item</button>
      </form>
    </div>`).join("") || `<div class="card muted">No categories configured yet.</div>`;

  root.querySelectorAll("[data-del-cat]").forEach((b) => b.addEventListener("click", () => { state.orgConfig.Categories.splice(Number(b.getAttribute("data-del-cat")), 1); renderCatalogList(); }));
  root.querySelectorAll("[data-del-item]").forEach((b) => b.addEventListener("click", () => { const [cIdx, iIdx] = b.getAttribute("data-del-item").split(":").map(Number); state.orgConfig.Categories[cIdx].Items.splice(iIdx, 1); renderCatalogList(); }));
  root.querySelectorAll("[data-add-item-form]").forEach((f) => f.addEventListener("submit", (e) => {
    e.preventDefault();
    const cIdx = Number(f.getAttribute("data-add-item-form"));
    const name = f.querySelector(`[data-item-name="${cIdx}"]`).value.trim();
    const price = Number(f.querySelector(`[data-item-price="${cIdx}"]`).value || 0);
    if (!name) return;
    state.orgConfig.Categories[cIdx].Items = state.orgConfig.Categories[cIdx].Items || [];
    state.orgConfig.Categories[cIdx].Items.push({ Id: `itm_${Date.now()}`, Name: name, DefaultUnitPrice: price, IsActive: true });
    renderCatalogList();
  }));
}

async function loadCatalog() { await fetchOrgData(); renderCatalogList(); }
document.getElementById("cat-add-form").addEventListener("submit", (e) => {
  e.preventDefault();
  const name = document.getElementById("cat-new-name").value.trim();
  if (!name) return;
  state.orgConfig.Categories.push({ Id: `cat_${Date.now()}`, Name: name, SortOrder: state.orgConfig.Categories.length + 1, IsActive: true, Items: [] });
  document.getElementById("cat-new-name").value = "";
  renderCatalogList();
});
document.getElementById("cat-save-all-btn").addEventListener("click", async () => {
  await saveOrgConfigDoc(["Categories"], null);
  const msg = document.getElementById("catalog-save-msg");
  msg.textContent = "Category & item catalog published for this organization.";
  msg.classList.remove("hidden");
});

function syncBrandingPreview() {
  document.getElementById("br-prev-name").textContent = document.getElementById("br-name").value || "Organization";
  document.getElementById("br-prev-sub").textContent = document.getElementById("br-sub").value || "";
  document.getElementById("br-prev-logo").src = document.getElementById("br-logo").value || "/logo.png?v=2";
  document.getElementById("branding-preview").style.background = document.getElementById("br-color").value || "#047857";
}
async function loadBranding() {
  await fetchOrgData();
  document.getElementById("br-name").value = state.orgConfig.Name || "";
  document.getElementById("br-sub").value = state.orgConfig.Subtitle || "";
  document.getElementById("br-logo").value = state.orgConfig.LogoUrl || "/logo.png?v=2";
  document.getElementById("br-color").value = state.orgConfig.PrimaryColorHex || "#047857";
  document.getElementById("br-domains").value = state.orgConfig.EmailDomains || "";
  syncBrandingPreview();
}
["br-name", "br-sub", "br-logo", "br-color"].forEach((id) => document.getElementById(id).addEventListener("input", syncBrandingPreview));
document.getElementById("branding-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const before = { Name: state.orgConfig.Name, Subtitle: state.orgConfig.Subtitle, PrimaryColorHex: state.orgConfig.PrimaryColorHex };
  state.orgConfig.Name = document.getElementById("br-name").value.trim() || "Organization";
  state.orgConfig.Subtitle = document.getElementById("br-sub").value.trim();
  state.orgConfig.LogoUrl = document.getElementById("br-logo").value.trim() || "/logo.png?v=2";
  state.orgConfig.PrimaryColorHex = document.getElementById("br-color").value.trim() || "#047857";
  state.orgConfig.EmailDomains = document.getElementById("br-domains").value.trim();
  await saveOrgConfigDoc(["Name", "Subtitle", "LogoUrl", "PrimaryColorHex", "EmailDomains"], before);
  applyTierChrome();
  const msg = document.getElementById("branding-save-msg");
  msg.textContent = "Organization branding saved.";
  msg.classList.remove("hidden");
});

function renderTrackerRows() {
  const op = document.getElementById("adm-trk-op").value;
  const q = document.getElementById("adm-trk-search").value.trim().toLowerCase();
  const filtered = state.changeLogs.filter((c) => {
    if (op !== "All" && c.Operation !== op) return false;
    return !q || (c.EntityType || "").toLowerCase().includes(q) || (c.EntityId || "").toLowerCase().includes(q) || (c.ActorName || "").toLowerCase().includes(q) || (c.AfterJson || "").toLowerCase().includes(q);
  });
  document.getElementById("adm-tracker-list").innerHTML = filtered.map((c) => {
    const beforeObj = c.BeforeJson ? JSON.parse(c.BeforeJson) : {};
    const afterObj = c.AfterJson ? JSON.parse(c.AfterJson) : {};
    const keys = [...new Set([...Object.keys(beforeObj), ...Object.keys(afterObj)])];
    const opCls = `op-${String(c.Operation || "create").toLowerCase()}`;
    return `
      <div class="card">
        <div class="row-between"><div class="row-gap"><span class="op-badge ${opCls}">${escapeHtml(c.Operation)}</span><strong>${escapeHtml(c.EntityType)}</strong><span class="mono small muted">${escapeHtml(c.EntityId)}</span></div><span class="mono small muted">${ticksToDate(c.CreatedAt)}</span></div>
        <div class="small muted" style="margin-top:4px;">Actor: <strong>${escapeHtml(c.ActorName)}</strong> (${escapeHtml(c.ActorRole)}) · Fields: ${escapeHtml(c.ChangedFields || "—")}</div>
        ${keys.length ? `<div class="diff-grid">${keys.map((k) => `<div><strong>${escapeHtml(k)}</strong>${beforeObj[k] !== undefined ? `<div style="color:var(--danger);">Before: ${escapeHtml(JSON.stringify(beforeObj[k]))}</div>` : ""}${afterObj[k] !== undefined ? `<div style="color:var(--success);">After: ${escapeHtml(JSON.stringify(afterObj[k]))}</div>` : ""}</div>`).join("")}</div>` : ""}
        <div class="mono muted" style="font-size:10px;margin-top:6px;word-break:break-all;">SHA-256: ${escapeHtml(c.RowHash)}</div>
      </div>`;
  }).join("") || `<div class="card muted">No audit log events recorded for this organization yet.</div>`;
}
async function loadTracker() { await fetchOrgData(); renderTrackerRows(); }
document.getElementById("adm-trk-op").addEventListener("change", renderTrackerRows);
document.getElementById("adm-trk-search").addEventListener("input", renderTrackerRows);
document.getElementById("adm-trk-refresh").addEventListener("click", loadTracker);
document.getElementById("adm-verify-chain").addEventListener("click", async () => {
  const res = await verifyChangeLogChain(state.changeLogs);
  const banner = document.getElementById("adm-chain-banner");
  banner.textContent = res.valid ? `Hash chain intact (${res.verified}/${res.total} SHA-256 links verified).` : `Broken link(s): ${res.brokenIds.join(", ")}`;
  banner.className = res.valid ? "info-banner" : "error-banner";
});
document.getElementById("adm-export-tracker").addEventListener("click", async () => {
  const fname = exportChangeLogsCsv(state.changeLogs);
  await logAdminChange(activeOrgId(), "ChangeLog", fname, "Read", null, { ExportedRows: state.changeLogs.length }, ["OrgTrackerCsv"]);
});

function escapeHtml(str) {
  return String(str ?? "").replace(/[&<>"']/g, (m) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;"
  }[m]));
}

function escapeAttr(str) {
  return escapeHtml(str).replace(/'/g, "\\'");
}

/* ---------- Admin Ledger Assistant (Online-Only RAG FAB) ---------- */
const admAssistant = {
  open: false,
  busy: false,
  serverUrl: (localStorage.getItem("pt_server_url") || "").trim(),
  quota: null,
  messages: []
};

const ADM_STARTERS = [
  "Summarize total collections across our org",
  "Show recent refunds and disbursements",
  "Top collection categories in our org",
  "How many unpaid roster students remain?"
];

function updateAdmAssistantFab() {
  const fab = document.getElementById("adm-assistant-fab");
  const sheet = document.getElementById("adm-assistant-sheet");
  if (!fab) return;
  const online = navigator.onLine;
  const disabled = !online || (admAssistant.quota && !admAssistant.quota.enabled);
  fab.classList.toggle("disabled", Boolean(disabled));
  if (!online) {
    fab.title = "Ledger Assistant needs an internet connection.";
    sheet?.classList.add("hidden");
  } else {
    fab.title = "Ask your ledger";
  }
}

async function getAdmToken() {
  return await state.user?.getIdToken?.().catch(() => null);
}

async function refreshAdmQuota() {
  const lbl = document.getElementById("adm-assistant-quota-label");
  if (!admAssistant.serverUrl) {
    if (lbl) lbl.textContent = "Server URL needed for RAG";
    return;
  }
  const token = await getAdmToken();
  if (!token || !navigator.onLine) return;
  try {
    const orgId = typeof activeOrgId === "function" ? activeOrgId() : "";
    const r = await fetch(`${admAssistant.serverUrl}/assistant/quota?orgId=${encodeURIComponent(orgId || "")}`, {
      headers: { Authorization: `Bearer ${token}` }
    });
    if (r.ok) {
      admAssistant.quota = await r.json();
      if (lbl && admAssistant.quota) {
        const rem = Math.max(0, (admAssistant.quota.limit || 20) - (admAssistant.quota.used || 0));
        lbl.textContent = `${rem} / ${admAssistant.quota.limit} left · ${admAssistant.quota.planLabel || "Admin"}`;
      }
    }
  } catch { }
  updateAdmAssistantFab();
}

function renderAdmAssistantBody() {
  const body = document.getElementById("adm-assistant-body");
  if (!body) return;
  if (!navigator.onLine) {
    body.innerHTML = `<div class="error-banner">Ledger Assistant needs an internet connection.</div>`;
    return;
  }
  if (!admAssistant.serverUrl) {
    body.innerHTML = `
      <div class="card stack" style="padding:12px;gap:8px;">
        <strong class="small">Connect Ledger Server (RAG API)</strong>
        <div class="small muted">Enter your PaymentTracker.Server URL (e.g. <code>http://localhost:5210</code>) so AI keys stay strictly server-side:</div>
        <input id="adm-srv-input" placeholder="http://localhost:5210" value="${escapeHtml(admAssistant.serverUrl)}" />
        <button type="button" class="btn btn-accent btn-sm" id="adm-srv-save">Save Server URL</button>
      </div>`;
    document.getElementById("adm-srv-save")?.addEventListener("click", async () => {
      const v = (document.getElementById("adm-srv-input")?.value || "").trim().replace(/\/$/, "");
      admAssistant.serverUrl = v;
      localStorage.setItem("pt_server_url", v);
      await refreshAdmQuota();
      renderAdmAssistantBody();
    });
    return;
  }

  let html = "";
  if (admAssistant.messages.length === 0) {
    html += `<div class="small muted">Try asking:</div>`;
    html += ADM_STARTERS.map((q) =>
      `<button type="button" class="btn btn-secondary btn-sm adm-ast-starter" data-q="${escapeHtml(q)}" style="justify-content:flex-start;text-align:left;">${escapeHtml(q)}</button>`
    ).join("");
  }
  html += admAssistant.messages.map((m) => `<div class="assistant-msg ${m.isUser ? "user" : "bot"}">${escapeHtml(m.text)}</div>`).join("");
  body.innerHTML = html;
  body.scrollTop = body.scrollHeight;
  body.querySelectorAll(".adm-ast-starter").forEach((b) => b.addEventListener("click", () => askAdmAssistant(b.dataset.q)));
}

async function askAdmAssistant(question) {
  if (!question || admAssistant.busy || !navigator.onLine) return;
  admAssistant.messages.push({ isUser: true, text: question });
  admAssistant.busy = true;
  renderAdmAssistantBody();
  try {
    const token = await getAdmToken();
    const orgId = typeof activeOrgId === "function" ? activeOrgId() : "";
    const resp = await fetch(`${admAssistant.serverUrl}/assistant/ask`, {
      method: "POST",
      headers: { "Content-Type": "application/json", Authorization: `Bearer ${token || ""}` },
      body: JSON.stringify({ question, orgId: orgId || null, crossRoom: true })
    });
    const data = await resp.json().catch(() => ({}));
    if (resp.ok) {
      if (data.quota) admAssistant.quota = data.quota;
      admAssistant.messages.push({ isUser: false, text: data.answer || "No response." });
      await refreshAdmQuota();
    } else {
      admAssistant.messages.push({ isUser: false, text: data.message || `Error (${resp.status})` });
    }
  } catch {
    admAssistant.messages.push({ isUser: false, text: "Could not reach Ledger Server." });
  } finally {
    admAssistant.busy = false;
    renderAdmAssistantBody();
  }
}

document.getElementById("adm-assistant-fab")?.addEventListener("click", async () => {
  if (!navigator.onLine) {
    alert("Ledger Assistant needs an internet connection.");
    return;
  }
  const sheet = document.getElementById("adm-assistant-sheet");
  if (!sheet) return;
  admAssistant.open = sheet.classList.contains("hidden");
  sheet.classList.toggle("hidden", !admAssistant.open);
  if (admAssistant.open) {
    await refreshAdmQuota();
    renderAdmAssistantBody();
  }
});
document.getElementById("adm-assistant-close")?.addEventListener("click", () => {
  admAssistant.open = false;
  document.getElementById("adm-assistant-sheet")?.classList.add("hidden");
});
document.getElementById("adm-assistant-form")?.addEventListener("submit", (e) => {
  e.preventDefault();
  const inp = document.getElementById("adm-assistant-input");
  const q = (inp?.value || "").trim();
  if (!q) return;
  inp.value = "";
  askAdmAssistant(q);
});
window.addEventListener("online", updateAdmAssistantFab);
window.addEventListener("offline", updateAdmAssistantFab);
updateAdmAssistantFab();
