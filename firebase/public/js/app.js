import {
  buildStudentIdentityKey,
  computePaymentSignature,
  computeTurnoverSignature,
  DEFAULT_IDENTITY_POLICY,
  downloadReceiptPng,
  formatPhp,
  generateBatchReceiptNo,
  generateReceiptNo,
  generateRoomKey,
  generateTurnoverSlipNo,
  getJsQrDecoder,
  isSameLocalDay,
  nowTicksPair,
  pbkdf2HashPassword,
  randomHex,
  renderQrToCanvas,
  ticksToDateStr,
  validateIdentity,
  verifyPaymentSignature,
  verifyTurnoverSignature
} from "./crypto.js?v=7";
import {
  appendChangeLog,
  compressImageFile,
  DEFAULT_ORG_CONFIG,
  fetchEntitlementSummary,
  firebaseForgotPassword,
  firebaseLogin,
  firebaseRefreshVerified,
  firebaseRegister,
  firebaseResendVerification,
  firebaseSignOut,
  flushSyncOutbox,
  getSecret,
  idbGetAll,
  idbPut,
  idbPutMany,
  loadOrgConfig,
  onFirebaseAuthChange,
  pushWorkspaceItem,
  setSecret,
  syncWorkspaceAll,
  uploadProofToCloudinary,
  verifyChangeLogChain
} from "./db.js?v=8";
import {
  buildPortableBackupJson,
  downloadTextFile,
  exportChangeLogsCsv,
  exportSectionWorkbook,
  parsePortableBackupJson
} from "./export.js?v=6";

const PALETTES = [
  { id: "navy", name: "Ledger Navy", desc: "Slate navy with emerald accents", light: { surface: "#f8fafc", container: "#ffffff", on: "#0f172a", muted: "#475569", primary: "#0f172a", onPrimary: "#ffffff", accent: "#047857", onAccent: "#ffffff", outline: "#cbd5e1", hero: "#0f172a" }, dark: { surface: "#0b1120", container: "#131c31", on: "#f1f5f9", muted: "#94a3b8", primary: "#10b981", onPrimary: "#022c22", accent: "#10b981", onAccent: "#022c22", outline: "#24324b", hero: "#172542" } },
  { id: "maroon", name: "Campus Maroon", desc: "University maroon & warm gold", light: { surface: "#faf8f7", container: "#ffffff", on: "#1c1917", muted: "#57534e", primary: "#7f1d1d", onPrimary: "#ffffff", accent: "#92400e", onAccent: "#ffffff", outline: "#d6d3d1", hero: "#5c1313" }, dark: { surface: "#140d0e", container: "#211517", on: "#f5f5f4", muted: "#a8a29e", primary: "#b91c1c", onPrimary: "#ffffff", accent: "#fbbf24", onAccent: "#451a03", outline: "#3b2629", hero: "#3f1214" } },
  { id: "teal", name: "Ocean Teal", desc: "Coastal teal paired with crisp sky blue", light: { surface: "#f4fafa", container: "#ffffff", on: "#0f172a", muted: "#475569", primary: "#0f766e", onPrimary: "#ffffff", accent: "#0369a1", onAccent: "#ffffff", outline: "#cbd5e1", hero: "#115e59" }, dark: { surface: "#071517", container: "#0e2226", on: "#f0fdfa", muted: "#99b3b8", primary: "#5eead4", onPrimary: "#042f2e", accent: "#38bdf8", onAccent: "#082f49", outline: "#1d3b40", hero: "#0f3438" } },
  { id: "sage", name: "Forest Sage", desc: "Evergreen & sage highlights", light: { surface: "#f6faf7", container: "#ffffff", on: "#0f1f14", muted: "#475e4e", primary: "#14532d", onPrimary: "#ffffff", accent: "#166534", onAccent: "#ffffff", outline: "#c8dad0", hero: "#14532d" }, dark: { surface: "#08140c", container: "#102216", on: "#ecfdf5", muted: "#93b09d", primary: "#10b981", onPrimary: "#022c22", accent: "#4ade80", onAccent: "#052e16", outline: "#1e3b27", hero: "#143720" } },
  { id: "amber", name: "Sunset Amber", desc: "Warm espresso & amber gold", light: { surface: "#fffbf7", container: "#ffffff", on: "#1f140e", muted: "#5c473c", primary: "#7c2d12", onPrimary: "#ffffff", accent: "#b45309", onAccent: "#ffffff", outline: "#e2d2c5", hero: "#7c2d12" }, dark: { surface: "#160d09", container: "#241610", on: "#fff7ed", muted: "#bca497", primary: "#f59e0b", onPrimary: "#1c1917", accent: "#f59e0b", onAccent: "#1c1917", outline: "#3d261c", hero: "#4a1b0b" } },
  { id: "violet", name: "Royal Violet", desc: "Deep plum indigo & lilac", light: { surface: "#faf7fe", container: "#ffffff", on: "#1a1026", muted: "#56486b", primary: "#3b0764", onPrimary: "#ffffff", accent: "#6b21a8", onAccent: "#ffffff", outline: "#d8cce8", hero: "#3b0764" }, dark: { surface: "#11081b", container: "#1d102c", on: "#faf5ff", muted: "#ae9cc4", primary: "#7c3aed", onPrimary: "#ffffff", accent: "#c084fc", onAccent: "#2e1065", outline: "#34204d", hero: "#2b0c4b" } }
];

const DENOMINATIONS = [1000, 500, 200, 100, 50, 20, 10, 5, 1];
const EXPENSE_CATEGORIES = ["Supplies", "Printing", "Food & Drinks", "Transportation", "Venue/Equipment", "Other"];

const state = {
  mode: localStorage.getItem("pt_web_mode") || null,
  user: null,
  entitlement: { label: "Verified Account", isPro: false },
  orgConfig: { ...DEFAULT_ORG_CONFIG },
  nav: "home",
  activeRoomId: localStorage.getItem("pt_web_room_id") || null,
  activeSectionId: null,
  folderTab: "payments",
  statusFilter: "All",
  unpaidOnly: false,
  searchText: "",
  auditCategory: "All",
  auditSearch: "",
  trackerOpFilter: "All",
  trackerEntityFilter: "All",
  trackerSearch: "",
  lastChainResult: null,
  studentLookupId: "",
  use24h: localStorage.getItem("pt_web_24h") === "1",
  theme: JSON.parse(localStorage.getItem("pt_web_theme") || '{"palette":"navy","mode":"light","amoled":false}'),
  denoms: Object.fromEntries(DENOMINATIONS.map((d) => [d, 0])),
  cash: { rooms: [], sections: [], payments: [], expenses: [], disbursements: [], paymentBatches: [], roster: [], turnovers: [], audits: [], changeLogs: [], syncOutbox: [] },
  authIsSignup: false,
  scannerStream: null,
  scannerRaf: null
};

let clockInterval = null;
let deferredInstallPrompt = null;
let authInProgress = false;

if ("serviceWorker" in navigator) {
  navigator.serviceWorker.register("/sw.js").catch(() => {});
}

async function triggerPwaInstall() {
  if (!deferredInstallPrompt) return;
  deferredInstallPrompt.prompt();
  await deferredInstallPrompt.userChoice;
  deferredInstallPrompt = null;
  document.getElementById("btn-install-pwa")?.classList.add("hidden");
  document.getElementById("btn-install-pwa-mobile")?.classList.add("hidden");
}

window.addEventListener("beforeinstallprompt", (e) => {
  e.preventDefault();
  deferredInstallPrompt = e;
  document.getElementById("btn-install-pwa")?.classList.remove("hidden");
  document.getElementById("btn-install-pwa-mobile")?.classList.remove("hidden");
});

document.getElementById("btn-install-pwa")?.addEventListener("click", triggerPwaInstall);
document.getElementById("btn-install-pwa-mobile")?.addEventListener("click", async () => {
  closeMobileMenu();
  await triggerPwaInstall();
});

function applyTheme() {
  const pal = PALETTES.find((p) => p.id === state.theme.palette) || PALETTES[0];
  const prefersDark = window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches;
  const isDark = state.theme.mode === "dark" || (state.theme.mode === "system" && prefersDark);
  const t = isDark ? { ...pal.dark } : { ...pal.light };
  if (isDark && state.theme.amoled) t.surface = "#000000";

  document.documentElement.dataset.theme = isDark ? "dark" : "light";
  const root = document.documentElement.style;
  root.setProperty("color-scheme", isDark ? "dark" : "light");
  root.setProperty("--surface", t.surface);
  root.setProperty("--surface-container", t.container);
  root.setProperty("--on-surface", t.on);
  root.setProperty("--on-surface-muted", t.muted);
  root.setProperty("--primary", t.primary);
  root.setProperty("--on-primary", t.onPrimary);
  root.setProperty("--accent", t.accent);
  root.setProperty("--on-accent", t.onAccent);
  root.setProperty("--outline", t.outline);
  root.setProperty("--hero", t.hero);
  root.setProperty("--on-hero", "#f8fafc");
  root.setProperty("--success", isDark ? "#4ade80" : "#15803d");
  root.setProperty("--warning", isDark ? "#fbbf24" : "#b45309");
  root.setProperty("--danger", isDark ? "#f87171" : "#b91c1c");
  localStorage.setItem("pt_web_theme", JSON.stringify(state.theme));
}
applyTheme();

async function reloadData() {
  const [rooms, sections, payments, expenses, disbursements, paymentBatches, roster, turnovers, audits, changeLogs, syncOutbox] = await Promise.all([
    idbGetAll("rooms"),
    idbGetAll("sections"),
    idbGetAll("payments"),
    idbGetAll("expenses"),
    idbGetAll("disbursements").catch(() => []),
    idbGetAll("paymentBatches").catch(() => []),
    idbGetAll("roster"),
    idbGetAll("turnovers"),
    idbGetAll("audits"),
    idbGetAll("changeLogs").catch(() => []),
    idbGetAll("syncOutbox").catch(() => [])
  ]);
  state.cash = {
    rooms: rooms.filter((r) => !r.IsDeleted),
    sections: sections.filter((s) => !s.IsDeleted),
    payments: payments.filter((p) => !p.IsDeleted),
    expenses: expenses.filter((e) => !e.IsDeleted),
    disbursements: disbursements.filter((d) => !d.IsDeleted),
    paymentBatches: paymentBatches.filter((b) => !b.IsDeleted),
    roster: roster.filter((r) => !r.IsDeleted),
    turnovers: turnovers.filter((t) => !t.IsDeleted),
    audits: audits.filter((a) => !a.IsDeleted).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt)),
    changeLogs: changeLogs.sort((a, b) => Number(b.CreatedAt || 0) - Number(a.CreatedAt || 0) || Number(b.Seq || 0) - Number(a.Seq || 0)),
    syncOutbox
  };
  updateSyncChip();
}

function updateSyncChip(syncing = false) {
  const chips = [
    document.getElementById("sync-status-chip"),
    document.getElementById("mobile-sync-status-chip")
  ].filter(Boolean);
  if (!chips.length) return;
  const pending = state.cash.syncOutbox?.length || 0;
  let cls = "sync-chip online";
  let text = pending ? `Online · ${pending} pending` : "Online · Synced";
  if (syncing) {
    text = "Syncing...";
  } else if (!navigator.onLine) {
    cls = "sync-chip offline";
    text = pending ? `Offline · ${pending} pending` : "Offline · Cached";
  }
  for (const chip of chips) {
    chip.className = cls;
    chip.textContent = text;
  }
}

function applyOrgBranding() {
  const titleEl = document.getElementById("sidebar-brand-title");
  const logoEl = document.getElementById("sidebar-brand-logo");
  const mobileTitleEl = document.getElementById("mobile-menu-title");
  const mobileLogoEl = document.getElementById("mobile-menu-logo");
  if (state.orgConfig?.Name) {
    if (titleEl) titleEl.textContent = state.orgConfig.Name;
    if (mobileTitleEl) mobileTitleEl.textContent = state.orgConfig.Name;
  }
  if (state.orgConfig?.LogoUrl) {
    if (logoEl) logoEl.src = state.orgConfig.LogoUrl;
    if (mobileLogoEl) mobileLogoEl.src = state.orgConfig.LogoUrl;
  }
}

const STORE_TO_ENTITY = {
  rooms: "Room",
  sections: "Section",
  payments: "Payment",
  expenses: "Expense",
  disbursements: "Disbursement",
  roster: "RosterStudent",
  turnovers: "CashTurnover",
  audits: "AuditLog"
};

async function saveWorkspaceItem(store, item, secret = null) {
  await idbPut(store, item);
  const entityType = STORE_TO_ENTITY[store];
  if (entityType && state.mode === "cloud") {
    await pushWorkspaceItem(entityType, item, secret);
  }
}

async function saveWorkspaceItems(store, items) {
  await idbPutMany(store, items);
  const entityType = STORE_TO_ENTITY[store];
  if (entityType && state.mode === "cloud") {
    for (const item of items || []) {
      await pushWorkspaceItem(entityType, item);
    }
  }
}

window.addEventListener("online", async () => {
  updateSyncChip(true);
  if (state.mode === "cloud" && state.user) {
    await syncWorkspaceAll().catch(() => {});
  } else {
    await flushSyncOutbox().catch(() => {});
  }
  await reloadData();
  renderView();
});
window.addEventListener("offline", () => updateSyncChip(false));

async function triggerManualSync() {
  if (!navigator.onLine) return;
  updateSyncChip(true);
  if (state.mode === "cloud" && state.user) {
    await syncWorkspaceAll().catch(() => {});
  } else {
    await flushSyncOutbox().catch(() => {});
  }
  await reloadData();
  renderView();
}

let autoSyncInFlight = false;
let lastAutoSyncMs = 0;

async function maybeAutoSyncWorkspace(force = false) {
  if (state.mode !== "cloud" || !state.user || !navigator.onLine || autoSyncInFlight) return;
  const now = Date.now();
  if (!force && now - lastAutoSyncMs < 8000) return;
  autoSyncInFlight = true;
  lastAutoSyncMs = now;
  try {
    const res = await syncWorkspaceAll();
    if (res && (res.updated > 0 || res.pushed > 0)) {
      await reloadData();
      renderView();
    } else {
      updateSyncChip();
    }
  } catch {
    // Keep offline/cached view
  } finally {
    autoSyncInFlight = false;
  }
}

document.getElementById("sync-status-chip")?.addEventListener("click", triggerManualSync);
document.getElementById("mobile-sync-status-chip")?.addEventListener("click", async () => {
  await triggerManualSync();
  closeMobileMenu();
});
window.addEventListener("focus", () => { void maybeAutoSyncWorkspace(); });
document.addEventListener("visibilitychange", () => {
  if (!document.hidden) void maybeAutoSyncWorkspace();
});
setInterval(() => {
  const shell = document.getElementById("app-shell");
  if (!document.hidden && shell && !shell.classList.contains("hidden")) {
    void maybeAutoSyncWorkspace();
  }
}, 25000);

function activeRoom() {
  const r = state.cash.rooms.find((x) => x.Id === state.activeRoomId) || state.cash.rooms[0] || null;
  if (r && r.Id !== state.activeRoomId) {
    state.activeRoomId = r.Id;
    localStorage.setItem("pt_web_room_id", r.Id);
  }
  return r;
}

function actorMeta() {
  if (state.mode === "cloud" && state.user) {
    return {
      id: state.user.uid,
      name: state.user.displayName || state.user.email?.split("@")[0] || "Officer",
      role: 0
    };
  }
  return { id: "guest-local", name: "Local Owner", role: 0 };
}

async function ensureDefaultWorkspace(namePrefix) {
  await reloadData();
  if (state.cash.rooms.length > 0) return activeRoom();

  const ticks = nowTicksPair();
  const roomId = crypto.randomUUID();
  const { saltBase64, hashHex } = await pbkdf2HashPassword(randomHex(8));
  const actor = actorMeta();
  const room = {
    Id: roomId,
    CreatedAt: ticks.num,
    UpdatedAt: ticks.num,
    SyncState: 0,
    IsDeleted: false,
    Name: namePrefix ? `${namePrefix}'s Ledger` : "Personal Ledger",
    OrganizationSubtitle: state.mode === "cloud" ? "Firebase Account · Local Browser Storage" : "Local Browser Workspace",
    RoomKey: generateRoomKey(),
    PasswordHash: hashHex,
    PasswordSalt: saltBase64,
    OwnerUserId: actor.id,
    OwnerName: actor.name,
    IsLocked: false,
    RequireApproval: true,
    IsArchived: false,
    ReceiptPrefix: "RCP",
    ReceiptFooterNote: "",
    EnabledPaymentModes: "Cash,GCash,Maya,GoTyme,Bank Transfer,Other Online",
    RequireProofPhotoForOnline: false,
    DefaultJoinRole: 1,
    IsLocalWorkspace: state.mode !== "cloud"
  };
  const roomSecret = randomHex(32);
  await setSecret(roomId, roomSecret);
  await saveWorkspaceItem("rooms", room, roomSecret);
  await addAudit(room.Id, null, room.Name, null, "ROOM_CREATED", `Initialized workspace "${room.Name}".`);
  state.activeRoomId = roomId;
  localStorage.setItem("pt_web_room_id", roomId);
  await reloadData();
  return room;
}

async function addAudit(roomId, sectionId, sectionName, receiptNo, actionType, details) {
  const ticks = nowTicksPair();
  const actor = actorMeta();
  await saveWorkspaceItem("audits", {
    Id: crypto.randomUUID(),
    CreatedAt: ticks.num,
    UpdatedAt: ticks.num,
    SyncState: 0,
    IsDeleted: false,
    RoomId: roomId,
    SectionId: sectionId,
    SectionName: sectionName,
    ReceiptNo: receiptNo,
    ActionType: actionType,
    Details: details,
    ActorUserId: actor.id,
    ActorName: actor.name,
    ActorRole: actor.role,
    DeviceInfo: "Web Browser (Laptop)"
  });
}

function esc(s) {
  return String(s ?? "").replace(/[&<>"']/g, (m) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;" }[m]));
}

function getEnabledModes(room) {
  return String(room?.EnabledPaymentModes || "Cash,GCash,Maya,GoTyme,Bank Transfer,Other Online")
    .split(",").map((s) => s.trim()).filter(Boolean);
}

function calcFolderFinancials(section, allSections, roomPayments, roomExpenses, roomDisbursements = []) {
  const directGross = roomPayments
    .filter((p) => p.SectionId === section.Id && p.Status !== 2)
    .reduce((s, p) => s + Number(p.Amount || 0), 0);
  const directExp = roomExpenses
    .filter((e) => e.SectionId === section.Id && e.Status !== 1)
    .reduce((s, e) => s + Number(e.Amount || 0), 0);
  const directDisb = (roomDisbursements || [])
    .filter((d) => d.SectionId === section.Id && d.Status !== 1)
    .reduce((s, d) => s + Number(d.Amount || 0), 0);

  let mergedGross = 0;
  let mergedCount = 0;
  if (!section.ParentSectionId) {
    for (const sub of allSections) {
      if (sub.ParentSectionId === section.Id && sub.MergeGrossToParent) {
        mergedCount++;
        mergedGross += roomPayments
          .filter((p) => p.SectionId === sub.Id && p.Status !== 2)
          .reduce((s, p) => s + Number(p.Amount || 0), 0);
      }
    }
  }
  const gross = directGross + mergedGross;
  return { gross, expenses: directExp, disbursements: directDisb, net: gross - directExp - directDisb, mergedGross, mergedCount };
}

function calcRoomCashOnHand(roomId) {
  const cashIn = state.cash.payments
    .filter((p) => p.RoomId === roomId && p.Status !== 2 && p.PaymentMode.toLowerCase() === "cash")
    .reduce((s, p) => s + Number(p.Amount || 0), 0);
  const cashOutExp = state.cash.expenses
    .filter((e) => e.RoomId === roomId && e.Status !== 1 && e.PaidFromCash)
    .reduce((s, e) => s + Number(e.Amount || 0), 0);
  const cashOutDisb = (state.cash.disbursements || [])
    .filter((d) => d.RoomId === roomId && d.Status !== 1 && String(d.PaymentMode || "Cash").toLowerCase() === "cash")
    .reduce((s, d) => s + Number(d.Amount || 0), 0);
  return cashIn - cashOutExp - cashOutDisb;
}

/* ---------- Modal Helpers ---------- */
function showModal(html) {
  const root = document.getElementById("modal-root");
  const body = document.getElementById("modal-body");
  body.innerHTML = html;
  root.classList.remove("hidden");
}

function closeModal() {
  document.getElementById("modal-root").classList.add("hidden");
  document.getElementById("modal-body").innerHTML = "";
}

document.getElementById("modal-root").addEventListener("click", (e) => {
  if (e.target.id === "modal-root") closeModal();
});

/* ---------- Welcome & Auth Flow ---------- */
function showWelcome() {
  stopScanner();
  document.getElementById("app-shell").classList.add("hidden");
  document.getElementById("welcome-view").classList.remove("hidden");
  document.getElementById("auth-panel").classList.add("hidden");
  document.getElementById("verify-panel").classList.add("hidden");
  document.getElementById("welcome-choices").classList.remove("hidden");
}

function showVerifyPanel(email, statusNote = "") {
  stopScanner();
  document.getElementById("app-shell").classList.add("hidden");
  document.getElementById("welcome-view").classList.remove("hidden");
  document.getElementById("welcome-choices").classList.add("hidden");
  document.getElementById("auth-panel").classList.add("hidden");
  document.getElementById("verify-desc").textContent =
    `We require email verification so only real email accounts can sign in. Open the verification link sent to ${email}, then click below.`;
  document.getElementById("verify-status").textContent = statusNote;
  document.getElementById("verify-panel").classList.remove("hidden");
}

async function enterShell() {
  document.getElementById("welcome-view").classList.add("hidden");
  document.getElementById("app-shell").classList.remove("hidden");
  const firstName = state.user?.displayName?.split(" ")[0] || "";
  state.orgConfig = await loadOrgConfig(state.user?.email || "");
  applyOrgBranding();
  if (state.mode === "cloud" && state.user) {
    updateSyncChip(true);
    await syncWorkspaceAll().catch(() => {});
  } else {
    await flushSyncOutbox().catch(() => {});
  }
  await ensureDefaultWorkspace(firstName);
  if (state.mode === "cloud" && state.user) {
    state.entitlement = await fetchEntitlementSummary(state.user);
  } else {
    state.entitlement = { label: "Verified Account", isPro: false };
  }
  updateSyncChip();
  renderView();
}

document.getElementById("btn-go-auth").addEventListener("click", () => {
  setAuthTab(false);
  document.getElementById("welcome-choices").classList.add("hidden");
  document.getElementById("verify-panel").classList.add("hidden");
  document.getElementById("auth-panel").classList.remove("hidden");
});

document.getElementById("btn-auth-back").addEventListener("click", () => {
  document.getElementById("auth-panel").classList.add("hidden");
  document.getElementById("welcome-choices").classList.remove("hidden");
});

function setAuthTab(isSignup) {
  state.authIsSignup = isSignup;
  document.getElementById("tab-signin").classList.toggle("active", !isSignup);
  document.getElementById("tab-signup").classList.toggle("active", isSignup);
  document.getElementById("field-fullname").classList.toggle("hidden", !isSignup);
  document.getElementById("field-confirm").classList.toggle("hidden", !isSignup);
  document.getElementById("btn-forgot-pass").classList.toggle("hidden", isSignup);
  document.getElementById("btn-auth-submit").textContent = isSignup ? "Create Free Account" : "Sign In";
  document.getElementById("auth-error").classList.add("hidden");
}
document.getElementById("tab-signin").addEventListener("click", () => setAuthTab(false));
document.getElementById("tab-signup").addEventListener("click", () => setAuthTab(true));

document.getElementById("btn-toggle-pw").addEventListener("click", () => {
  const pw = document.getElementById("auth-password");
  const cf = document.getElementById("auth-confirm");
  const show = pw.type === "password";
  pw.type = cf.type = show ? "text" : "password";
  document.getElementById("pw-eye-icon").textContent = show ? "visibility_off" : "visibility";
});

document.getElementById("btn-forgot-pass").addEventListener("click", async () => {
  const email = document.getElementById("auth-email").value.trim();
  const errEl = document.getElementById("auth-error");
  if (!email.includes("@")) {
    errEl.textContent = "Enter your email address above first to reset your password.";
    errEl.classList.remove("hidden");
    return;
  }
  try {
    await firebaseForgotPassword(email);
    alert(`Password reset link sent to ${email}.`);
  } catch (e) {
    errEl.textContent = e.message;
    errEl.classList.remove("hidden");
  }
});

document.getElementById("auth-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const errEl = document.getElementById("auth-error");
  const submitBtn = document.getElementById("btn-auth-submit");
  errEl.classList.add("hidden");
  const email = document.getElementById("auth-email").value.trim();
  const pw = document.getElementById("auth-password").value;

  submitBtn.disabled = true;
  submitBtn.textContent = state.authIsSignup ? "Creating account..." : "Signing in...";
  authInProgress = true;

  try {
    if (state.authIsSignup) {
      const name = document.getElementById("auth-fullname").value.trim();
      const cf = document.getElementById("auth-confirm").value;
      if (!name) throw new Error("Full Name is required for audit logs.");
      if (pw.length < 8) throw new Error("Password must be at least 8 characters.");
      if (pw !== cf) throw new Error("Passwords do not match.");

      state.user = await firebaseRegister(name, email, pw);
      state.mode = "cloud";
      localStorage.setItem("pt_web_mode", "cloud");
      showVerifyPanel(email);
    } else {
      state.user = await firebaseLogin(email, pw);
      state.mode = "cloud";
      localStorage.setItem("pt_web_mode", "cloud");
      if (!state.user.emailVerified) {
        await firebaseResendVerification().catch(() => {});
        showVerifyPanel(
          state.user.email || email,
          "Your email address has not been verified yet. Check your inbox (and Spam folder) for the verification link."
        );
        return;
      }
      await enterShell();
    }
  } catch (err) {
    errEl.textContent = err.message || "Authentication failed.";
    errEl.classList.remove("hidden");
  } finally {
    authInProgress = false;
    submitBtn.disabled = false;
    submitBtn.textContent = state.authIsSignup ? "Create Free Account" : "Sign In";
  }
});

document.getElementById("btn-check-verified").addEventListener("click", async () => {
  const ok = await firebaseRefreshVerified();
  if (!ok) {
    document.getElementById("verify-status").textContent = "Not verified yet. Open the Firebase email link first, then try again.";
    return;
  }
  await enterShell();
});

document.getElementById("btn-resend-verify").addEventListener("click", async () => {
  try {
    await firebaseResendVerification();
    document.getElementById("verify-status").textContent = "Verification email resent. Check your inbox and Spam folder.";
  } catch (err) {
    document.getElementById("verify-status").textContent = err.message || "Could not resend email right now.";
  }
});

document.getElementById("btn-verify-cancel").addEventListener("click", async () => {
  await firebaseSignOut().catch(() => {});
  state.mode = null;
  state.user = null;
  localStorage.removeItem("pt_web_mode");
  showWelcome();
});

document.getElementById("btn-signout-side").addEventListener("click", async () => {
  if (state.mode === "cloud") await firebaseSignOut();
  state.mode = null;
  state.user = null;
  localStorage.removeItem("pt_web_mode");
  showWelcome();
});

onFirebaseAuthChange(async (fbUser) => {
  if (authInProgress) return;
  if (state.mode === "cloud" && fbUser) {
    state.user = fbUser;
    const isVerified = await firebaseRefreshVerified().catch(() => fbUser.emailVerified);
    if (!isVerified) {
      showVerifyPanel(fbUser.email || "your inbox");
      return;
    }
    await enterShell();
  } else if (state.mode === "cloud" && !fbUser) {
    state.mode = null;
    state.user = null;
    localStorage.removeItem("pt_web_mode");
    showWelcome();
  } else {
    state.mode = null;
    localStorage.removeItem("pt_web_mode");
    showWelcome();
  }
});

/* ---------- Navigation ---------- */
const MOBILE_DRAWER_NAVS = new Set(["cash", "tracker", "student", "me"]);

function openMobileMenu() {
  const backdrop = document.getElementById("mobile-menu-backdrop");
  const btn = document.getElementById("btn-mobile-menu");
  if (!backdrop) return;
  backdrop.classList.remove("hidden");
  btn?.setAttribute("aria-expanded", "true");
}

function closeMobileMenu() {
  const backdrop = document.getElementById("mobile-menu-backdrop");
  const btn = document.getElementById("btn-mobile-menu");
  if (!backdrop) return;
  backdrop.classList.add("hidden");
  btn?.setAttribute("aria-expanded", "false");
}

function syncNavActiveState() {
  document.querySelectorAll(".nav-item[data-nav]").forEach((b) => {
    b.classList.toggle("active", b.getAttribute("data-nav") === state.nav);
  });
  document.getElementById("btn-mobile-menu")?.classList.toggle("active", MOBILE_DRAWER_NAVS.has(state.nav));
  document.querySelectorAll(".mobile-menu-item[data-mobile-nav]").forEach((b) => {
    b.classList.toggle("active", b.getAttribute("data-mobile-nav") === state.nav);
  });
}

document.querySelectorAll(".nav-item[data-nav]").forEach((btn) => {
  btn.addEventListener("click", () => {
    state.nav = btn.getAttribute("data-nav");
    if (state.nav !== "ledger") state.activeSectionId = null;
    if (state.nav !== "scan") stopScanner();
    closeMobileMenu();
    syncNavActiveState();
    renderView();
    if (state.nav === "home" || state.nav === "ledger") {
      void maybeAutoSyncWorkspace();
    }
  });
});

document.getElementById("btn-mobile-menu")?.addEventListener("click", () => {
  const backdrop = document.getElementById("mobile-menu-backdrop");
  if (backdrop?.classList.contains("hidden")) openMobileMenu();
  else closeMobileMenu();
});
document.getElementById("btn-mobile-menu-close")?.addEventListener("click", closeMobileMenu);
document.getElementById("mobile-menu-backdrop")?.addEventListener("click", (e) => {
  if (e.target.id === "mobile-menu-backdrop") closeMobileMenu();
});
document.addEventListener("keydown", (e) => {
  if (e.key === "Escape") closeMobileMenu();
});
document.querySelectorAll(".mobile-menu-item[data-mobile-nav]").forEach((btn) => {
  btn.addEventListener("click", () => {
    const nav = btn.getAttribute("data-mobile-nav");
    closeMobileMenu();
    if (nav) goNav(nav);
  });
});
document.getElementById("btn-signout-mobile")?.addEventListener("click", () => {
  closeMobileMenu();
  document.getElementById("btn-signout-side")?.click();
});

function goNav(nav, sectionId = null) {
  state.nav = nav;
  state.activeSectionId = sectionId;
  if (nav !== "scan") stopScanner();
  closeMobileMenu();
  syncNavActiveState();
  renderView();
  if (nav === "home" || nav === "ledger") {
    void maybeAutoSyncWorkspace();
  }
}

/* ---------- Render Views ---------- */
function renderView() {
  if (clockInterval) { clearInterval(clockInterval); clockInterval = null; }
  const room = activeRoom();
  const roomLabel = room?.Name || "Personal Ledger";
  document.getElementById("sidebar-room-name").textContent = roomLabel;
  const mobileRoomEl = document.getElementById("mobile-menu-room-name");
  if (mobileRoomEl) mobileRoomEl.textContent = roomLabel;
  const main = document.getElementById("main-content");

  if (state.nav === "home") renderHome(main, room);
  else if (state.nav === "ledger") {
    if (state.activeSectionId) renderFolderDetail(main, room, state.activeSectionId);
    else renderLedger(main, room);
  }
  else if (state.nav === "scan") renderScan(main, room);
  else if (state.nav === "cash") renderCashCount(main, room);
  else if (state.nav === "tracker") renderTracker(main, room);
  else if (state.nav === "student") renderStudentView(main, room);
  else if (state.nav === "activity") renderActivity(main, room);
  else if (state.nav === "me") renderSettings(main, room);
}

function updateClockDom() {
  const elTime = document.getElementById("hero-clock-time");
  const elSec = document.getElementById("hero-clock-sec");
  const elAmpm = document.getElementById("hero-clock-ampm");
  const elDate = document.getElementById("hero-clock-date");
  if (!elTime) return;
  const d = new Date();
  const h24 = d.getHours();
  const h = state.use24h ? h24 : (h24 % 12 || 12);
  elTime.textContent = `${String(h).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
  elSec.textContent = String(d.getSeconds()).padStart(2, "0");
  elAmpm.textContent = state.use24h ? "" : (h24 < 12 ? "AM" : "PM");
  elDate.textContent = d.toLocaleDateString("en-US", { weekday: "long", month: "short", day: "numeric", year: "numeric" });
}

function renderHome(main, room) {
  const actor = actorMeta();
  const firstName = actor.name.split(" ")[0] || "Treasurer";
  const hr = new Date().getHours();
  const greet = hr < 12 ? "Good Morning" : hr < 18 ? "Good Afternoon" : "Good Evening";
  const roomSecs = state.cash.sections.filter((s) => s.RoomId === room?.Id);
  const roomPays = state.cash.payments.filter((p) => p.RoomId === room?.Id);
  const roomExps = state.cash.expenses.filter((e) => e.RoomId === room?.Id);
  const roomDisbs = state.cash.disbursements.filter((d) => d.RoomId === room?.Id);
  const mainFolders = roomSecs.filter((s) => !s.ParentSectionId);
  const todayCount = roomPays.filter((p) => p.Status !== 2 && isSameLocalDay(p.CreatedAt)).length;
  const grossCollected = roomPays.filter((p) => p.Status !== 2).reduce((s, p) => s + Number(p.Amount || 0), 0);
  const totalExpenses = roomExps.filter((e) => e.Status !== 1).reduce((s, e) => s + Number(e.Amount || 0), 0);
  const totalDisb = roomDisbs.filter((d) => d.Status !== 1).reduce((s, d) => s + Number(d.Amount || 0), 0);
  const netBalance = grossCollected - totalExpenses - totalDisb;
  const cashOnHand = room ? calcRoomCashOnHand(room.Id) : 0;
  const cloudCount = roomPays.filter((p) => p.RemoteProofUrl && p.RemoteProofUrl.startsWith("http")).length;

  const catTotals = new Map();
  for (const p of roomPays.filter((x) => x.Status !== 2)) {
    if (Array.isArray(p.Items) && p.Items.length > 0) {
      for (const it of p.Items) {
        const key = it.CategoryName || it.ItemName || "General";
        catTotals.set(key, (catTotals.get(key) || 0) + Number(it.LineTotal || 0));
      }
    } else {
      const key = p.Purpose || "General";
      catTotals.set(key, (catTotals.get(key) || 0) + Number(p.Amount || 0));
    }
  }
  const topCats = [...catTotals.entries()].sort((a, b) => b[1] - a[1]).slice(0, 5);
  const maxFlow = Math.max(1, grossCollected, totalExpenses + totalDisb);

  main.innerHTML = `
    <div class="topbar">
      <button type="button" class="btn btn-secondary" id="home-room-btn">
        <span class="material-symbols-rounded">folder_open</span>
        <span>${esc(room?.Name || "Ledger")}</span>
        <span class="material-symbols-rounded">expand_more</span>
      </button>
      <div class="row-gap">
        <span class="pill">Firebase · ${esc(state.user?.email || "Verified")}</span>
        <span class="pill ok">${esc(state.entitlement.label)}</span>
      </div>
    </div>

    <div class="hero-card">
      <div class="row-between">
        <div style="font-size:17px;font-weight:600;">${esc(greet)}, ${esc(firstName)}</div>
        <span class="pill hero">OWNER</span>
      </div>
      <div class="hero-clock-row" id="clock-toggle" title="Click to toggle 12h / 24h">
        <span class="mono clock-digits" id="hero-clock-time">00:00</span>
        <span class="mono clock-sec" id="hero-clock-sec">00</span>
        <span class="mono" id="hero-clock-ampm" style="font-size:16px;opacity:0.85;">AM</span>
      </div>
      <div class="row-between">
        <span class="small" id="hero-clock-date" style="opacity:0.85;"></span>
        <span class="pill hero">${esc(state.orgConfig?.Name || "QR Payment Tracker")} · Offline-First</span>
      </div>
    </div>

    <div class="quick-actions">
      <div class="card qa-card" id="qa-pay"><span class="material-symbols-rounded" style="color:var(--accent);font-size:26px;">payments</span><span>New Payment</span></div>
      <div class="card qa-card" id="qa-disb"><span class="material-symbols-rounded" style="color:var(--danger);font-size:26px;">outbound</span><span>Release Cash</span></div>
      <div class="card qa-card" id="qa-scan"><span class="material-symbols-rounded" style="color:var(--primary);font-size:26px;">qr_code_scanner</span><span>Verify QR</span></div>
      <div class="card qa-card" id="qa-exp"><span class="material-symbols-rounded" style="color:var(--warning);font-size:26px;">trending_down</span><span>Add Expense</span></div>
      <div class="card qa-card" id="qa-cash"><span class="material-symbols-rounded" style="color:var(--success);font-size:26px;">savings</span><span>Cash Count</span></div>
      <div class="card qa-card" id="qa-tracker"><span class="material-symbols-rounded" style="color:var(--primary);font-size:26px;">fact_check</span><span>Audit Log</span></div>
    </div>

    <div class="stats-strip">
      <div class="card"><div class="stat-label">Gross Collected</div><div class="stat-val mono">${formatPhp(grossCollected)}</div><div class="muted small">${todayCount} receipt(s) today</div></div>
      <div class="card"><div class="stat-label">Expenses + Releases</div><div class="stat-val mono">${formatPhp(totalExpenses + totalDisb)}</div><div class="muted small">Exp ${formatPhp(totalExpenses)} · Out ${formatPhp(totalDisb)}</div></div>
      <div class="card"><div class="stat-label">Net Fund Balance</div><div class="stat-val mono" style="color:var(--accent);">${formatPhp(netBalance)}</div><div class="muted small">Cash on hand ${formatPhp(cashOnHand)}</div></div>
      <div class="card"><div class="stat-label">Cloud Proofs</div><div class="stat-val mono">${cloudCount}</div><div class="muted small">Cloudinary verified</div></div>
    </div>

    <div class="grid-2" style="margin-bottom:20px;align-items:start;">
      <div class="card stack">
        <div class="row-between"><strong>Cash-In vs Cash-Out</strong><span class="muted small">Net = Gross - Expenses - Releases</span></div>
        <div class="bar-chart">
          <div class="bar-row"><span>Cash In</span><div class="bar-track"><div class="bar-fill" style="width:${Math.round((grossCollected / maxFlow) * 100)}%;"></div></div><strong class="mono" style="text-align:right;">${formatPhp(grossCollected)}</strong></div>
          <div class="bar-row"><span>Expenses</span><div class="bar-track"><div class="bar-fill out" style="width:${Math.round((totalExpenses / maxFlow) * 100)}%;"></div></div><strong class="mono" style="text-align:right;">${formatPhp(totalExpenses)}</strong></div>
          <div class="bar-row"><span>Disbursements</span><div class="bar-track"><div class="bar-fill out" style="width:${Math.round((totalDisb / maxFlow) * 100)}%;"></div></div><strong class="mono" style="text-align:right;">${formatPhp(totalDisb)}</strong></div>
        </div>
      </div>

      <div class="card stack">
        <div class="row-between"><strong>Top Categories &amp; Purposes</strong><span class="muted small">${esc(state.orgConfig?.IdentityPolicy?.Label || "Student No.")} Policy Active</span></div>
        ${topCats.length ? `<div class="bar-chart">
          ${topCats.map(([label, val]) => `<div class="bar-row"><span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">${esc(label)}</span><div class="bar-track"><div class="bar-fill" style="width:${Math.round((val / Math.max(1, topCats[0][1])) * 100)}%;"></div></div><strong class="mono" style="text-align:right;">${formatPhp(val)}</strong></div>`).join("")}
        </div>` : `<div class="muted small">Record multi-item or single receipts to see category breakdowns.</div>`}
      </div>
    </div>

    <div class="row-between" style="margin-bottom:12px;">
      <h2 style="margin:0;font-size:18px;">Collection Folders</h2>
      ${!room?.IsArchived ? `<button type="button" class="btn btn-primary btn-sm" id="home-new-folder"><span class="material-symbols-rounded">create_new_folder</span><span>New Folder</span></button>` : `<span class="pill warn">Room Archived (Read-Only)</span>`}
    </div>

    ${mainFolders.length === 0 ? `<div class="card muted">No collection folders yet. Click <strong>New Folder</strong> (e.g., BSIT 3A or Org Fee) to start issuing signed QR receipts.</div>` : `
      <div class="folders-grid">
        ${mainFolders.map((sec) => {
          const subs = roomSecs.filter((x) => x.ParentSectionId === sec.Id && !x.IsArchived).length;
          const recs = roomPays.filter((p) => p.SectionId === sec.Id).length;
          return `
            <div class="card folder-card" data-open-sec="${sec.Id}">
              <span class="material-symbols-rounded" style="font-size:32px;color:var(--primary);">folder</span>
              <div style="flex:1;min-width:0;">
                <div style="font-weight:700;font-size:16px;">${esc(sec.Name)}</div>
                <div class="muted small" style="white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${esc(sec.Description || "Collection folder")}</div>
                <div class="small" style="color:var(--accent);font-weight:600;margin-top:4px;">${subs} subfolders · ${recs} receipts</div>
              </div>
              <span class="material-symbols-rounded muted">chevron_right</span>
            </div>`;
        }).join("")}
      </div>`}
  `;

  updateClockDom();
  clockInterval = setInterval(updateClockDom, 1000);

  document.getElementById("clock-toggle")?.addEventListener("click", () => {
    state.use24h = !state.use24h;
    localStorage.setItem("pt_web_24h", state.use24h ? "1" : "0");
    updateClockDom();
  });
  document.getElementById("home-room-btn")?.addEventListener("click", () => openRoomSwitcherModal());
  document.getElementById("home-new-folder")?.addEventListener("click", () => openFolderModal(room.Id, null));
  document.getElementById("qa-scan")?.addEventListener("click", () => goNav("scan"));
  document.getElementById("qa-cash")?.addEventListener("click", () => goNav("cash"));
  document.getElementById("qa-tracker")?.addEventListener("click", () => goNav("tracker"));
  document.getElementById("qa-pay")?.addEventListener("click", () => {
    if (roomSecs.length === 0) openFolderModal(room.Id, null);
    else if (roomSecs.length === 1) openPaymentModal(room, roomSecs[0]);
    else goNav("ledger");
  });
  document.getElementById("qa-disb")?.addEventListener("click", () => {
    if (roomSecs.length === 0) openFolderModal(room.Id, null);
    else openDisbursementModal(room, roomSecs[0]);
  });
  document.getElementById("qa-exp")?.addEventListener("click", () => {
    if (roomSecs.length === 0) openFolderModal(room.Id, null);
    else openExpenseModal(room, roomSecs[0]);
  });
  main.querySelectorAll("[data-open-sec]").forEach((el) => {
    el.addEventListener("click", () => goNav("ledger", el.getAttribute("data-open-sec")));
  });
}

function renderLedger(main, room) {
  const roomSecs = state.cash.sections.filter((s) => s.RoomId === room.Id && !s.ParentSectionId);
  const q = state.searchText.trim().toLowerCase();
  const filtered = roomSecs.filter((s) => !q || s.Name.toLowerCase().includes(q) || (s.Description || "").toLowerCase().includes(q));

  main.innerHTML = `
    <div class="topbar">
      <div>
        <h2 style="margin:0;">Ledger Folders</h2>
        <div class="muted small">${esc(room.Name)}</div>
      </div>
      ${!room.IsArchived ? `<button type="button" class="btn btn-primary" id="ledger-new-folder"><span class="material-symbols-rounded">create_new_folder</span><span>New Folder</span></button>` : `<span class="pill warn">Archived</span>`}
    </div>

    <div class="input-box" style="margin-bottom:16px;max-width:440px;">
      <span class="material-symbols-rounded">search</span>
      <input type="search" id="ledger-search" placeholder="Search folders..." value="${esc(state.searchText)}" />
    </div>

    <div class="folders-grid">
      ${filtered.map((sec) => {
        const fin = calcFolderFinancials(sec, state.cash.sections.filter((s) => s.RoomId === room.Id), state.cash.payments.filter((p) => p.RoomId === room.Id), state.cash.expenses.filter((e) => e.RoomId === room.Id), state.cash.disbursements.filter((d) => d.RoomId === room.Id));
        return `
          <div class="card folder-card" data-sec="${sec.Id}">
            <span class="material-symbols-rounded" style="font-size:32px;color:var(--primary);">folder</span>
            <div style="flex:1;">
              <div style="font-weight:700;font-size:16px;">${esc(sec.Name)}</div>
              <div class="muted small">${esc(sec.Description || "Collection ledger")}</div>
              <div class="mono small" style="color:var(--accent);font-weight:700;margin-top:4px;">Net ${formatPhp(fin.net)}</div>
            </div>
            <span class="material-symbols-rounded muted">chevron_right</span>
          </div>`;
      }).join("") || `<div class="card muted">No matching folders.</div>`}
    </div>
  `;

  document.getElementById("ledger-new-folder")?.addEventListener("click", () => openFolderModal(room.Id, null));
  document.getElementById("ledger-search")?.addEventListener("input", (e) => {
    state.searchText = e.target.value;
    renderLedger(main, room);
    const el = document.getElementById("ledger-search");
    if (el) { el.focus(); el.setSelectionRange(el.value.length, el.value.length); }
  });
  main.querySelectorAll("[data-sec]").forEach((el) => {
    el.addEventListener("click", () => goNav("ledger", el.getAttribute("data-sec")));
  });
}

function renderFolderDetail(main, room, sectionId) {
  const sec = state.cash.sections.find((s) => s.Id === sectionId);
  if (!sec) { goNav("ledger"); return; }

  const isReadOnly = !!(room.IsArchived || sec.IsArchived);
  const roomSecs = state.cash.sections.filter((s) => s.RoomId === room.Id);
  const roomPays = state.cash.payments.filter((p) => p.RoomId === room.Id);
  const roomExps = state.cash.expenses.filter((e) => e.RoomId === room.Id);
  const roomDisbs = state.cash.disbursements.filter((d) => d.RoomId === room.Id);
  const fin = calcFolderFinancials(sec, roomSecs, roomPays, roomExps, roomDisbs);

  const parent = sec.ParentSectionId ? roomSecs.find((s) => s.Id === sec.ParentSectionId) : null;
  const subfolders = !sec.ParentSectionId ? roomSecs.filter((s) => s.ParentSectionId === sec.Id) : [];
  const activeSubs = subfolders.filter((s) => !s.IsArchived);
  const archivedSubs = subfolders.filter((s) => s.IsArchived);

  const secPays = roomPays.filter((p) => p.SectionId === sec.Id).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt));
  const secExps = roomExps.filter((e) => e.SectionId === sec.Id).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt));
  const secDisbs = roomDisbs.filter((d) => d.SectionId === sec.Id).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt));
  const secRoster = state.cash.roster.filter((r) => r.SectionId === sec.Id).sort((a, b) => (a.LastName || "").localeCompare(b.LastName || ""));
  const idLabel = state.orgConfig?.IdentityPolicy?.Label || "Student No.";

  const q = state.searchText.trim().toLowerCase();
  const filteredPays = secPays.filter((p) => {
    const stName = p.Status === 2 ? "Voided" : p.Status === 1 ? "Partial" : "Paid";
    if (state.statusFilter !== "All" && stName !== state.statusFilter) return false;
    return !q || `${p.FirstName} ${p.LastName}`.toLowerCase().includes(q) || (p.ReceiptNo || "").toLowerCase().includes(q) || (p.StudentNumber || "").toLowerCase().includes(q) || (p.Purpose || "").toLowerCase().includes(q);
  });

  const targetFee = Number(sec.TargetFeeAmount || 0);
  const rosterStatus = secRoster.map((st) => {
    const paidSum = secPays
      .filter((p) => p.Status !== 2 && (
        (st.StudentNumber && p.StudentNumber && st.StudentNumber === p.StudentNumber) ||
        (`${p.FirstName} ${p.LastName}`.trim().toLowerCase() === `${st.FirstName} ${st.LastName}`.trim().toLowerCase())
      ))
      .reduce((s, p) => s + Number(p.Amount || 0), 0);
    const hasAny = paidSum > 0;
    const balance = targetFee > 0 ? Math.max(0, targetFee - paidSum) : 0;
    const status = !hasAny ? "Unpaid" : (targetFee > 0 && balance > 0 ? "Partial" : "Paid");
    return { st, status, paidSum, balance };
  }).filter((row) => !state.unpaidOnly || row.status !== "Paid");

  const targetExpected = Math.max(1, secRoster.length * targetFee);
  const targetPct = targetFee > 0 && secRoster.length > 0
    ? Math.min(100, Math.round((fin.gross / targetExpected) * 100))
    : 0;

  const fabLabel = state.folderTab === "expenses"
    ? "Add Expense"
    : state.folderTab === "disbursements"
      ? "Release Cash"
      : state.folderTab === "roster"
        ? "Add Student"
        : "New Payment";

  main.innerHTML = `
    <div class="topbar">
      <div class="row-gap">
        <button type="button" class="btn btn-secondary btn-icon" id="btn-back-folder">
          <span class="material-symbols-rounded">arrow_back</span>
        </button>
        <div>
          <div class="muted small">${parent ? `Ledger &gt; ${esc(parent.Name)} &gt; ` : "Ledger &gt; "}${esc(sec.Name)}</div>
          <h2 style="margin:0;">${esc(sec.Name)}${sec.IsArchived ? `<span class="pill warn" style="margin-left:8px;vertical-align:middle;">Archived (Read-Only)</span>` : ""}</h2>
        </div>
      </div>
      <div class="row-gap">
        ${sec.ParentSectionId && !room.IsArchived ? (sec.IsArchived ? `
          <button type="button" class="btn btn-primary" id="btn-restore-sub"><span class="material-symbols-rounded">unarchive</span><span>Restore</span></button>
        ` : `
          <button type="button" class="btn btn-secondary" id="btn-edit-sub"><span class="material-symbols-rounded">edit</span><span>Edit</span></button>
          <button type="button" class="btn btn-danger" id="btn-archive-sub"><span class="material-symbols-rounded">archive</span><span>Archive</span></button>
        `) : ""}
        <button type="button" class="btn btn-secondary" id="btn-period-close"><span class="material-symbols-rounded">rule</span><span>Period Close</span></button>
        <button type="button" class="btn btn-secondary" id="btn-export-xlsx"><span class="material-symbols-rounded">table_view</span><span>Export Excel</span></button>
        ${!isReadOnly ? `<button type="button" class="btn btn-accent" id="btn-folder-fab"><span class="material-symbols-rounded">add</span><span>${fabLabel}</span></button>` : ""}
      </div>
    </div>

    ${sec.ParentSectionId ? `
      <div class="card row-between" style="margin-bottom:14px;padding:14px 18px;">
        <div>
          <div style="font-weight:600;">Merge gross collected into parent folder</div>
          <div class="muted small">Single-level subfolder rule: subfolders cannot contain nested subfolders.</div>
        </div>
        <label class="row-gap" style="cursor:pointer;">
          <input type="checkbox" id="chk-merge-parent" ${sec.MergeGrossToParent ? "checked" : ""} ${isReadOnly ? "disabled" : ""} />
          <span class="small" style="font-weight:600;">Merge</span>
        </label>
      </div>` : ""}

    <div class="hero-card" style="margin-bottom:16px;">
      <div class="financial-grid" style="grid-template-columns:repeat(auto-fit,minmax(140px,1fr));">
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Gross Collected</div><div class="mono" style="font-size:21px;font-weight:700;">${formatPhp(fin.gross)}</div></div>
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Expenses</div><div class="mono" style="font-size:21px;font-weight:700;">${formatPhp(fin.expenses)}</div></div>
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Disbursements</div><div class="mono" style="font-size:21px;font-weight:700;">${formatPhp(fin.disbursements)}</div></div>
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Net Balance</div><div class="mono" style="font-size:21px;font-weight:700;color:#34d399;">${formatPhp(fin.net)}</div></div>
      </div>
      ${fin.mergedCount > 0 ? `<div class="small" style="opacity:0.85;">Includes ${formatPhp(fin.mergedGross)} from ${fin.mergedCount} merged subfolder(s).</div>` : ""}
      ${targetFee > 0 ? `
        <div style="margin-top:8px;">
          <div class="row-between small"><span>Target Fee: ${formatPhp(targetFee)} / student</span><span class="mono">${targetPct}%</span></div>
          <div class="progress-track"><div class="progress-fill" style="width:${targetPct}%;"></div></div>
        </div>` : ""}
    </div>

    ${!sec.ParentSectionId ? `
      <div class="card" style="margin-bottom:16px;padding:14px 18px;">
        <div class="row-between" style="margin-bottom:${activeSubs.length ? "10px" : "0"};">
          <strong>Subfolders (${activeSubs.length})</strong>
          ${!room.IsArchived ? `<button type="button" class="btn btn-secondary btn-sm" id="btn-add-sub">Add Subfolder</button>` : ""}
        </div>
        <div class="chips-row">
          ${activeSubs.map((sub) => `<button type="button" class="chip-btn" data-sub="${sub.Id}">${esc(sub.Name)}</button>`).join("")}
        </div>
        ${archivedSubs.length ? `
          <details style="margin-top:10px;">
            <summary class="small muted" style="cursor:pointer;">Archived Subfolders (${archivedSubs.length})</summary>
            <div class="chips-row" style="margin-top:8px;">
              ${archivedSubs.map((sub) => `<button type="button" class="chip-btn" data-sub="${sub.Id}" style="opacity:0.75;">${esc(sub.Name)} (Archived)</button>`).join("")}
            </div>
          </details>` : ""}
      </div>` : ""}

    <div class="row-between" style="margin-bottom:14px;">
      <div class="segmented-track" style="display:grid;grid-template-columns:repeat(4,minmax(90px,1fr));max-width:100%;">
        <button type="button" class="seg-btn ${state.folderTab === "payments" ? "active" : ""}" data-ftab="payments">Payments (${secPays.length})</button>
        <button type="button" class="seg-btn ${state.folderTab === "expenses" ? "active" : ""}" data-ftab="expenses">Expenses (${secExps.length})</button>
        <button type="button" class="seg-btn ${state.folderTab === "disbursements" ? "active" : ""}" data-ftab="disbursements">Releases (${secDisbs.length})</button>
        <button type="button" class="seg-btn ${state.folderTab === "roster" ? "active" : ""}" data-ftab="roster">Roster (${secRoster.length})</button>
      </div>
      <div class="input-box" style="min-width:240px;">
        <span class="material-symbols-rounded">search</span>
        <input type="search" id="folder-search" placeholder="Search name, receipt #, ID..." value="${esc(state.searchText)}" />
      </div>
    </div>

    ${state.folderTab === "payments" ? `
      <div class="chips-row" style="margin-bottom:12px;">
        ${["All", "Paid", "Partial", "Voided"].map((f) => `<button type="button" class="chip-btn ${state.statusFilter === f ? "active" : ""}" data-sfilt="${f}">${f}</button>`).join("")}
      </div>
      <div class="card">
        <div class="table-wrap">
          <table>
            <thead><tr><th>Student</th><th>Receipt No.</th><th>Items / Purpose</th><th>Amount</th><th>Mode</th><th>Status</th><th>Date</th><th>QR</th></tr></thead>
            <tbody>
              ${filteredPays.map((p) => {
                const stText = p.Status === 2 ? "Voided" : p.Status === 1 ? "Partial" : "Paid";
                const cls = p.Status === 2 ? "bad" : p.Status === 1 ? "warn" : "ok";
                const itemCount = Array.isArray(p.Items) ? p.Items.length : 0;
                return `<tr class="clickable" data-pay-id="${p.Id}">
                  <td><strong>${esc(`${p.FirstName} ${p.LastName}`)}</strong><div class="muted small">${esc(p.StudentNumber || "—")}</div></td>
                  <td class="mono">${esc(p.ReceiptNo)}${p.BatchId ? `<div class="muted small">Split Batch</div>` : ""}</td>
                  <td>${esc(p.Purpose || "—")}${itemCount > 1 ? `<div class="muted small">${itemCount} line items</div>` : ""}</td>
                  <td class="mono"><strong>${formatPhp(p.Amount)}</strong></td>
                  <td>${esc(p.PaymentMode)}</td>
                  <td><span class="pill ${cls}">${stText}</span></td>
                  <td class="mono small">${esc(ticksToDateStr(p.CreatedAt))}</td>
                  <td><button type="button" class="btn btn-secondary btn-sm" data-open-qr="${p.Id}"><span class="material-symbols-rounded" style="font-size:16px;">qr_code_2</span><span>QR</span></button></td>
                </tr>`;
              }).join("") || `<tr><td colspan="8" class="muted">No receipts found in this folder.</td></tr>`}
            </tbody>
          </table>
        </div>
      </div>` : ""}

    ${state.folderTab === "expenses" ? `
      <div class="card">
        <div class="table-wrap">
          <table>
            <thead><tr><th>Title</th><th>Category</th><th>Amount</th><th>Cash Drawer</th><th>Status</th><th>Action</th></tr></thead>
            <tbody>
              ${secExps.map((e) => `
                <tr>
                  <td><strong>${esc(e.Title)}</strong><div class="muted small">${esc(e.Notes)}</div></td>
                  <td>${esc(e.Category)}</td>
                  <td class="mono"><strong>${formatPhp(e.Amount)}</strong></td>
                  <td>${e.PaidFromCash ? "Cash on Hand" : "Online / Non-cash"}</td>
                  <td><span class="pill ${e.Status === 1 ? "bad" : "ok"}">${e.Status === 1 ? "Voided" : "Active"}</span></td>
                  <td>${e.Status !== 1 && !isReadOnly ? `<button type="button" class="btn btn-danger btn-sm" data-void-exp="${e.Id}">Void</button>` : "—"}</td>
                </tr>`).join("") || `<tr><td colspan="6" class="muted">No expenses recorded.</td></tr>`}
            </tbody>
          </table>
        </div>
      </div>` : ""}

    ${state.folderTab === "disbursements" ? `
      <div class="card">
        <div class="table-wrap">
          <table>
            <thead><tr><th>Payee</th><th>Type</th><th>Reason</th><th>Amount</th><th>Mode</th><th>Status</th><th>Action</th></tr></thead>
            <tbody>
              ${secDisbs.map((d) => `
                <tr>
                  <td><strong>${esc(d.PayeeName)}</strong><div class="muted small mono">${esc(d.PayeeStudentIdentity || "")}</div></td>
                  <td><span class="pill">${esc(d.Type)}</span></td>
                  <td>${esc(d.Reason || "—")}${d.LinkedReceiptNo ? `<div class="muted small mono">Ref: ${esc(d.LinkedReceiptNo)}</div>` : ""}</td>
                  <td class="mono"><strong>${formatPhp(d.Amount)}</strong></td>
                  <td>${esc(d.PaymentMode || "Cash")}</td>
                  <td><span class="pill ${d.Status === 1 ? "bad" : "ok"}">${d.Status === 1 ? "Voided" : "Released"}</span></td>
                  <td>${d.Status !== 1 && !isReadOnly ? `<button type="button" class="btn btn-danger btn-sm" data-void-disb="${d.Id}">Void</button>` : "—"}</td>
                </tr>`).join("") || `<tr><td colspan="7" class="muted">No cash disbursements / refunds recorded yet.</td></tr>`}
            </tbody>
          </table>
        </div>
      </div>` : ""}

    ${state.folderTab === "roster" ? `
      <div class="stack">
        <div class="row-gap">
          <button type="button" class="chip-btn ${state.unpaidOnly ? "active" : ""}" id="btn-toggle-unpaid">Who Still Owes</button>
          <button type="button" class="btn btn-secondary btn-sm" id="btn-copy-unpaid">Copy Unpaid List</button>
          ${!isReadOnly ? `<button type="button" class="btn btn-secondary btn-sm" id="btn-bulk-roster">Bulk Roster CSV Import</button>` : ""}
        </div>
        <div class="card">
          <div class="table-wrap">
            <table>
              <thead><tr><th>Student Name</th><th>${esc(idLabel)}</th><th>Paid / Balance</th><th>Status</th><th>Quick Action</th></tr></thead>
              <tbody>
                ${rosterStatus.map(({ st, status, paidSum, balance }) => `
                  <tr>
                    <td><strong>${esc(`${st.FirstName} ${st.LastName}`)}</strong></td>
                    <td class="mono">${esc(st.StudentNumber || "—")}</td>
                    <td class="mono small">${formatPhp(paidSum)}${targetFee > 0 && balance > 0 ? ` <span class="muted">(Bal ${formatPhp(balance)})</span>` : ""}</td>
                    <td><span class="pill ${status === "Paid" ? "ok" : status === "Partial" ? "warn" : "bad"}">${status}</span></td>
                    <td>${!isReadOnly ? `<button type="button" class="btn btn-primary btn-sm" data-pay-student="${st.Id}">Record Payment</button>` : "—"}</td>
                  </tr>`).join("") || `<tr><td colspan="5" class="muted">${state.unpaidOnly ? "Everyone on the roster has paid!" : "No students added to roster yet."}</td></tr>`}
              </tbody>
            </table>
          </div>
        </div>
      </div>` : ""}
  `;

  document.getElementById("btn-back-folder")?.addEventListener("click", () => {
    if (parent) goNav("ledger", parent.Id);
    else goNav("ledger", null);
  });
  document.getElementById("btn-edit-sub")?.addEventListener("click", () => openEditFolderModal(room, sec));
  document.getElementById("btn-archive-sub")?.addEventListener("click", () => openArchiveSubfolderModal(room, sec, parent));
  document.getElementById("btn-restore-sub")?.addEventListener("click", async () => {
    sec.IsArchived = false;
    sec.ArchivedReason = null;
    sec.UpdatedAt = nowTicksPair().num;
    await saveWorkspaceItem("sections", sec);
    await addAudit(room.Id, sec.Id, sec.Name, null, "FOLDER_RESTORED", `Restored subfolder "${sec.Name}".`);
    await appendChangeLog({ entityType: "Folder", entityId: sec.Id, operation: "Update", beforeObj: { IsArchived: true }, afterObj: { IsArchived: false }, changedFields: ["IsArchived"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    renderFolderDetail(main, room, sectionId);
  });
  document.getElementById("btn-add-sub")?.addEventListener("click", () => openFolderModal(room.Id, sec.Id));
  document.getElementById("btn-period-close")?.addEventListener("click", () => openReconciliationModal(room, sec, fin));
  main.querySelectorAll("[data-sub]").forEach((el) => el.addEventListener("click", () => goNav("ledger", el.getAttribute("data-sub"))));
  main.querySelectorAll("[data-ftab]").forEach((el) => el.addEventListener("click", () => { state.folderTab = el.getAttribute("data-ftab"); renderFolderDetail(main, room, sectionId); }));
  main.querySelectorAll("[data-sfilt]").forEach((el) => el.addEventListener("click", () => { state.statusFilter = el.getAttribute("data-sfilt"); renderFolderDetail(main, room, sectionId); }));
  document.getElementById("folder-search")?.addEventListener("input", (e) => {
    state.searchText = e.target.value;
    renderFolderDetail(main, room, sectionId);
    const el = document.getElementById("folder-search");
    if (el) { el.focus(); el.setSelectionRange(el.value.length, el.value.length); }
  });
  document.getElementById("chk-merge-parent")?.addEventListener("change", async (e) => {
    const before = { MergeGrossToParent: sec.MergeGrossToParent };
    sec.MergeGrossToParent = e.target.checked;
    sec.UpdatedAt = nowTicksPair().num;
    await saveWorkspaceItem("sections", sec);
    await addAudit(room.Id, sec.Id, sec.Name, null, "FOLDER_MERGE_UPDATED", `MergeGrossToParent set to ${sec.MergeGrossToParent}.`);
    await appendChangeLog({ entityType: "Folder", entityId: sec.Id, operation: "Update", beforeObj: before, afterObj: { MergeGrossToParent: sec.MergeGrossToParent }, changedFields: ["MergeGrossToParent"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    renderFolderDetail(main, room, sectionId);
  });
  document.getElementById("btn-export-xlsx")?.addEventListener("click", async () => {
    const file = await exportSectionWorkbook(sec, roomSecs, roomPays, roomExps, state.cash.turnovers.filter((t) => t.RoomId === room.Id), state.cash.audits.filter((a) => a.RoomId === room.Id), roomDisbs);
    await addAudit(room.Id, sec.Id, sec.Name, null, "EXCEL_EXPORTED", `Exported ${file}`);
    await appendChangeLog({ entityType: "Export", entityId: sec.Id, operation: "Read", afterObj: { File: file, Folder: sec.Name }, changedFields: ["ExcelExport"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    alert(`Downloaded ${file}`);
  });
  document.getElementById("btn-folder-fab")?.addEventListener("click", () => {
    if (state.folderTab === "expenses") openExpenseModal(room, sec);
    else if (state.folderTab === "disbursements") openDisbursementModal(room, sec);
    else if (state.folderTab === "roster") openRosterStudentModal(room, sec);
    else openPaymentModal(room, sec);
  });
  main.querySelectorAll("[data-pay-id]").forEach((row) => {
    row.addEventListener("click", () => {
      const p = secPays.find((x) => x.Id === row.getAttribute("data-pay-id"));
      if (p) openReceiptModal(room, sec, p);
    });
  });
  main.querySelectorAll("[data-open-qr]").forEach((btn) => {
    btn.addEventListener("click", (e) => {
      e.stopPropagation();
      const p = secPays.find((x) => x.Id === btn.getAttribute("data-open-qr"));
      if (p) openReceiptModal(room, sec, p);
    });
  });
  main.querySelectorAll("[data-void-exp]").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const exp = secExps.find((x) => x.Id === btn.getAttribute("data-void-exp"));
      const reason = prompt(`Mandatory void reason for "${exp.Title}":`);
      if (!reason || reason.trim().length < 3) return;
      const before = { Status: exp.Status, VoidReason: exp.VoidReason || "" };
      exp.Status = 1;
      exp.VoidReason = reason.trim();
      exp.VoidedAt = nowTicksPair().num;
      await saveWorkspaceItem("expenses", exp);
      await addAudit(room.Id, sec.Id, sec.Name, null, "EXPENSE_VOIDED", `Voided expense ${exp.Title} (${formatPhp(exp.Amount)}): ${reason}`);
      await appendChangeLog({ entityType: "Expense", entityId: exp.Id, operation: "Update", beforeObj: before, afterObj: { Status: 1, VoidReason: exp.VoidReason, Amount: exp.Amount }, changedFields: ["Status", "VoidReason"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
      await reloadData();
      renderFolderDetail(main, room, sectionId);
    });
  });
  main.querySelectorAll("[data-void-disb]").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const disb = secDisbs.find((x) => x.Id === btn.getAttribute("data-void-disb"));
      const reason = prompt(`Mandatory void reason for release to "${disb.PayeeName}":`);
      if (!reason || reason.trim().length < 3) return;
      const before = { Status: disb.Status, VoidReason: disb.VoidReason || "" };
      disb.Status = 1;
      disb.VoidReason = reason.trim();
      disb.VoidedAt = nowTicksPair().num;
      await saveWorkspaceItem("disbursements", disb);
      await addAudit(room.Id, sec.Id, sec.Name, null, "DISBURSEMENT_VOIDED", `Voided ${disb.Type} to ${disb.PayeeName} (${formatPhp(disb.Amount)}): ${reason}`);
      await appendChangeLog({ entityType: "Disbursement", entityId: disb.Id, operation: "Update", beforeObj: before, afterObj: { Status: 1, VoidReason: disb.VoidReason, Amount: disb.Amount }, changedFields: ["Status", "VoidReason"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
      await reloadData();
      renderFolderDetail(main, room, sectionId);
    });
  });
  document.getElementById("btn-toggle-unpaid")?.addEventListener("click", () => {
    state.unpaidOnly = !state.unpaidOnly;
    renderFolderDetail(main, room, sectionId);
  });
  document.getElementById("btn-copy-unpaid")?.addEventListener("click", async () => {
    const unpaid = rosterStatus.filter((r) => r.status !== "Paid").map((r) => `- ${r.st.FirstName} ${r.st.LastName}${r.st.StudentNumber ? ` (${r.st.StudentNumber})` : ""} [${r.status}${r.balance > 0 ? ` · Bal ${formatPhp(r.balance)}` : ""}]`);
    const txt = unpaid.length ? `Unpaid List — ${sec.Name}\n` + unpaid.join("\n") : "Everyone on the roster has paid!";
    await navigator.clipboard.writeText(txt);
    alert(`Copied ${unpaid.length} unpaid student(s) to clipboard.`);
  });
  document.getElementById("btn-bulk-roster")?.addEventListener("click", () => openBulkRosterModal(room, sec));
  main.querySelectorAll("[data-pay-student]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const st = secRoster.find((x) => x.Id === btn.getAttribute("data-pay-student"));
      if (st) openPaymentModal(room, sec, st);
    });
  });
}

function findDuplicatePayment(secPays, sectionId, normSn, firstName, lastName, purpose, targetFee) {
  const key = buildStudentIdentityKey(sectionId, normSn, firstName, lastName, purpose, targetFee);
  const existing = secPays.find((p) => p.Status !== 2 && p.StudentIdentityKey === key);
  if (!existing) return { hasDuplicate: false };
  return { hasDuplicate: true, isPartial: existing.Status === 1 && Number(existing.RemainingBalance) > 0, existing };
}

/* ---------- Modals: Folder, Payment, Receipt, Expense, Roster ---------- */
function openFolderModal(roomId, parentSectionId) {
  showModal(`
    <h3 style="margin-top:0;">${parentSectionId ? "Create Subfolder" : "Create Collection Folder"}</h3>
    <form id="mdl-folder-form" class="stack">
      <div class="field"><label class="field-label">Folder Name</label><div class="input-box"><input type="text" id="mf-name" placeholder="e.g., BSIT 3A or Semester Fee" required /></div></div>
      <div class="field"><label class="field-label">Description</label><div class="input-box"><input type="text" id="mf-desc" placeholder="Optional description" /></div></div>
      <div class="field"><label class="field-label">Target Fee per Student (PHP, 0 = flexible)</label><div class="input-box"><input type="number" id="mf-fee" step="0.01" min="0" value="0" /></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mf-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Create Folder</button>
      </div>
    </form>
  `);
  document.getElementById("mf-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-folder-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const ticks = nowTicksPair();
    const sec = {
      Id: crypto.randomUUID(),
      CreatedAt: ticks.num,
      UpdatedAt: ticks.num,
      SyncState: 0,
      IsDeleted: false,
      IsArchived: false,
      RoomId: roomId,
      ParentSectionId: parentSectionId,
      Name: document.getElementById("mf-name").value.trim(),
      Description: document.getElementById("mf-desc").value.trim(),
      TargetFeeAmount: Number(document.getElementById("mf-fee").value || 0),
      DueDate: null,
      MergeGrossToParent: false
    };
    await saveWorkspaceItem("sections", sec);
    await addAudit(roomId, sec.Id, sec.Name, null, "FOLDER_CREATED", `Created ${parentSectionId ? "subfolder" : "folder"} "${sec.Name}".`);
    await appendChangeLog({ entityType: "Folder", entityId: sec.Id, operation: "Create", afterObj: { Name: sec.Name, TargetFeeAmount: sec.TargetFeeAmount }, changedFields: ["Name", "TargetFeeAmount"], actorName: actorMeta().name, actorRole: "Owner", roomId });
    await reloadData();
    closeModal();
    goNav("ledger", sec.Id);
  });
}

function openEditFolderModal(room, sec) {
  showModal(`
    <h3 style="margin-top:0;">Edit ${sec.ParentSectionId ? "Subfolder" : "Folder"}</h3>
    <form id="mdl-edit-folder-form" class="stack">
      <div class="field"><label class="field-label">Folder Name</label><div class="input-box"><input type="text" id="mef-name" value="${esc(sec.Name || "")}" required /></div></div>
      <div class="field"><label class="field-label">Description</label><div class="input-box"><input type="text" id="mef-desc" value="${esc(sec.Description || "")}" placeholder="Optional description" /></div></div>
      <div class="field"><label class="field-label">Target Fee per Student (PHP, 0 = flexible)</label><div class="input-box"><input type="number" id="mef-fee" step="0.01" min="0" value="${Number(sec.TargetFeeAmount || 0)}" /></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mef-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Save Changes</button>
      </div>
    </form>
  `);
  document.getElementById("mef-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-edit-folder-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const before = { Name: sec.Name, Description: sec.Description || "", TargetFeeAmount: Number(sec.TargetFeeAmount || 0) };
    const nextName = document.getElementById("mef-name").value.trim();
    if (!nextName) return;
    sec.Name = nextName;
    sec.Description = document.getElementById("mef-desc").value.trim();
    sec.TargetFeeAmount = Number(document.getElementById("mef-fee").value || 0);
    sec.UpdatedAt = nowTicksPair().num;
    await saveWorkspaceItem("sections", sec);
    await addAudit(room.Id, sec.Id, sec.Name, null, "FOLDER_UPDATED", `Updated ${sec.ParentSectionId ? "subfolder" : "folder"} "${sec.Name}".`);
    await appendChangeLog({ entityType: "Folder", entityId: sec.Id, operation: "Update", beforeObj: before, afterObj: { Name: sec.Name, Description: sec.Description, TargetFeeAmount: sec.TargetFeeAmount }, changedFields: ["Name", "Description", "TargetFeeAmount"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
  });
}

function openArchiveSubfolderModal(room, sec, parent) {
  showModal(`
    <h3 style="margin-top:0;">Archive Subfolder "${esc(sec.Name)}"?</h3>
    <p class="muted small" style="margin-top:0;">Archiving hides this subfolder under <strong>Archived Subfolders</strong> and makes it read-only. All existing QR receipts, financial totals, and audit logs remain verifiable and intact (you can restore it anytime).</p>
    <form id="mdl-arch-sub-form" class="stack">
      <div class="field"><label class="field-label">Reason (Optional)</label><div class="input-box"><input type="text" id="mas-reason" placeholder="e.g., Collection ended or created by mistake" /></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mas-cancel">Cancel</button>
        <button type="submit" class="btn btn-danger">Archive Subfolder</button>
      </div>
    </form>
  `);
  document.getElementById("mas-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-arch-sub-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const reason = document.getElementById("mas-reason").value.trim();
    sec.IsArchived = true;
    sec.ArchivedReason = reason || null;
    sec.UpdatedAt = nowTicksPair().num;
    await saveWorkspaceItem("sections", sec);
    await addAudit(room.Id, sec.Id, sec.Name, null, "FOLDER_ARCHIVED", `Archived subfolder "${sec.Name}"${reason ? `: ${reason}` : ""}.`);
    await appendChangeLog({ entityType: "Folder", entityId: sec.Id, operation: "Update", beforeObj: { IsArchived: false }, afterObj: { IsArchived: true, ArchivedReason: sec.ArchivedReason }, changedFields: ["IsArchived", "ArchivedReason"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    goNav("ledger", parent ? parent.Id : null);
  });
}

function openPaymentModal(room, sec, prefillStudent = null) {
  const modes = getEnabledModes(room);
  const policy = state.orgConfig?.IdentityPolicy || DEFAULT_IDENTITY_POLICY;
  const idLabel = policy.Label || "Student No.";
  const categories = (state.orgConfig?.Categories || []).filter((c) => c.IsActive !== false);
  const targetFee = Number(sec.TargetFeeAmount || 0);
  const modesHtml = modes.map((m) => `<option value="${esc(m)}">${esc(m)}</option>`).join("");

  let isBulk = false;
  let uploadedProofUrl = null;
  let localProofDataUrl = null;
  const items = [];
  if (targetFee > 0) {
    items.push({ CategoryName: categories[0]?.Name || "Fees", ItemName: sec.Name, Quantity: 1, UnitPrice: targetFee, LineTotal: targetFee });
  }
  const bulkPlayers = [{ FirstName: prefillStudent?.FirstName || "", LastName: prefillStudent?.LastName || "", StudentNumber: prefillStudent?.StudentNumber || "" }];

  const catOptionsHtml = () => {
    const opts = categories.map((c) => `<option value="${esc(c.Name)}">${esc(c.Name)}</option>`);
    opts.push(`<option value="__custom">Custom Category</option>`);
    return opts.join("");
  };

  showModal(`
    <h3 style="margin-top:0;">Issue Signed QR Receipt</h3>
    <div class="row-between" style="margin-bottom:12px;">
      <span class="muted small">Folder: <strong>${esc(sec.Name)}</strong></span>
      <div class="segmented-track cols-2" style="width:240px;">
        <button type="button" class="seg-btn active" id="mp-tab-single">Single</button>
        <button type="button" class="seg-btn" id="mp-tab-bulk">Bulk Split</button>
      </div>
    </div>
    <form id="mdl-pay-form" class="stack" novalidate>
      <div id="mp-single-payer" class="stack">
        <div class="grid-2">
          <div class="field"><label class="field-label">First Name</label><div class="input-box"><input type="text" id="mp-fn" value="${esc(prefillStudent?.FirstName || "")}" /></div></div>
          <div class="field"><label class="field-label">Last Name</label><div class="input-box"><input type="text" id="mp-ln" value="${esc(prefillStudent?.LastName || "")}" /></div></div>
        </div>
        <div class="field">
          <label class="field-label">${esc(idLabel)} ${policy.Required ? "(Required)" : "(Optional)"}</label>
          <div class="input-box"><input type="text" id="mp-sn" placeholder="${esc(policy.Example || "Enter ID")}" value="${esc(prefillStudent?.StudentNumber || "")}" /></div>
        </div>
      </div>

      <div id="mp-bulk-box" class="stack hidden">
        <div class="field"><label class="field-label">Group / Batch Payer Name (Optional)</label><div class="input-box"><input type="text" id="mp-batch-payer" placeholder="e.g., Team Captain / Class Rep" /></div></div>
        <div id="mp-bulk-players" class="stack"></div>
        <button type="button" class="btn btn-secondary btn-sm" id="mp-add-player">+ Add Player / Student (Gets Own Unique QR)</button>
      </div>

      <div class="card" style="padding:12px;background:var(--surface);">
        <div class="row-between" style="margin-bottom:8px;">
          <strong class="small">Line Items Builder</strong>
          <span class="mono small" id="mp-items-total" style="font-weight:700;color:var(--accent);">Total: ${formatPhp(0)}</span>
        </div>
        <div class="item-builder-row">
          <div class="field"><label class="small muted">Category</label><div class="input-box"><select id="mp-cat">${catOptionsHtml()}</select></div></div>
          <div class="field"><label class="small muted">Item</label><div class="input-box"><select id="mp-item"></select></div></div>
          <div class="field"><label class="small muted">Qty</label><div class="input-box"><input type="number" id="mp-qty" min="1" value="1" /></div></div>
          <div class="field"><label class="small muted">Price</label><div class="input-box"><input type="number" id="mp-price" step="0.01" min="0" value="0" /></div></div>
          <button type="button" class="btn btn-secondary btn-sm" id="mp-add-item">Add</button>
        </div>
        <div id="mp-custom-item-row" class="hidden" style="margin-top:8px;">
          <div class="input-box"><input type="text" id="mp-custom-name" placeholder="Enter custom item / purpose name" /></div>
        </div>
        <div id="mp-items-list" style="margin-top:10px;"></div>
      </div>

      <div class="field">
        <label class="field-label">Payment Mode</label>
        <div class="input-box"><select id="mp-mode">${modesHtml}</select></div>
      </div>
      <div id="mp-online-box" class="stack hidden">
        <div class="field"><label class="field-label">Reference / Transaction ID</label><div class="input-box"><input type="text" id="mp-ref" placeholder="GCash / Maya / Bank ref #" /></div></div>
        <div class="field">
          <label class="field-label">Proof Screenshot (Uploads to Cloudinary)</label>
          <input type="file" id="mp-proof-file" accept="image/*" />
          <div id="mp-proof-status" class="small muted"></div>
        </div>
      </div>
      <div id="mp-err" class="error-banner hidden"></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mp-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary" id="mp-submit">Issue QR Receipt</button>
      </div>
    </form>
  `);

  const catSel = document.getElementById("mp-cat");
  const itemSel = document.getElementById("mp-item");
  const priceInp = document.getElementById("mp-price");
  const qtyInp = document.getElementById("mp-qty");
  const customRow = document.getElementById("mp-custom-item-row");

  function syncItemDropdown() {
    const catName = catSel.value;
    const cat = categories.find((c) => c.Name === catName);
    const catItems = (cat?.Items || []).filter((i) => i.IsActive !== false);
    const opts = catItems.map((i) => `<option value="${esc(i.Name)}" data-price="${Number(i.DefaultUnitPrice || 0)}">${esc(i.Name)} (${formatPhp(i.DefaultUnitPrice || 0)})</option>`);
    opts.push(`<option value="__custom" data-price="0">Custom / Free-text...</option>`);
    itemSel.innerHTML = opts.join("");
    const firstOpt = itemSel.selectedOptions[0];
    const isCust = itemSel.value === "__custom";
    customRow.classList.toggle("hidden", !isCust);
    if (!isCust && firstOpt) priceInp.value = Number(firstOpt.getAttribute("data-price") || 0).toFixed(2);
  }
  catSel.addEventListener("change", syncItemDropdown);
  itemSel.addEventListener("change", () => {
    const opt = itemSel.selectedOptions[0];
    const isCust = itemSel.value === "__custom";
    customRow.classList.toggle("hidden", !isCust);
    if (!isCust && opt) priceInp.value = Number(opt.getAttribute("data-price") || 0).toFixed(2);
  });
  syncItemDropdown();

  function renderItemsList() {
    const sum = items.reduce((s, x) => s + Number(x.LineTotal || 0), 0);
    const perPlayerLabel = isBulk ? ` (${formatPhp(sum)} x ${bulkPlayers.length} = ${formatPhp(sum * bulkPlayers.length)})` : "";
    document.getElementById("mp-items-total").textContent = `Receipt Total: ${formatPhp(sum)}${perPlayerLabel}`;
    document.getElementById("mp-items-list").innerHTML = items.length ? items.map((it, idx) => `
      <div class="row-between small" style="padding:4px 0;border-top:1px solid var(--outline);">
        <span><strong>${esc(it.ItemName)}</strong> <span class="muted">(${esc(it.CategoryName)}) x${it.Quantity}</span></span>
        <span class="row-gap">
          <span class="mono">${formatPhp(it.LineTotal)}</span>
          <button type="button" class="btn btn-secondary btn-sm" data-rm-item="${idx}" style="padding:2px 7px;">x</button>
        </span>
      </div>`).join("") : `<div class="muted small">No rows added yet — click Add above or pick an item and submit directly.</div>`;
    document.querySelectorAll("[data-rm-item]").forEach((b) => b.addEventListener("click", () => {
      items.splice(Number(b.getAttribute("data-rm-item")), 1);
      renderItemsList();
    }));
  }

  function buildItemFromPicker() {
    const catName = catSel.value === "__custom" ? "General" : catSel.value;
    const itemName = itemSel.value === "__custom" ? (document.getElementById("mp-custom-name").value.trim() || "Custom Payment") : itemSel.value;
    const qty = Math.max(1, Number(qtyInp.value || 1));
    const unitPrice = Number(priceInp.value || 0);
    if (unitPrice <= 0) return null;
    return { CategoryName: catName, ItemName: itemName, Quantity: qty, UnitPrice: unitPrice, LineTotal: qty * unitPrice };
  }

  document.getElementById("mp-add-item").addEventListener("click", () => {
    const built = buildItemFromPicker();
    if (!built) { alert("Enter a unit price greater than 0."); return; }
    items.push(built);
    renderItemsList();
  });

  function renderBulkPlayers() {
    document.getElementById("mp-bulk-players").innerHTML = bulkPlayers.map((pl, idx) => `
      <div class="bulk-player-card">
        <div class="row-between">
          <strong class="small">Player #${idx + 1}</strong>
          ${bulkPlayers.length > 1 ? `<button type="button" class="btn btn-danger btn-sm" data-rm-pl="${idx}" style="padding:2px 8px;">Remove</button>` : ""}
        </div>
        <div class="grid-2">
          <div class="input-box"><input type="text" placeholder="First Name" value="${esc(pl.FirstName)}" data-pl-fn="${idx}" /></div>
          <div class="input-box"><input type="text" placeholder="Last Name" value="${esc(pl.LastName)}" data-pl-ln="${idx}" /></div>
        </div>
        <div class="input-box"><input type="text" placeholder="${esc(idLabel)} (${esc(policy.Example || "optional")})" value="${esc(pl.StudentNumber)}" data-pl-sn="${idx}" /></div>
      </div>`).join("");
    document.querySelectorAll("[data-pl-fn]").forEach((i) => i.addEventListener("input", () => { bulkPlayers[Number(i.getAttribute("data-pl-fn"))].FirstName = i.value; }));
    document.querySelectorAll("[data-pl-ln]").forEach((i) => i.addEventListener("input", () => { bulkPlayers[Number(i.getAttribute("data-pl-ln"))].LastName = i.value; }));
    document.querySelectorAll("[data-pl-sn]").forEach((i) => i.addEventListener("input", () => { bulkPlayers[Number(i.getAttribute("data-pl-sn"))].StudentNumber = i.value; }));
    document.querySelectorAll("[data-rm-pl]").forEach((b) => b.addEventListener("click", () => {
      bulkPlayers.splice(Number(b.getAttribute("data-rm-pl")), 1);
      renderBulkPlayers();
      renderItemsList();
    }));
  }

  document.getElementById("mp-add-player").addEventListener("click", () => {
    bulkPlayers.push({ FirstName: "", LastName: "", StudentNumber: "" });
    renderBulkPlayers();
    renderItemsList();
  });

  document.getElementById("mp-tab-single").addEventListener("click", () => {
    isBulk = false;
    document.getElementById("mp-tab-single").classList.add("active");
    document.getElementById("mp-tab-bulk").classList.remove("active");
    document.getElementById("mp-single-payer").classList.remove("hidden");
    document.getElementById("mp-bulk-box").classList.add("hidden");
    document.getElementById("mp-submit").textContent = "Issue QR Receipt";
    renderItemsList();
  });
  document.getElementById("mp-tab-bulk").addEventListener("click", () => {
    isBulk = true;
    document.getElementById("mp-tab-bulk").classList.add("active");
    document.getElementById("mp-tab-single").classList.remove("active");
    document.getElementById("mp-single-payer").classList.add("hidden");
    document.getElementById("mp-bulk-box").classList.remove("hidden");
    document.getElementById("mp-submit").textContent = "Issue Split QR Receipts";
    renderBulkPlayers();
    renderItemsList();
  });

  renderItemsList();

  const modeSel = document.getElementById("mp-mode");
  const onlineBox = document.getElementById("mp-online-box");
  const toggleOnline = () => onlineBox.classList.toggle("hidden", modeSel.value.toLowerCase() === "cash");
  modeSel.addEventListener("change", toggleOnline);
  toggleOnline();

  document.getElementById("mp-proof-file").addEventListener("change", async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const stEl = document.getElementById("mp-proof-status");
    stEl.textContent = "Compressing & uploading proof photo to Cloudinary...";
    const { blob, dataUrl } = await compressImageFile(file);
    localProofDataUrl = dataUrl;
    uploadedProofUrl = await uploadProofToCloudinary(blob, room.Id);
    stEl.textContent = uploadedProofUrl ? `Uploaded to Cloudinary: ${uploadedProofUrl}` : "Saved locally (offline mode).";
  });

  document.getElementById("mp-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-pay-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const errEl = document.getElementById("mp-err");
    const submitBtn = document.getElementById("mp-submit");
    errEl.classList.add("hidden");
    const showPayErr = (msg) => {
      errEl.textContent = msg;
      errEl.classList.remove("hidden");
      errEl.scrollIntoView({ behavior: "smooth", block: "nearest" });
    };

    const workingItems = items.length ? [...items] : [buildItemFromPicker()].filter(Boolean);
    if (!workingItems.length) {
      showPayErr("Add at least one line item with price > 0."); return;
    }

    const amount = workingItems.reduce((s, x) => s + Number(x.LineTotal || 0), 0);
    const purpose = workingItems.map((x) => `${x.ItemName}${x.Quantity > 1 ? ` x${x.Quantity}` : ""}`).join(", ");
    const itemDupKey = workingItems.map((x) => `${x.CategoryName}:${x.ItemName}`).sort().join("+");
    const mode = modeSel.value;
    const refId = document.getElementById("mp-ref").value.trim();
    const hasProof = !!(uploadedProofUrl || localProofDataUrl);

    if (mode.toLowerCase() !== "cash") {
      if (room.RequireProofPhotoForOnline && !hasProof) {
        showPayErr("This room requires a proof screenshot for online payments."); return;
      }
      if (!refId && !hasProof) {
        showPayErr("For online payments, enter a Reference/Transaction ID or attach a Proof Image."); return;
      }
    }

    const payersToIssue = isBulk
      ? bulkPlayers.map((pl) => ({ fn: pl.FirstName.trim(), ln: pl.LastName.trim(), snRaw: pl.StudentNumber.trim() }))
      : [{ fn: document.getElementById("mp-fn").value.trim(), ln: document.getElementById("mp-ln").value.trim(), snRaw: document.getElementById("mp-sn").value.trim() }];

    const validatedPayers = [];
    for (const py of payersToIssue) {
      if (!py.fn || !py.ln) { showPayErr("First Name and Last Name are required for every payer."); return; }
      const snRes = validateIdentity(py.snRaw, policy);
      if (!snRes.valid) { showPayErr(snRes.error); return; }
      validatedPayers.push({ ...py, snNorm: snRes.normalized });
    }

    if (submitBtn) {
      submitBtn.disabled = true;
      submitBtn.textContent = "Issuing...";
    }

    try {
      const secret = (await getSecret(room.Id)) || randomHex(32);
      await setSecret(room.Id, secret);
      const ticks = nowTicksPair();
      const actor = actorMeta();
      const secPays = state.cash.payments.filter((p) => p.SectionId === sec.Id);
      const batchId = isBulk ? crypto.randomUUID() : null;
      const batchNo = isBulk ? generateBatchReceiptNo(room.ReceiptPrefix) : null;
      const issuedPayments = [];
      for (const vp of validatedPayers) {
        const dup = findDuplicatePayment(secPays, sec.Id, vp.snNorm, vp.fn, vp.ln, itemDupKey, 0);
        let overrideReason = null;
        if (dup.hasDuplicate) {
          const reason = prompt(`Duplicate item payment detected for ${vp.fn} ${vp.ln} (${dup.existing.ReceiptNo}). Enter override reason (min 4 chars):`);
          if (!reason || reason.trim().length < 4) {
            showPayErr("Duplicate payment requires an override reason (at least 4 characters).");
            return;
          }
          overrideReason = reason.trim();
        }
        const remaining = targetFee > amount ? targetFee - amount : 0;
        const payment = {
          Id: crypto.randomUUID(),
          CreatedAt: ticks.num,
          UpdatedAt: ticks.num,
          SyncState: 0,
          IsDeleted: false,
          RoomId: room.Id,
          SectionId: sec.Id,
          SectionName: sec.Name,
          BatchId: batchId,
          BatchReceiptNo: batchNo,
          ReceiptNo: generateReceiptNo(room.ReceiptPrefix),
          FirstName: vp.fn,
          LastName: vp.ln,
          StudentNumber: vp.snNorm,
          StudentIdentityKey: buildStudentIdentityKey(sec.Id, vp.snNorm, vp.fn, vp.ln, itemDupKey, 0),
          Purpose: purpose,
          Items: workingItems.map((x) => ({ ...x })),
          Amount: amount,
          AmountDue: targetFee > 0 ? targetFee : amount,
          RemainingBalance: remaining,
          PaymentMode: mode,
          ReferenceNumber: refId || null,
          LocalProofPath: localProofDataUrl,
          RemoteProofUrl: uploadedProofUrl,
          Status: remaining > 0 ? 1 : 0,
          DuplicateOverrideReason: overrideReason,
          Signature: "",
          ActorUserId: actor.id,
          ActorName: actor.name,
          ActorRole: actor.role
        };
        payment.Signature = await computePaymentSignature(secret, payment);
        await saveWorkspaceItem("payments", payment);
        await addAudit(room.Id, sec.Id, sec.Name, payment.ReceiptNo, "PAYMENT_RECORDED", `Issued ${payment.ReceiptNo} to ${vp.fn} ${vp.ln} (${formatPhp(amount)}, ${mode}).`);
        await appendChangeLog({ entityType: "Payment", entityId: payment.Id, operation: "Create", afterObj: { ReceiptNo: payment.ReceiptNo, Student: `${vp.fn} ${vp.ln}`, Amount: amount, Items: workingItems.length }, changedFields: ["ReceiptNo", "Amount", "Items"], actorName: actor.name, actorRole: "Owner", roomId: room.Id });
        issuedPayments.push(payment);
      }

      if (isBulk && batchId) {
        const payerLabel = document.getElementById("mp-batch-payer").value.trim() || "Group Payer";
        await idbPut("paymentBatches", { Id: batchId, BatchReceiptNo: batchNo, RoomId: room.Id, SectionId: sec.Id, PayerName: payerLabel, PlayerCount: issuedPayments.length, TotalAmount: amount * issuedPayments.length, PaymentMode: mode, CreatedAt: ticks.num, IsDeleted: false });
        await addAudit(room.Id, sec.Id, sec.Name, batchNo, "BATCH_PAYMENT_CREATED", `Issued ${issuedPayments.length} unique split receipts (${formatPhp(amount * issuedPayments.length)} total).`);
      }

      await reloadData();
      closeModal();
      if (issuedPayments.length === 1) {
        openReceiptModal(room, sec, issuedPayments[0]);
      } else {
        showModal(`
          <h3 style="margin-top:0;">Issued ${issuedPayments.length} Unique Split Receipts</h3>
          <div class="muted small" style="margin-bottom:10px;">Batch: <span class="mono">${esc(batchNo)}</span> · Each player received an independently signed QR receipt.</div>
          <div class="stack">
            ${issuedPayments.map((ip, i) => `
              <div class="row-between card" style="padding:10px 12px;">
                <div><strong>${esc(`${ip.FirstName} ${ip.LastName}`)}</strong><div class="mono small muted">${esc(ip.ReceiptNo)}</div></div>
                <div class="row-gap">
                  <strong class="mono">${formatPhp(ip.Amount)}</strong>
                  <button type="button" class="btn btn-secondary btn-sm" data-batch-open="${i}">QR / PNG</button>
                </div>
              </div>`).join("")}
          </div>
          <div style="margin-top:14px;text-align:right;"><button type="button" class="btn btn-primary" id="mb-done">Done</button></div>
        `);
        document.getElementById("mb-done")?.addEventListener("click", closeModal);
        document.querySelectorAll("[data-batch-open]").forEach((b) => b.addEventListener("click", () => {
          const payObj = issuedPayments[Number(b.getAttribute("data-batch-open"))];
          openReceiptModal(room, sec, payObj);
        }));
      }
      renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
    } catch (err) {
      console.error("Issue QR Receipt failed:", err);
      showPayErr(err?.message || "Failed to issue QR receipt. Please try again.");
    } finally {
      if (submitBtn) {
        submitBtn.disabled = false;
        submitBtn.textContent = isBulk ? "Issue Split QR Receipts" : "Issue QR Receipt";
      }
    }
  });
}

function openReceiptModal(room, sec, p) {
  const statusText = p.Status === 2 ? "VOIDED" : p.Status === 1 ? "PARTIAL" : "PAID";
  const cls = p.Status === 2 ? "bad" : p.Status === 1 ? "warn" : "ok";
  const idLabel = state.orgConfig?.IdentityPolicy?.Label || "Student No.";
  const itemsHtml = Array.isArray(p.Items) && p.Items.length
    ? `<div style="margin:10px 0;padding:8px 10px;border-radius:10px;background:var(--surface);border:1px solid var(--outline);">
        <div class="small muted" style="font-weight:700;margin-bottom:4px;">LINE ITEMS</div>
        ${p.Items.map((it) => `<div class="ticket-row"><span>${esc(it.CategoryName ? `${it.CategoryName}: ` : "")}${esc(it.ItemName)} x${it.Quantity || 1}</span><strong class="mono">${formatPhp(it.LineTotal)}</strong></div>`).join("")}
       </div>`
    : `<div class="ticket-row"><span class="muted">Purpose</span><span>${esc(p.Purpose)}</span></div>`;

  showModal(`
    <div class="ticket-card" style="border:none;padding:0;">
      <div class="row-between">
        <div>
          <h3 style="margin:0;">${esc(state.orgConfig?.Name || room.Name)}</h3>
          <div class="muted small">${esc(state.orgConfig?.Subtitle || room.OrganizationSubtitle)}</div>
        </div>
        <span class="pill ${cls}">${statusText}</span>
      </div>
      <div class="mono" style="font-size:32px;font-weight:700;margin:12px 0;">${formatPhp(p.Amount)}</div>
      <div class="ticket-row"><span class="muted">Receipt No.</span><strong class="mono">${esc(p.ReceiptNo)}</strong></div>
      <div class="ticket-row"><span class="muted">Student</span><strong>${esc(`${p.FirstName} ${p.LastName}`)}</strong></div>
      <div class="ticket-row"><span class="muted">${esc(idLabel)}</span><span class="mono">${esc(p.StudentNumber || "—")}</span></div>
      ${itemsHtml}
      <div class="ticket-row"><span class="muted">Mode</span><span>${esc(p.PaymentMode)}</span></div>
      <div class="ticket-row"><span class="muted">Reference</span><span class="mono">${esc(p.ReferenceNumber || (p.RemoteProofUrl || p.LocalProofPath ? "Verified via Proof Photo" : "N/A"))}</span></div>
      <div class="ticket-row"><span class="muted">Recorded By</span><span>${esc(p.ActorName || "Owner")}</span></div>
      <div class="ticket-row"><span class="muted">Issued</span><span class="mono small">${esc(ticksToDateStr(p.CreatedAt))}</span></div>
      ${p.Status === 2 ? `<div class="error-banner" style="margin-top:8px;">Voided: ${esc(p.VoidReason)}</div>` : ""}
      ${(p.RemoteProofUrl || p.LocalProofPath) ? `<div style="margin-top:10px;text-align:center;"><img src="${esc(p.RemoteProofUrl || p.LocalProofPath)}" style="max-height:160px;border-radius:12px;border:1px solid var(--outline);" /></div>` : ""}
      <div class="perforated"></div>
      <div style="text-align:center;">
        <canvas id="rcp-qr-canvas" style="border-radius:12px;border:1px solid var(--outline);"></canvas>
        <div class="muted small mono" style="margin-top:6px;">${esc(p.ReceiptNo)}</div>
      </div>
      <div class="row-gap" style="margin-top:16px;justify-content:space-between;">
        <button type="button" class="btn btn-primary" id="rcp-dl-png"><span class="material-symbols-rounded">download</span><span>Save PNG</span></button>
        <button type="button" class="btn btn-secondary" id="rcp-history"><span class="material-symbols-rounded">history</span><span>History</span></button>
        ${p.Status !== 2 && !room.IsArchived && !sec?.IsArchived ? `<button type="button" class="btn btn-danger" id="rcp-void"><span class="material-symbols-rounded">block</span><span>Void</span></button>` : `<button type="button" class="btn btn-secondary" id="rcp-close">Close</button>`}
      </div>
    </div>
  `);

  const qrCanvas = document.getElementById("rcp-qr-canvas");
  if (qrCanvas) renderQrToCanvas(qrCanvas, `${p.ReceiptNo}|${p.Signature}`, 180);

  document.getElementById("rcp-dl-png")?.addEventListener("click", () => downloadReceiptPng(p, room, state.orgConfig));
  document.getElementById("rcp-history")?.addEventListener("click", () => {
    state.trackerSearch = p.Id;
    closeModal();
    goNav("tracker");
  });
  document.getElementById("rcp-close")?.addEventListener("click", closeModal);
  document.getElementById("rcp-void")?.addEventListener("click", async () => {
    const reason = prompt(`Enter mandatory void reason for ${p.ReceiptNo}:`);
    if (!reason || reason.trim().length < 3) return;
    const before = { Status: p.Status, VoidReason: p.VoidReason || "" };
    p.Status = 2;
    p.VoidReason = reason.trim();
    p.VoidedAt = nowTicksPair().num;
    p.UpdatedAt = p.VoidedAt;
    await saveWorkspaceItem("payments", p);
    await addAudit(room.Id, sec.Id, sec.Name, p.ReceiptNo, "PAYMENT_VOIDED", `Voided ${p.ReceiptNo}: ${reason}`);
    await appendChangeLog({ entityType: "Payment", entityId: p.Id, operation: "Update", beforeObj: before, afterObj: { Status: 2, VoidReason: p.VoidReason, Amount: p.Amount }, changedFields: ["Status", "VoidReason"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
  });
}

function openDisbursementModal(room, sec) {
  const types = ["Refund", "FundRelease", "Remittance", "Reimbursement", "Advance", "Other"];
  const modes = getEnabledModes(room);
  const secPays = state.cash.payments.filter((p) => p.SectionId === sec.Id && p.Status !== 2);
  const policy = state.orgConfig?.IdentityPolicy || DEFAULT_IDENTITY_POLICY;

  showModal(`
    <h3 style="margin-top:0;">Release Cash / Disbursement (${esc(sec.Name)})</h3>
    <form id="mdl-disb-form" class="stack">
      <div class="grid-2">
        <div class="field"><label class="field-label">Release Type</label><div class="input-box"><select id="md-type">${types.map((t) => `<option value="${t}">${t}</option>`).join("")}</select></div></div>
        <div class="field"><label class="field-label">Mode</label><div class="input-box"><select id="md-mode">${modes.map((m) => `<option value="${esc(m)}">${esc(m)}</option>`).join("")}</select></div></div>
      </div>
      <div class="grid-2">
        <div class="field"><label class="field-label">Payee Name</label><div class="input-box"><input type="text" id="md-payee" placeholder="Recipient or Committee" required /></div></div>
        <div class="field"><label class="field-label">${esc(policy.Label || "Student ID")} (Optional)</label><div class="input-box"><input type="text" id="md-id" placeholder="${esc(policy.Example || "")}" /></div></div>
      </div>
      <div class="grid-2">
        <div class="field"><label class="field-label">Amount (PHP)</label><div class="input-box"><span class="mono">₱</span><input type="number" id="md-amt" step="0.01" min="0.01" required /></div></div>
        <div class="field"><label class="field-label">Linked Receipt (Optional)</label><div class="input-box"><select id="md-link"><option value="">None</option>${secPays.map((p) => `<option value="${p.Id}" data-rno="${esc(p.ReceiptNo)}">${esc(p.ReceiptNo)} · ${esc(`${p.FirstName} ${p.LastName}`)} (${formatPhp(p.Amount)})</option>`).join("")}</select></div></div>
      </div>
      <div class="field"><label class="field-label">Reason</label><div class="input-box"><textarea id="md-reason" placeholder="Reason for refund / fund release / remittance" required></textarea></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="md-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Record Cash Release</button>
      </div>
    </form>
  `);
  document.getElementById("md-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-disb-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const linkSel = document.getElementById("md-link");
    const linkedReceiptNo = linkSel.selectedOptions[0]?.getAttribute("data-rno") || null;
    const ticks = nowTicksPair();
    const actor = actorMeta();
    const disb = {
      Id: crypto.randomUUID(),
      CreatedAt: ticks.num,
      UpdatedAt: ticks.num,
      IsDeleted: false,
      RoomId: room.Id,
      SectionId: sec.Id,
      SectionName: sec.Name,
      Type: document.getElementById("md-type").value,
      PayeeName: document.getElementById("md-payee").value.trim(),
      PayeeStudentIdentity: document.getElementById("md-id").value.trim() || null,
      Amount: Number(document.getElementById("md-amt").value || 0),
      PaymentMode: document.getElementById("md-mode").value,
      Reason: document.getElementById("md-reason").value.trim(),
      LinkedPaymentId: linkSel.value || null,
      LinkedReceiptNo: linkedReceiptNo,
      Status: 0,
      ActorUserId: actor.id,
      ActorName: actor.name,
      ActorRole: actor.role
    };
    await saveWorkspaceItem("disbursements", disb);
    await addAudit(room.Id, sec.Id, sec.Name, linkedReceiptNo, disb.Type === "Refund" ? "REFUND_ISSUED" : "DISBURSEMENT_CREATED", `Released ${formatPhp(disb.Amount)} (${disb.Type}) to ${disb.PayeeName}.`);
    await appendChangeLog({ entityType: "Disbursement", entityId: disb.Id, operation: "Create", afterObj: { Type: disb.Type, PayeeName: disb.PayeeName, Amount: disb.Amount }, changedFields: ["Type", "PayeeName", "Amount"], actorName: actor.name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    state.folderTab = "disbursements";
    goNav("ledger", sec.Id);
  });
}

function openReconciliationModal(room, sec, fin) {
  showModal(`
    <h3 style="margin-top:0;">Period Close Reconciliation</h3>
    <div class="muted small" style="margin-bottom:12px;">Folder: <strong>${esc(sec.Name)}</strong></div>
    <div class="stack">
      <div class="row-between"><span>Gross Collected</span><strong class="mono">${formatPhp(fin.gross)}</strong></div>
      <div class="row-between"><span>Operational Expenses</span><strong class="mono">-${formatPhp(fin.expenses)}</strong></div>
      <div class="row-between"><span>Disbursements / Releases</span><strong class="mono">-${formatPhp(fin.disbursements)}</strong></div>
      <div class="row-between" style="border-top:1px solid var(--outline);padding-top:8px;"><strong>Expected Net Carry-Forward</strong><strong class="mono" style="color:var(--accent);">${formatPhp(fin.net)}</strong></div>
      <div class="field"><label class="field-label">Counted Physical + Bank Balance (PHP)</label><div class="input-box"><input type="number" id="mr-counted" step="0.01" value="${fin.net.toFixed(2)}" /></div></div>
      <div class="field"><label class="field-label">Period Close Notes</label><div class="input-box"><input type="text" id="mr-note" placeholder="e.g., End of Week 1 Close" /></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mr-cancel">Cancel</button>
        <button type="button" class="btn btn-primary" id="mr-save">Close Period &amp; Record Snapshot</button>
      </div>
    </div>
  `);
  document.getElementById("mr-cancel").addEventListener("click", closeModal);
  document.getElementById("mr-save").addEventListener("click", async () => {
    const counted = Number(document.getElementById("mr-counted").value || 0);
    const variance = counted - fin.net;
    const note = document.getElementById("mr-note").value.trim() || `Period Close (${sec.Name})`;
    const ticks = nowTicksPair();
    const actor = actorMeta();
    const secret = (await getSecret(room.Id)) || randomHex(32);
    await setSecret(room.Id, secret);
    const trn = { Id: crypto.randomUUID(), CreatedAt: ticks.num, UpdatedAt: ticks.num, IsDeleted: false, RoomId: room.Id, SlipNo: generateTurnoverSlipNo(), CollectorId: actor.id, CollectorName: actor.name, OwnerId: room.OwnerUserId, ExpectedAmount: fin.net, CountedAmount: counted, Variance: variance, Note: note, Status: 3, Signature: "" };
    trn.Signature = await computeTurnoverSignature(secret, trn);
    await saveWorkspaceItem("turnovers", trn);
    await addAudit(room.Id, sec.Id, sec.Name, trn.SlipNo, "RECONCILIATION_CLOSED", `Closed "${sec.Name}": Expected ${formatPhp(fin.net)}, Counted ${formatPhp(counted)}, Variance ${formatPhp(variance)}.`);
    await appendChangeLog({ entityType: "Reconciliation", entityId: trn.Id, operation: "Create", afterObj: { SlipNo: trn.SlipNo, ExpectedAmount: fin.net, CountedAmount: counted, Variance: variance }, changedFields: ["ExpectedAmount", "CountedAmount", "Variance"], actorName: actor.name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    alert(`Period closed (${trn.SlipNo}). Carry-forward variance: ${formatPhp(variance)}`);
  });
}

function openExpenseModal(room, sec) {
  showModal(`
    <h3 style="margin-top:0;">Add Expense (${esc(sec.Name)})</h3>
    <form id="mdl-exp-form" class="stack">
      <div class="field"><label class="field-label">Expense Title</label><div class="input-box"><input type="text" id="me-title" placeholder="e.g., Tarpaulin Printing" required /></div></div>
      <div class="grid-2">
        <div class="field"><label class="field-label">Amount (PHP)</label><div class="input-box"><span class="mono">₱</span><input type="number" id="me-amt" step="0.01" min="0.01" required /></div></div>
        <div class="field"><label class="field-label">Category</label><div class="input-box"><select id="me-cat">${EXPENSE_CATEGORIES.map((c) => `<option value="${esc(c)}">${esc(c)}</option>`).join("")}</select></div></div>
      </div>
      <label class="row-gap" style="cursor:pointer;"><input type="checkbox" id="me-cash" checked /><span>Paid from physical Cash on Hand</span></label>
      <div class="field"><label class="field-label">Notes</label><div class="input-box"><textarea id="me-notes" placeholder="Optional notes"></textarea></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="me-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Save Expense</button>
      </div>
    </form>
  `);
  document.getElementById("me-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-exp-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const ticks = nowTicksPair();
    const actor = actorMeta();
    const exp = {
      Id: crypto.randomUUID(),
      CreatedAt: ticks.num,
      UpdatedAt: ticks.num,
      SyncState: 0,
      IsDeleted: false,
      RoomId: room.Id,
      SectionId: sec.Id,
      SectionName: sec.Name,
      Title: document.getElementById("me-title").value.trim(),
      Amount: Number(document.getElementById("me-amt").value || 0),
      Category: document.getElementById("me-cat").value,
      Notes: document.getElementById("me-notes").value.trim(),
      PaidFromCash: document.getElementById("me-cash").checked,
      Status: 0,
      ActorUserId: actor.id,
      ActorName: actor.name,
      ActorRole: actor.role
    };
    await saveWorkspaceItem("expenses", exp);
    await addAudit(room.Id, sec.Id, sec.Name, null, "EXPENSE_RECORDED", `Recorded expense "${exp.Title}" (${formatPhp(exp.Amount)}).`);
    await appendChangeLog({ entityType: "Expense", entityId: exp.Id, operation: "Create", afterObj: { Title: exp.Title, Category: exp.Category, Amount: exp.Amount }, changedFields: ["Title", "Category", "Amount"], actorName: actor.name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    goNav("ledger", sec.Id);
  });
}

function openRosterStudentModal(room, sec) {
  const policy = state.orgConfig?.IdentityPolicy || DEFAULT_IDENTITY_POLICY;
  const idLabel = policy.Label || "Student No.";
  showModal(`
    <h3 style="margin-top:0;">Add Student to Roster</h3>
    <form id="mdl-st-form" class="stack">
      <div class="field"><label class="field-label">First Name</label><div class="input-box"><input type="text" id="ms-fn" required /></div></div>
      <div class="field"><label class="field-label">Last Name</label><div class="input-box"><input type="text" id="ms-ln" required /></div></div>
      <div class="field"><label class="field-label">${esc(idLabel)} ${policy.Required ? "(Required)" : "(Optional)"}</label><div class="input-box"><input type="text" id="ms-sn" placeholder="${esc(policy.Example || "")}" /></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="ms-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Add Student</button>
      </div>
    </form>
  `);
  document.getElementById("ms-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-st-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const sn = validateIdentity(document.getElementById("ms-sn").value, policy);
    if (!sn.valid) { alert(sn.error); return; }
    const ticks = nowTicksPair();
    const rowId = crypto.randomUUID();
    const fn = document.getElementById("ms-fn").value.trim();
    const ln = document.getElementById("ms-ln").value.trim();
    await saveWorkspaceItem("roster", { Id: rowId, CreatedAt: ticks.num, UpdatedAt: ticks.num, SyncState: 0, IsDeleted: false, RoomId: room.Id, SectionId: sec.Id, FirstName: fn, LastName: ln, StudentNumber: sn.normalized });
    await appendChangeLog({ entityType: "Roster", entityId: rowId, operation: "Create", afterObj: { Name: `${fn} ${ln}`, StudentNumber: sn.normalized }, changedFields: ["FirstName", "LastName", "StudentNumber"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
  });
}

function openBulkRosterModal(room, sec) {
  const policy = state.orgConfig?.IdentityPolicy || DEFAULT_IDENTITY_POLICY;
  showModal(`
    <h3 style="margin-top:0;">Bulk Roster CSV Import</h3>
    <p class="muted small">Upload a <code>.csv</code> file or paste lines: <code>FirstName LastName, ${esc(policy.Example || "02000123456")}</code>. Invalid IDs under <strong>${esc(policy.Label || "Student No.")}</strong> policy will be flagged.</p>
    <form id="mdl-bulk-form" class="stack">
      <input type="file" id="mb-csv-file" accept=".csv,.txt" />
      <div class="input-box"><textarea id="mb-lines" placeholder="Ana Reyes, ${esc(policy.Example || "02000111222")}&#10;Juan Dela Cruz"></textarea></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mb-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Import List</button>
      </div>
    </form>
  `);
  document.getElementById("mb-csv-file").addEventListener("change", async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    document.getElementById("mb-lines").value = await file.text();
  });
  document.getElementById("mb-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-bulk-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const lines = document.getElementById("mb-lines").value.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
    const ticks = nowTicksPair();
    const items = [];
    let skipped = 0;
    for (const line of lines) {
      if (line.toLowerCase().startsWith("firstname") || line.toLowerCase().startsWith("name,")) continue;
      const [namePart, snPart] = line.split(",");
      const words = (namePart || "").trim().split(/\s+/);
      if (words.length < 1 || !words[0]) continue;
      const fn = words.slice(0, Math.max(1, words.length - 1)).join(" ");
      const ln = words.length > 1 ? words[words.length - 1] : "";
      const snRes = validateIdentity(snPart || "", policy);
      if (!snRes.valid) { skipped++; continue; }
      items.push({ Id: crypto.randomUUID(), CreatedAt: ticks.num, UpdatedAt: ticks.num, SyncState: 0, IsDeleted: false, RoomId: room.Id, SectionId: sec.Id, FirstName: fn, LastName: ln, StudentNumber: snRes.normalized });
    }
    await saveWorkspaceItems("roster", items);
    await appendChangeLog({ entityType: "Roster", entityId: sec.Id, operation: "Create", afterObj: { Imported: items.length, SkippedInvalid: skipped }, changedFields: ["BulkRosterImport"], actorName: actorMeta().name, actorRole: "Owner", roomId: room.Id });
    await reloadData();
    closeModal();
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
    if (skipped > 0) alert(`Imported ${items.length} student(s). Skipped ${skipped} line(s) failing ${policy.Label} format policy.`);
  });
}

/* ---------- Scan / Verify QR Tab ---------- */
function stopScanner() {
  if (state.scannerRaf) { cancelAnimationFrame(state.scannerRaf); state.scannerRaf = null; }
  if (state.scannerStream) {
    state.scannerStream.getTracks().forEach((t) => t.stop());
    state.scannerStream = null;
  }
}

function renderScan(main, room) {
  main.innerHTML = `
    <div class="topbar"><h2 style="margin:0;">QR Receipt &amp; Slip Verifier</h2></div>
    <div class="grid-2" style="align-items:start;">
      <div class="card stack">
        <div class="scanner-box"><video id="scan-video" playsinline muted></video><div id="scan-placeholder" class="muted">Camera paused</div></div>
        <div class="row-gap">
          <button type="button" class="btn btn-primary" id="btn-start-cam"><span class="material-symbols-rounded">videocam</span><span>Start Webcam</span></button>
          <button type="button" class="btn btn-secondary" id="btn-stop-cam">Stop</button>
          <label class="btn btn-secondary" style="cursor:pointer;">
            <span class="material-symbols-rounded">image</span><span>Scan Image File</span>
            <input type="file" id="scan-img-input" accept="image/*" style="display:none;" />
          </label>
        </div>
        <div class="field">
          <label class="field-label">Or Paste QR Payload</label>
          <div class="row-gap">
            <div class="input-box" style="flex:1;"><input type="text" id="scan-manual" placeholder="RCP-20261128-XXXXXX|signature" /></div>
            <button type="button" class="btn btn-accent" id="btn-verify-manual">Verify</button>
          </div>
        </div>
      </div>

      <div id="scan-result-card" class="card stack">
        <div class="muted">Scan a QR receipt with your laptop webcam, upload a receipt PNG, or paste the payload to verify authenticity against your local room secrets.</div>
      </div>
    </div>
  `;

  async function verifyPayload(raw) {
    const resEl = document.getElementById("scan-result-card");
    const secret = room ? await getSecret(room.Id) : null;
    const allSecrets = await idbGetAll("secrets");
    const candidates = [secret, ...allSecrets.map((s) => s.Value)].filter(Boolean);

    const parts = String(raw || "").trim().split("|");
    if (parts[0] === "TURNOVER" && parts.length === 3) {
      const trn = state.cash.turnovers.find((t) => t.SlipNo === parts[1]);
      const ok = trn && await verifyTurnoverSignature(trn, parts[2], candidates);
      resEl.innerHTML = ok
        ? `<div class="pill ok">Authentic &amp; Valid Turnover Slip</div><h3 style="margin:8px 0;">${esc(trn.SlipNo)}</h3><div>Counted: <strong class="mono">${formatPhp(trn.CountedAmount)}</strong></div><div class="muted small">Variance: ${formatPhp(trn.Variance)}</div>`
        : `<div class="pill bad">Unverified / Tampered</div><div class="muted">Turnover slip signature failed or room secret not loaded.</div>`;
      return;
    }

    if (parts.length !== 2) {
      resEl.innerHTML = `<div class="pill bad">Unverified / Tampered</div><div class="muted">Invalid QR payload format.</div>`;
      return;
    }

    const pay = state.cash.payments.find((p) => p.ReceiptNo.toLowerCase() === parts[0].trim().toLowerCase());
    if (!pay) {
      resEl.innerHTML = `<div class="pill bad">Unverified / Tampered</div><div class="muted">Receipt <strong>${esc(parts[0])}</strong> does not exist in this room ledger (import room JSON backup if created on another device).</div>`;
      return;
    }

    const valid = await verifyPaymentSignature(pay, parts[1].trim(), candidates);
    if (!valid) {
      resEl.innerHTML = `<div class="pill bad">Unverified / Tampered</div><div class="muted">HMAC-SHA256 signature mismatch — receipt was tampered with or signed with another key.</div>`;
      return;
    }

    if (pay.Status === 2) {
      resEl.innerHTML = `<div class="pill warn">Authentic but Voided</div><h3 style="margin:8px 0;">${esc(pay.ReceiptNo)}</h3><div>Student: <strong>${esc(`${pay.FirstName} ${pay.LastName}`)}</strong></div><div>Void Reason: ${esc(pay.VoidReason)}</div>`;
      return;
    }

    resEl.innerHTML = `
      <div class="pill ok">Authentic &amp; Valid</div>
      <h3 style="margin:8px 0;">${esc(pay.ReceiptNo)}</h3>
      <div class="mono" style="font-size:24px;font-weight:700;">${formatPhp(pay.Amount)}</div>
      <div>Student: <strong>${esc(`${pay.FirstName} ${pay.LastName}`)}</strong> (${esc(pay.SectionName)})</div>
      <div class="muted small">Mode: ${esc(pay.PaymentMode)} · Recorded by ${esc(pay.ActorName)}</div>
    `;
  }

  document.getElementById("btn-verify-manual")?.addEventListener("click", () => verifyPayload(document.getElementById("scan-manual").value));
  document.getElementById("scan-img-input")?.addEventListener("change", async (e) => {
    const f = e.target.files?.[0];
    if (!f) return;
    const jsQR = await getJsQrDecoder();
    if (!jsQR) { alert("QR decoder library requires internet on first load."); return; }
    const bmp = await createImageBitmap(f);
    const c = document.createElement("canvas");
    c.width = bmp.width; c.height = bmp.height;
    const ctx = c.getContext("2d");
    ctx.drawImage(bmp, 0, 0);
    const imgData = ctx.getImageData(0, 0, c.width, c.height);
    bmp.close();
    const decoded = jsQR(imgData.data, imgData.width, imgData.height);
    if (!decoded) { alert("No QR code found in that image."); return; }
    verifyPayload(decoded.data);
  });

  document.getElementById("btn-stop-cam")?.addEventListener("click", () => {
    stopScanner();
    document.getElementById("scan-placeholder")?.classList.remove("hidden");
  });

  document.getElementById("btn-start-cam")?.addEventListener("click", async () => {
    const jsQR = await getJsQrDecoder();
    if (!jsQR) { alert("Webcam QR decoder requires internet on first use."); return; }
    try {
      stopScanner();
      const stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment" } });
      state.scannerStream = stream;
      const video = document.getElementById("scan-video");
      video.srcObject = stream;
      await video.play();
      document.getElementById("scan-placeholder")?.classList.add("hidden");

      const canvas = document.createElement("canvas");
      const ctx = canvas.getContext("2d", { willReadFrequently: true });
      const tick = () => {
        if (!state.scannerStream) return;
        if (video.readyState === video.HAVE_ENOUGH_DATA) {
          canvas.width = video.videoWidth; canvas.height = video.videoHeight;
          ctx.drawImage(video, 0, 0);
          const img = ctx.getImageData(0, 0, canvas.width, canvas.height);
          const code = jsQR(img.data, img.width, img.height);
          if (code && code.data) {
            stopScanner();
            document.getElementById("scan-manual").value = code.data;
            verifyPayload(code.data);
            return;
          }
        }
        state.scannerRaf = requestAnimationFrame(tick);
      };
      state.scannerRaf = requestAnimationFrame(tick);
    } catch (err) {
      alert("Could not access webcam: " + err.message);
    }
  });
}

/* ---------- Cash Count Tab ---------- */
function renderCashCount(main, room) {
  const expected = calcRoomCashOnHand(room.Id);
  const counted = DENOMINATIONS.reduce((s, d) => s + d * (state.denoms[d] || 0), 0);
  const variance = counted - expected;
  const slips = state.cash.turnovers.filter((t) => t.RoomId === room.Id).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt));

  main.innerHTML = `
    <div class="topbar"><h2 style="margin:0;">Cash Count &amp; Shift Reconciliation</h2></div>
    <div class="hero-card" style="margin-bottom:16px;">
      <div class="financial-grid">
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Expected Cash</div><div class="mono" style="font-size:22px;font-weight:700;">${formatPhp(expected)}</div></div>
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Counted Cash</div><div class="mono" style="font-size:22px;font-weight:700;">${formatPhp(counted)}</div></div>
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Variance</div><div class="mono" style="font-size:22px;font-weight:700;color:${variance === 0 ? "#4ade80" : "#fbbf24"};">${formatPhp(variance)}</div></div>
      </div>
    </div>

    <div class="grid-2" style="align-items:start;">
      <div class="card stack">
        ${DENOMINATIONS.map((d) => `
          <div class="row-between" style="border-bottom:1px solid var(--outline);padding-bottom:8px;">
            <strong>₱${d.toLocaleString()}</strong>
            <div class="row-gap">
              <button type="button" class="btn btn-secondary btn-sm" data-dec="${d}">-</button>
              <span class="mono" style="width:36px;text-align:center;">${state.denoms[d] || 0}</span>
              <button type="button" class="btn btn-secondary btn-sm" data-inc="${d}">+</button>
              <span class="mono" style="width:100px;text-align:right;">${formatPhp(d * (state.denoms[d] || 0))}</span>
            </div>
          </div>`).join("")}
        <div class="input-box"><input type="text" id="cc-note" placeholder="Shift / day-close note (optional)" /></div>
        <button type="button" class="btn btn-primary" id="btn-save-cc">Save Signed Cash Count Snapshot</button>
      </div>

      <div class="card stack">
        <h3 style="margin:0;">Signed Cash Count Slips</h3>
        ${slips.map((t) => `
          <div class="card" style="padding:12px;">
            <div class="row-between"><strong class="mono">${esc(t.SlipNo)}</strong><span class="mono">${formatPhp(t.CountedAmount)}</span></div>
            <div class="muted small">Variance: ${formatPhp(t.Variance)} · ${esc(ticksToDateStr(t.CreatedAt))}</div>
            <div class="mono small" style="margin-top:4px;word-break:break-all;">TURNOVER|${esc(t.SlipNo)}|${esc(t.Signature)}</div>
          </div>`).join("") || `<div class="muted small">No cash snapshots saved yet.</div>`}
      </div>
    </div>
  `;

  main.querySelectorAll("[data-dec]").forEach((b) => b.addEventListener("click", () => {
    const d = Number(b.getAttribute("data-dec"));
    if (state.denoms[d] > 0) state.denoms[d]--;
    renderCashCount(main, room);
  }));
  main.querySelectorAll("[data-inc]").forEach((b) => b.addEventListener("click", () => {
    const d = Number(b.getAttribute("data-inc"));
    state.denoms[d] = (state.denoms[d] || 0) + 1;
    renderCashCount(main, room);
  }));
  document.getElementById("btn-save-cc")?.addEventListener("click", async () => {
    const ticks = nowTicksPair();
    const actor = actorMeta();
    const secret = (await getSecret(room.Id)) || randomHex(32);
    await setSecret(room.Id, secret);
    const trn = {
      Id: crypto.randomUUID(),
      CreatedAt: ticks.num,
      UpdatedAt: ticks.num,
      SyncState: 0,
      IsDeleted: false,
      RoomId: room.Id,
      SlipNo: generateTurnoverSlipNo(),
      CollectorId: actor.id,
      CollectorName: actor.name,
      OwnerId: room.OwnerUserId,
      ExpectedAmount: expected,
      CountedAmount: counted,
      Variance: variance,
      DenominationsJson: JSON.stringify(state.denoms),
      PaymentIdsCsv: "",
      Note: document.getElementById("cc-note").value.trim(),
      Status: 3,
      Signature: ""
    };
    trn.Signature = await computeTurnoverSignature(secret, trn);
    await saveWorkspaceItem("turnovers", trn);
    await addAudit(room.Id, null, room.Name, trn.SlipNo, "CASH_TURNOVER_CONFIRMED", `Saved day-close cash snapshot ${trn.SlipNo} (${formatPhp(counted)}).`);
    await reloadData();
    renderCashCount(main, room);
  });
}

/* ---------- Activity Tab ---------- */
function renderActivity(main, room) {
  const q = state.auditSearch.trim().toLowerCase();
  const logs = state.cash.audits.filter((a) => a.RoomId === room.Id).filter((a) => {
    if (state.auditCategory !== "All" && !a.ActionType.startsWith(state.auditCategory)) return false;
    return !q || a.Details.toLowerCase().includes(q) || (a.ReceiptNo || "").toLowerCase().includes(q) || (a.ActorName || "").toLowerCase().includes(q);
  });

  main.innerHTML = `
    <div class="topbar">
      <h2 style="margin:0;">Immutable Audit Trail</h2>
      <div class="input-box" style="min-width:260px;">
        <span class="material-symbols-rounded">search</span>
        <input type="search" id="aud-search" placeholder="Search logs or receipt #..." value="${esc(state.auditSearch)}" />
      </div>
    </div>
    <div class="chips-row" style="margin-bottom:14px;">
      ${[["All", "All"], ["PAYMENT_", "Payments"], ["EXPENSE_", "Expenses"], ["FOLDER_", "Folders"], ["CASH_", "Cash"], ["ROOM_", "Rooms"]].map(([k, l]) => `
        <button type="button" class="chip-btn ${state.auditCategory === k ? "active" : ""}" data-acat="${k}">${l}</button>`).join("")}
    </div>
    <div class="card">
      <div class="table-wrap">
        <table>
          <thead><tr><th>Action</th><th>Details</th><th>Actor</th><th>Timestamp</th></tr></thead>
          <tbody>
            ${logs.map((a) => `<tr>
              <td class="mono small" style="color:var(--accent);font-weight:700;">${esc(a.ActionType)}</td>
              <td>${esc(a.Details)}</td>
              <td>${esc(a.ActorName)}</td>
              <td class="mono small">${esc(ticksToDateStr(a.CreatedAt))}</td>
            </tr>`).join("") || `<tr><td colspan="4" class="muted">No audit entries match your filter.</td></tr>`}
          </tbody>
        </table>
      </div>
    </div>
  `;

  document.getElementById("aud-search")?.addEventListener("input", (e) => {
    state.auditSearch = e.target.value;
    renderActivity(main, room);
    const el = document.getElementById("aud-search");
    if (el) { el.focus(); el.setSelectionRange(el.value.length, el.value.length); }
  });
  main.querySelectorAll("[data-acat]").forEach((b) => b.addEventListener("click", () => {
    state.auditCategory = b.getAttribute("data-acat");
    renderActivity(main, room);
  }));
}

/* ---------- CRUD Tracker Tab ---------- */
function formatDiffVal(key, val) {
  if (val === null || val === undefined || val === "") return "—";
  if (/amount|total|price|variance|balance/i.test(key) && !Number.isNaN(Number(val))) return formatPhp(val);
  return typeof val === "object" ? JSON.stringify(val) : String(val);
}

function renderTracker(main, room) {
  const q = state.trackerSearch.trim().toLowerCase();
  const roomLogs = state.cash.changeLogs.filter((c) => !room || !c.RoomId || c.RoomId === room.Id);
  const filtered = roomLogs.filter((c) => {
    if (state.trackerOpFilter !== "All" && c.Operation !== state.trackerOpFilter) return false;
    if (state.trackerEntityFilter !== "All" && c.EntityType !== state.trackerEntityFilter) return false;
    return !q ||
      (c.EntityId || "").toLowerCase().includes(q) ||
      (c.EntityType || "").toLowerCase().includes(q) ||
      (c.ActorName || "").toLowerCase().includes(q) ||
      (c.AfterJson || "").toLowerCase().includes(q) ||
      (c.BeforeJson || "").toLowerCase().includes(q);
  });

  const entities = ["All", ...new Set(roomLogs.map((x) => x.EntityType).filter(Boolean))];

  main.innerHTML = `
    <div class="topbar">
      <div>
        <h2 style="margin:0;">Audit Log</h2>
        <div class="muted small">Tamper-evident record of every create, edit, delete, and sensitive view</div>
      </div>
      <div class="row-gap">
        <button type="button" class="btn btn-primary btn-sm" id="btn-verify-chain"><span class="material-symbols-rounded">verified_user</span><span>Verify Hash Chain</span></button>
        <button type="button" class="btn btn-secondary btn-sm" id="btn-export-tracker"><span class="material-symbols-rounded">download</span><span>Export CSV</span></button>
      </div>
    </div>

    ${state.lastChainResult ? `
      <div class="${state.lastChainResult.valid ? "info-banner" : "error-banner"}" style="margin-bottom:14px;">
        <span>${state.lastChainResult.valid
          ? `Hash chain verified intact (${state.lastChainResult.verified}/${state.lastChainResult.total} SHA-256 links valid).`
          : `Tamper warning! ${state.lastChainResult.brokenIds.length} broken hash link(s): ${esc(state.lastChainResult.brokenIds.join(", "))}`}</span>
      </div>` : ""}

    <div class="row-between" style="margin-bottom:12px;">
      <div class="chips-row">
        ${["All", "Create", "Update", "Delete", "Read"].map((op) => `<button type="button" class="chip-btn ${state.trackerOpFilter === op ? "active" : ""}" data-top="${op}">${op}</button>`).join("")}
      </div>
      <div class="row-gap">
        <div class="input-box"><select id="trk-entity">${entities.map((e) => `<option value="${esc(e)}" ${state.trackerEntityFilter === e ? "selected" : ""}>${esc(e)}</option>`).join("")}</select></div>
        <div class="input-box"><span class="material-symbols-rounded">search</span><input type="search" id="trk-search" placeholder="Filter ID, actor, details..." value="${esc(state.trackerSearch)}" /></div>
      </div>
    </div>

    <div class="stack">
      ${filtered.map((c) => {
        const beforeObj = c.BeforeJson ? JSON.parse(c.BeforeJson) : {};
        const afterObj = c.AfterJson ? JSON.parse(c.AfterJson) : {};
        const allKeys = [...new Set([...Object.keys(beforeObj), ...Object.keys(afterObj)])];
        const opCls = `op-${String(c.Operation || "create").toLowerCase()}`;
        return `
          <div class="card" style="padding:14px 16px;">
            <div class="row-between">
              <div class="row-gap">
                <span class="op-badge ${opCls}">${esc(c.Operation)}</span>
                <strong>${esc(c.EntityType)}</strong>
                <span class="mono small muted">${esc(c.EntityId)}</span>
              </div>
              <span class="mono small muted">${esc(ticksToDateStr(c.CreatedAt))}</span>
            </div>
            <div class="small muted" style="margin-top:4px;">Actor: <strong>${esc(c.ActorName)}</strong> (${esc(c.ActorRole)}) · Fields: ${esc(c.ChangedFields || "—")}</div>
            ${allKeys.length ? `
              <div class="diff-grid">
                ${allKeys.map((k) => `
                  <div>
                    <div class="muted" style="font-weight:700;">${esc(k)}</div>
                    ${beforeObj[k] !== undefined ? `<div style="color:#b91c1c;">Before: ${esc(formatDiffVal(k, beforeObj[k]))}</div>` : ""}
                    ${afterObj[k] !== undefined ? `<div style="color:#15803d;">After: ${esc(formatDiffVal(k, afterObj[k]))}</div>` : ""}
                  </div>`).join("")}
              </div>` : ""}
            <div class="mono muted" style="font-size:10px;margin-top:6px;word-break:break-all;">SHA-256: ${esc(c.RowHash)}</div>
          </div>`;
      }).join("") || `<div class="card muted">No audit log events match your filters yet.</div>`}
    </div>
  `;

  main.querySelectorAll("[data-top]").forEach((b) => b.addEventListener("click", () => {
    state.trackerOpFilter = b.getAttribute("data-top");
    renderTracker(main, room);
  }));
  document.getElementById("trk-entity")?.addEventListener("change", (e) => {
    state.trackerEntityFilter = e.target.value;
    renderTracker(main, room);
  });
  document.getElementById("trk-search")?.addEventListener("input", (e) => {
    state.trackerSearch = e.target.value;
    renderTracker(main, room);
    const el = document.getElementById("trk-search");
    if (el) { el.focus(); el.setSelectionRange(el.value.length, el.value.length); }
  });
  document.getElementById("btn-verify-chain")?.addEventListener("click", async () => {
    state.lastChainResult = await verifyChangeLogChain(state.cash.changeLogs);
    renderTracker(main, room);
  });
  document.getElementById("btn-export-tracker")?.addEventListener("click", async () => {
    const fname = exportChangeLogsCsv(filtered);
    await appendChangeLog({ entityType: "ChangeLog", entityId: fname, operation: "Read", afterObj: { ExportedRows: filtered.length }, changedFields: ["TrackerCsvExport"], actorName: actorMeta().name, actorRole: "Owner", roomId: room?.Id || "" });
    await reloadData();
    renderTracker(main, room);
  });
}

/* ---------- Student Self-View Tab ---------- */
function renderStudentView(main, room) {
  const policy = state.orgConfig?.IdentityPolicy || DEFAULT_IDENTITY_POLICY;
  const qId = state.studentLookupId.trim().toLowerCase();
  const userEmailPrefix = (state.user?.email || "").split("@")[0].toLowerCase();
  const allPays = state.cash.payments.filter((p) => !room || p.RoomId === room.Id);
  const mine = allPays.filter((p) => {
    if (qId) {
      return (p.StudentNumber || "").toLowerCase().includes(qId) ||
        `${p.FirstName} ${p.LastName}`.toLowerCase().includes(qId);
    }
    return userEmailPrefix && (`${p.FirstName} ${p.LastName}`.toLowerCase().includes(userEmailPrefix) || (p.StudentNumber || "").toLowerCase() === userEmailPrefix);
  }).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt));

  const paidTotal = mine.filter((p) => p.Status !== 2).reduce((s, p) => s + Number(p.Amount || 0), 0);

  main.innerHTML = `
    <div class="topbar">
      <div>
        <h2 style="margin:0;">Student Self-View (Read-Only)</h2>
        <div class="muted small">Inspect your own signed QR receipts &amp; paid totals without officer powers</div>
      </div>
    </div>

    <div class="card stack" style="margin-bottom:16px;">
      <div class="row-gap">
        <div class="input-box" style="flex:1;"><span class="material-symbols-rounded">badge</span><input type="text" id="sv-lookup" placeholder="Enter ${esc(policy.Label || "Student No.")} or Student Name (e.g., ${esc(policy.Example || "02000123456")})" value="${esc(state.studentLookupId)}" /></div>
        <button type="button" class="btn btn-primary" id="sv-find">Find My Receipts</button>
      </div>
      <div class="stats-strip" style="margin-bottom:0;">
        <div class="card"><div class="stat-label">Matched Receipts</div><div class="stat-val mono">${mine.length}</div></div>
        <div class="card"><div class="stat-label">Total Verified Paid</div><div class="stat-val mono" style="color:var(--accent);">${formatPhp(paidTotal)}</div></div>
      </div>
    </div>

    <div class="stack">
      ${mine.map((p) => `
        <div class="card row-between clickable" data-sv-pay="${p.Id}">
          <div>
            <strong>${esc(p.Purpose || "Payment Receipt")}</strong>
            <div class="muted small mono">${esc(p.ReceiptNo)} · ${esc(p.StudentNumber || `${p.FirstName} ${p.LastName}`)}</div>
            <div class="muted small">${esc(ticksToDateStr(p.CreatedAt))}</div>
          </div>
          <div class="row-gap">
            <strong class="mono">${formatPhp(p.Amount)}</strong>
            <span class="pill ${p.Status === 2 ? "bad" : p.Status === 1 ? "warn" : "ok"}">${p.Status === 2 ? "Voided" : p.Status === 1 ? "Partial" : "Paid"}</span>
          </div>
        </div>`).join("") || `<div class="card muted">Enter your ${esc(policy.Label || "Student No.")} or full name above to view your personal payment history.</div>`}
    </div>
  `;

  document.getElementById("sv-find")?.addEventListener("click", () => {
    state.studentLookupId = document.getElementById("sv-lookup").value.trim();
    renderStudentView(main, room);
  });
  main.querySelectorAll("[data-sv-pay]").forEach((row) => {
    row.addEventListener("click", () => {
      const p = mine.find((x) => x.Id === row.getAttribute("data-sv-pay"));
      const sec = state.cash.sections.find((s) => s.Id === p?.SectionId) || { Name: p?.SectionName || "Receipt" };
      if (p) openReceiptModal(room || { Name: state.orgConfig?.Name, OrganizationSubtitle: state.orgConfig?.Subtitle, IsArchived: true }, sec, p);
    });
  });
}

/* ---------- Settings / Theme / Backup Tab ---------- */
function renderSettings(main, room) {
  main.innerHTML = `
    <div class="topbar"><h2 style="margin:0;">Settings, Themes &amp; Backups</h2></div>
    <div class="grid-2" style="align-items:start;">
      <div class="card stack">
        <h3 style="margin:0;">Active Room Settings</h3>
        <div class="field"><label class="field-label">Room Name</label><div class="input-box"><input type="text" id="set-rname" value="${esc(room.Name)}" /></div></div>
        <div class="field"><label class="field-label">Organization Subtitle</label><div class="input-box"><input type="text" id="set-rsub" value="${esc(room.OrganizationSubtitle)}" /></div></div>
        <div class="field"><label class="field-label">Receipt Prefix</label><div class="input-box"><input type="text" id="set-rpre" value="${esc(room.ReceiptPrefix)}" /></div></div>
        <div class="field"><label class="field-label">Receipt Footer Note</label><div class="input-box"><input type="text" id="set-rfoot" value="${esc(room.ReceiptFooterNote)}" /></div></div>
        <label class="row-gap" style="cursor:pointer;"><input type="checkbox" id="set-req-proof" ${room.RequireProofPhotoForOnline ? "checked" : ""} /><span>Require Proof Photo for Online Payments</span></label>
        <label class="row-gap" style="cursor:pointer;"><input type="checkbox" id="set-archived" ${room.IsArchived ? "checked" : ""} /><span>Archive Room (Read-Only)</span></label>
        <div class="row-gap">
          <button type="button" class="btn btn-primary" id="set-save-room">Save Room Settings</button>
          <button type="button" class="btn btn-secondary" id="set-switch-room">Switch / Create Room</button>
        </div>
      </div>

      <div class="stack">
        <div class="card stack">
          <h3 style="margin:0;">Appearance</h3>
          <div class="segmented-track cols-3">
            ${["system", "light", "dark"].map((m) => `<button type="button" class="seg-btn ${state.theme.mode === m ? "active" : ""}" data-tmode="${m}">${m[0].toUpperCase() + m.slice(1)}</button>`).join("")}
          </div>
          <label class="row-gap" style="cursor:pointer;"><input type="checkbox" id="set-amoled" ${state.theme.amoled ? "checked" : ""} /><span>AMOLED Pure Black (Dark Mode)</span></label>
          <div class="chips-row">
            ${PALETTES.map((p) => `<button type="button" class="chip-btn ${state.theme.palette === p.id ? "active" : ""}" data-tpal="${p.id}">${esc(p.name)}</button>`).join("")}
          </div>
        </div>

        <div class="card stack">
          <h3 style="margin:0;">Portable JSON Backup (Android / Windows Compatible)</h3>
          <div class="muted small">Move workspaces between this laptop web app and the mobile app with intact HMAC QR signatures.</div>
          <div class="row-gap">
            <button type="button" class="btn btn-accent" id="btn-export-json"><span class="material-symbols-rounded">download</span><span>Export Backup</span></button>
            <label class="btn btn-secondary" style="cursor:pointer;">
              <span class="material-symbols-rounded">upload_file</span><span>Restore JSON</span>
              <input type="file" id="inp-import-json" accept=".json,application/json" style="display:none;" />
            </label>
          </div>
        </div>
      </div>
    </div>
  `;

  document.getElementById("set-save-room")?.addEventListener("click", async () => {
    room.Name = document.getElementById("set-rname").value.trim() || room.Name;
    room.OrganizationSubtitle = document.getElementById("set-rsub").value.trim();
    room.ReceiptPrefix = document.getElementById("set-rpre").value.trim().toUpperCase() || "RCP";
    room.ReceiptFooterNote = document.getElementById("set-rfoot").value.trim();
    room.RequireProofPhotoForOnline = document.getElementById("set-req-proof").checked;
    room.IsArchived = document.getElementById("set-archived").checked;
    room.UpdatedAt = nowTicksPair().num;
    await saveWorkspaceItem("rooms", room);
    await addAudit(room.Id, null, room.Name, null, "ROOM_SETTINGS_UPDATED", "Updated room branding & settings.");
    await reloadData();
    renderSettings(main, room);
    alert("Room settings saved.");
  });
  document.getElementById("set-switch-room")?.addEventListener("click", openRoomSwitcherModal);

  main.querySelectorAll("[data-tmode]").forEach((b) => b.addEventListener("click", () => {
    state.theme.mode = b.getAttribute("data-tmode");
    applyTheme();
    renderSettings(main, room);
  }));
  main.querySelectorAll("[data-tpal]").forEach((b) => b.addEventListener("click", () => {
    state.theme.palette = b.getAttribute("data-tpal");
    applyTheme();
    renderSettings(main, room);
  }));
  document.getElementById("set-amoled")?.addEventListener("change", (e) => {
    state.theme.amoled = e.target.checked;
    applyTheme();
  });

  document.getElementById("btn-export-json")?.addEventListener("click", () => exportRoomBackup(room));
  document.getElementById("inp-import-json")?.addEventListener("change", async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    try {
      const txt = await file.text();
      const b = parsePortableBackupJson(txt);
      await saveWorkspaceItem("rooms", b.Room, b.RoomSigningSecret || null);
      if (b.RoomSigningSecret) await setSecret(b.Room.Id, b.RoomSigningSecret);
      await saveWorkspaceItems("sections", b.Sections);
      await saveWorkspaceItems("payments", b.Payments);
      await saveWorkspaceItems("expenses", b.Expenses);
      await saveWorkspaceItems("disbursements", b.Disbursements || []);
      await saveWorkspaceItems("roster", b.RosterStudents);
      await saveWorkspaceItems("turnovers", b.CashTurnovers);
      await saveWorkspaceItems("audits", b.AuditLogs);
      state.activeRoomId = b.Room.Id;
      localStorage.setItem("pt_web_room_id", b.Room.Id);
      await reloadData();
      alert(`Restored "${b.Room.Name}" (${b.Payments?.length || 0} receipts).`);
      goNav("home");
    } catch (err) {
      alert("Backup restore failed: " + err.message);
    }
  });
}

async function exportRoomBackup(room) {
  const secret = (await getSecret(room.Id)) || "";
  const rId = room.Id;
  const json = buildPortableBackupJson(
    room,
    secret,
    state.cash.sections.filter((s) => s.RoomId === rId),
    state.cash.payments.filter((p) => p.RoomId === rId),
    state.cash.expenses.filter((e) => e.RoomId === rId),
    state.cash.roster.filter((r) => r.RoomId === rId),
    state.cash.turnovers.filter((t) => t.RoomId === rId),
    state.cash.audits.filter((a) => a.RoomId === rId),
    state.cash.disbursements.filter((d) => d.RoomId === rId)
  );
  const name = `PaymentTracker_Backup_${new Date().toISOString().slice(0, 10)}.json`;
  downloadTextFile(json, name);
}

async function openRoomSwitcherModal() {
  if (state.mode === "cloud" && state.user && navigator.onLine) {
    await syncWorkspaceAll().catch(() => {});
    await reloadData();
  }
  showModal(`
    <h3 style="margin-top:0;">Switch or Create Room</h3>
    <div class="stack">
      ${state.cash.rooms.map((r) => `
        <div class="card choice-card" data-pick-room="${r.Id}" style="padding:14px;">
          <div style="flex:1;min-width:0;">
            <strong>${esc(r.Name)}</strong>
            <div class="muted small mono">${esc(r.RoomKey)} ${r.IsArchived ? "· Archived" : ""}</div>
          </div>
          <div style="display:flex;align-items:center;gap:8px;flex-shrink:0;">
            ${r.Id === state.activeRoomId ? `<span class="pill ok">Active</span>` : ""}
            <button type="button" class="btn btn-ghost btn-sm" data-delete-room="${r.Id}" title="Delete Room" aria-label="Delete ${esc(r.Name)}" style="color:var(--danger);padding:4px 8px;">
              <span class="material-symbols-rounded" style="font-size:19px;">delete</span>
            </button>
          </div>
        </div>`).join("")}
      <form id="mdl-new-room" class="row-gap" style="margin-top:8px;">
        <div class="input-box" style="flex:1;"><input type="text" id="mnr-name" placeholder="New Room Name (e.g., CCS Council)" required /></div>
        <button type="submit" class="btn btn-primary">Create</button>
      </form>
    </div>
  `);
  document.querySelectorAll("[data-pick-room]").forEach((el) => {
    el.addEventListener("click", () => {
      state.activeRoomId = el.getAttribute("data-pick-room");
      localStorage.setItem("pt_web_room_id", state.activeRoomId);
      closeModal();
      goNav("home");
    });
  });
  document.querySelectorAll("[data-delete-room]").forEach((btn) => {
    btn.addEventListener("click", async (e) => {
      e.stopPropagation();
      const id = btn.getAttribute("data-delete-room");
      const room = state.cash.rooms.find((r) => r.Id === id);
      if (!room) return;
      const folderCount = state.cash.sections.filter((s) => s.RoomId === id).length;
      const receiptCount = state.cash.payments.filter((p) => p.RoomId === id).length;
      const msg = folderCount > 0 || receiptCount > 0
        ? `Delete "${room.Name}" (${room.RoomKey})? It contains ${folderCount} folder(s) and ${receiptCount} receipt(s). This removes it across your synced devices.`
        : `Delete empty room "${room.Name}" (${room.RoomKey})? This removes it across your synced devices.`;
      if (!confirm(msg)) return;

      room.IsDeleted = true;
      room.UpdatedAt = nowTicksPair().num;
      await saveWorkspaceItem("rooms", room);
      await reloadData();

      if (state.activeRoomId === id || !state.cash.rooms.some((r) => r.Id === state.activeRoomId)) {
        state.activeRoomId = state.cash.rooms[0]?.Id || null;
        if (state.activeRoomId) {
          localStorage.setItem("pt_web_room_id", state.activeRoomId);
        } else {
          localStorage.removeItem("pt_web_room_id");
        }
      }

      if (state.cash.rooms.length === 0) {
        closeModal();
        await ensureDefaultWorkspace("Personal Ledger");
        goNav("home");
      } else {
        renderView();
        openRoomSwitcherModal();
      }
    });
  });
  document.getElementById("mdl-new-room")?.addEventListener("submit", async (e) => {
    e.preventDefault();
    const ticks = nowTicksPair();
    const actor = actorMeta();
    const { saltBase64, hashHex } = await pbkdf2HashPassword(randomHex(8));
    const roomId = crypto.randomUUID();
    const room = {
      Id: roomId, CreatedAt: ticks.num, UpdatedAt: ticks.num, SyncState: 0, IsDeleted: false,
      Name: document.getElementById("mnr-name").value.trim(), OrganizationSubtitle: "Web Ledger",
      RoomKey: generateRoomKey(), PasswordHash: hashHex, PasswordSalt: saltBase64,
      OwnerUserId: actor.id, OwnerName: actor.name, IsLocked: false, RequireApproval: true,
      IsArchived: false, ReceiptPrefix: "RCP", ReceiptFooterNote: "",
      EnabledPaymentModes: "Cash,GCash,Maya,GoTyme,Bank Transfer,Other Online",
      RequireProofPhotoForOnline: false, DefaultJoinRole: 1, IsLocalWorkspace: state.mode !== "cloud"
    };
    const roomSecret = randomHex(32);
    await setSecret(roomId, roomSecret);
    await saveWorkspaceItem("rooms", room, roomSecret);
    state.activeRoomId = roomId;
    localStorage.setItem("pt_web_room_id", roomId);
    await reloadData();
    closeModal();
    goNav("home");
  });
}

/* ---------- Ledger Assistant (Grounded RAG FAB) ---------- */
const isLocalWebHost = ["localhost", "127.0.0.1"].includes(window.location.hostname);
const storedAssistantSrv = (localStorage.getItem("pt_server_url") || "").trim().replace(/\/$/, "");
const assistantState = {
  open: false,
  busy: false,
  editingServer: false,
  serverUrl: storedAssistantSrv || (isLocalWebHost ? "http://localhost:5210" : ""),
  quota: null,
  messages: []
};

const ASSISTANT_STARTERS = [
  "How much did we collect in total?",
  "Who still owes fees in our folders?",
  "Show refunds and disbursements",
  "Top collection categories"
];

function updateAssistantFabState() {
  const fab = document.getElementById("assistant-fab");
  if (!fab) return;
  const serverBlocked = Boolean(assistantState.quota && assistantState.quota.serverOnlyBlocked);
  fab.classList.toggle("disabled", serverBlocked);
  fab.title = serverBlocked
    ? (assistantState.quota.disabledReason || "Unavailable")
    : "Ask your ledger";
}

async function getAssistantBearerToken() {
  if (state.mode === "cloud" && state.user) {
    return await state.user.getIdToken().catch(() => null);
  }
  return null;
}

async function refreshAssistantQuota() {
  const label = document.getElementById("assistant-quota-label");
  if (assistantState.serverUrl) {
    const token = await getAssistantBearerToken();
    if (token && navigator.onLine) {
      try {
        const ctrl = new AbortController();
        const tid = setTimeout(() => ctrl.abort(), 3500);
        const r = await fetch(`${assistantState.serverUrl.replace(/\/$/, "")}/assistant/quota?roomId=${encodeURIComponent(state.activeRoomId || "")}`, {
          headers: { Authorization: `Bearer ${token}` },
          signal: ctrl.signal
        });
        clearTimeout(tid);
        if (r.ok) {
          assistantState.quota = await r.json();
          if (label && assistantState.quota) {
            const rem = Math.max(0, (assistantState.quota.limit || 20) - (assistantState.quota.used || 0));
            label.textContent = `${rem} / ${assistantState.quota.limit} left · ${assistantState.quota.planLabel || "Free"}`;
          }
          updateAssistantFabState();
          return;
        }
      } catch {
        // Remote server unreachable -> fall back to built-in grounded ledger assistant
      }
    }
  }
  assistantState.quota = null;
  if (label) label.textContent = `${state.entitlement?.label || "Grounded Assistant"} · Ready`;
  updateAssistantFabState();
}

function answerLedgerQuestionLocally(rawQuestion) {
  const q = String(rawQuestion || "").trim();
  const ql = q.toLowerCase();
  const room = activeRoom();
  if (!room) {
    return {
      text: "No active room is selected yet. Open Switch Room or create a room first.",
      citations: []
    };
  }

  const roomSecs = state.cash.sections.filter((s) => s.RoomId === room.Id && !s.IsDeleted);
  const roomPays = state.cash.payments.filter((p) => p.RoomId === room.Id && !p.IsDeleted && Number(p.Status) !== 2);
  const roomExps = state.cash.expenses.filter((e) => e.RoomId === room.Id && !e.IsDeleted && Number(e.Status) !== 1);
  const roomDisbs = state.cash.disbursements.filter((d) => d.RoomId === room.Id && !d.IsDeleted && Number(d.Status) !== 1);
  const roomRoster = state.cash.roster.filter((r) => r.RoomId === room.Id && !r.IsDeleted);

  const gross = roomPays.reduce((s, p) => s + Number(p.Amount || 0), 0);
  const todayPays = roomPays.filter((p) => isSameLocalDay(p.CreatedAt));
  const todayGross = todayPays.reduce((s, p) => s + Number(p.Amount || 0), 0);
  const expTotal = roomExps.reduce((s, e) => s + Number(e.Amount || 0), 0);
  const disbTotal = roomDisbs.reduce((s, d) => s + Number(d.Amount || 0), 0);
  const refundTotal = roomDisbs.filter((d) => Number(d.Type) === 1).reduce((s, d) => s + Number(d.Amount || 0), 0);
  const netBalance = gross - expTotal - disbTotal;
  const cashOnHand = calcRoomCashOnHand(room.Id);

  const secStats = roomSecs.map((sec) => {
    const pays = roomPays.filter((p) => p.SectionId === sec.Id);
    const exps = roomExps.filter((e) => e.SectionId === sec.Id);
    const roster = roomRoster.filter((r) => r.SectionId === sec.Id);
    const paidNums = new Set(pays.map((p) => (p.StudentNumber || "").trim().toLowerCase()).filter(Boolean));
    const paidNames = new Set(pays.map((p) => `${p.FirstName || ""} ${p.LastName || ""}`.trim().toLowerCase()).filter(Boolean));
    const unpaid = roster.filter((r) => {
      const sn = (r.StudentNumber || "").trim().toLowerCase();
      const fn = `${r.FirstName || ""} ${r.LastName || ""}`.trim().toLowerCase();
      return (!sn || !paidNums.has(sn)) && !paidNames.has(fn);
    });
    const partial = pays.filter((p) => Number(p.Status) === 1 && Number(p.RemainingBalance || 0) > 0);
    return {
      sec,
      collected: pays.reduce((s, p) => s + Number(p.Amount || 0), 0),
      exp: exps.reduce((s, e) => s + Number(e.Amount || 0), 0),
      receiptCount: pays.length,
      rosterCount: roster.length,
      unpaid,
      partial
    };
  });
  const topCitations = secStats.slice(0, 4).map((x) => ({ label: x.sec.Name, sectionId: x.sec.Id }));

  // 1. Greeting or general help
  if (/^(hi|hello|hey|yo|good\s+(morning|afternoon|evening)|help|what'?s\s+wrong|test)\b[!?.\s]*$/i.test(ql)) {
    return {
      text: `Hi! I'm connected directly to your **${room.Name}** ledger.\n• Gross Collected: **${formatPhp(gross)}** (${roomPays.length} receipt(s))\n• Net Balance: **${formatPhp(netBalance)}**\n• Folders: ${roomSecs.length}\n\nAsk about totals, unpaid students, refunds, expenses, a folder name, or a receipt/student name.`,
      citations: topCitations
    };
  }

  // 2. Direct lookup by Receipt No. or specific Student/Payee name
  const rcpMatch = q.match(/\bRCP-[A-Z0-9-]+\b/i);
  if (rcpMatch) {
    const hit = roomPays.find((p) => (p.ReceiptNo || "").toLowerCase() === rcpMatch[0].toLowerCase());
    if (hit) {
      return {
        text: `Receipt **${hit.ReceiptNo}** (${hit.SectionName || "Folder"}):\n• Payer: ${hit.FirstName} ${hit.LastName}${hit.StudentNumber ? ` (${hit.StudentNumber})` : ""}\n• Amount: **${formatPhp(hit.Amount)}** via ${hit.PaymentMode}\n• Status: ${Number(hit.Status) === 1 ? `Partial (Bal: ${formatPhp(hit.RemainingBalance)})` : "Paid"}\n• Date: ${ticksToDateStr(hit.CreatedAt)}`,
        citations: hit.SectionId ? [{ label: hit.SectionName || "Open Folder", sectionId: hit.SectionId }] : []
      };
    }
    return { text: `No active receipt matching **${rcpMatch[0].toUpperCase()}** was found in "${room.Name}".`, citations: [] };
  }

  // 3. Match a specific folder mentioned by name
  const matchedSec = secStats.find((x) => x.sec.Name && x.sec.Name.length >= 2 && ql.includes(x.sec.Name.toLowerCase()));
  if (matchedSec) {
    const s = matchedSec;
    return {
      text: `Folder **${s.sec.Name}**:\n• Collected: **${formatPhp(s.collected)}** (${s.receiptCount} receipt(s))\n• Expenses: ${formatPhp(s.exp)}\n• Target Fee: ${formatPhp(s.sec.TargetFeeAmount || 0)}\n• Unpaid Roster: ${s.unpaid.length}${s.partial.length ? ` · Partial: ${s.partial.length}` : ""}`,
      citations: [{ label: s.sec.Name, sectionId: s.sec.Id }]
    };
  }

  // 4. Unpaid / owes / partial balances / roster
  if (/\b(unpaid|owe|owes|owing|partial|balance|not\s+paid|debt|roster)\b/i.test(ql) && !/\bnet\s+balance|fund\s+balance\b/i.test(ql)) {
    const unpaidRows = [];
    const partialRows = [];
    const cites = [];
    for (const s of secStats) {
      if (s.unpaid.length || s.partial.length) cites.push({ label: s.sec.Name, sectionId: s.sec.Id });
      for (const r of s.unpaid.slice(0, 6)) {
        unpaidRows.push(`• ${r.FirstName} ${r.LastName}${r.StudentNumber ? ` (${r.StudentNumber})` : ""} — ${s.sec.Name}`);
      }
      for (const p of s.partial.slice(0, 6)) {
        partialRows.push(`• ${p.FirstName} ${p.LastName}: owes **${formatPhp(p.RemainingBalance)}** (${s.sec.Name})`);
      }
    }
    if (!unpaidRows.length && !partialRows.length) {
      return {
        text: roomRoster.length
          ? `Everyone on the roster (${roomRoster.length} student(s)) in **${room.Name}** is paid with no partial balances!`
          : `No unpaid roster students or partial balances found in **${room.Name}** (${roomSecs.length} folder(s), ${roomPays.length} receipt(s)).`,
        citations: topCitations
      };
    }
    const parts = [];
    if (partialRows.length) parts.push(`**Partial Balances (${partialRows.length}):**\n${partialRows.join("\n")}`);
    if (unpaidRows.length) parts.push(`**Unpaid Roster (${unpaidRows.length}+):**\n${unpaidRows.join("\n")}`);
    return { text: parts.join("\n\n"), citations: cites.slice(0, 4) };
  }

  // 5. Refunds & disbursements
  if (/\b(refund|refunds|disburse|disbursement|disbursements|release|released|releases|payout)\b/i.test(ql)) {
    if (!roomDisbs.length) {
      return { text: `There are no refunds or cash releases recorded in **${room.Name}** yet (**${formatPhp(0)}**).`, citations: topCitations };
    }
    const recent = roomDisbs.slice().sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt)).slice(0, 6)
      .map((d) => `• ${Number(d.Type) === 1 ? "Refund" : "Release"} to ${d.PayeeName}: **${formatPhp(d.Amount)}** (${d.Reason || "—"})`);
    return {
      text: `**Disbursements & Refunds (${room.Name}):**\n• Total Released: **${formatPhp(disbTotal)}** (${roomDisbs.length} record(s))\n• Refunds Subset: **${formatPhp(refundTotal)}**\n\n${recent.join("\n")}`,
      citations: topCitations
    };
  }

  // 6. Expenses
  if (/\b(expense|expenses|spent|spending|cost|costs)\b/i.test(ql)) {
    if (!roomExps.length) {
      return { text: `No expenses have been recorded in **${room.Name}** yet (**${formatPhp(0)}**).`, citations: topCitations };
    }
    const recent = roomExps.slice().sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt)).slice(0, 6)
      .map((e) => `• ${e.Title || e.Category}: **${formatPhp(e.Amount)}** (${e.SectionName || "General"})`);
    return {
      text: `**Expenses (${room.Name}):** **${formatPhp(expTotal)}** across ${roomExps.length} item(s)\n\n${recent.join("\n")}`,
      citations: topCitations
    };
  }

  // 7. Top categories / purposes / payment modes
  if (/\b(top|category|categories|purpose|purposes|mode|modes|gcash|maya|gotyme|bank|cash\s+vs)\b/i.test(ql)) {
    if (!roomPays.length) {
      return { text: `No payments recorded in **${room.Name}** yet to break down by category or mode.`, citations: topCitations };
    }
    const byPurpose = new Map();
    const byMode = new Map();
    for (const p of roomPays) {
      const k = (p.Purpose || "General").trim();
      byPurpose.set(k, (byPurpose.get(k) || 0) + Number(p.Amount || 0));
      const m = (p.PaymentMode || "Cash").trim();
      byMode.set(m, (byMode.get(m) || 0) + Number(p.Amount || 0));
    }
    const topP = [...byPurpose.entries()].sort((a, b) => b[1] - a[1]).slice(0, 5)
      .map(([k, v]) => `• ${k}: **${formatPhp(v)}**`);
    const topM = [...byMode.entries()].sort((a, b) => b[1] - a[1])
      .map(([k, v]) => `• ${k}: **${formatPhp(v)}**`);
    return {
      text: `**Top Categories (${room.Name}):**\n${topP.join("\n")}\n\n**By Payment Mode:**\n${topM.join("\n")}`,
      citations: topCitations
    };
  }

  // 8. Folders overview
  if (/\b(folder|folders|section|sections)\b/i.test(ql)) {
    if (!secStats.length) {
      return { text: `No collection folders have been created in **${room.Name}** yet. Click **New Folder** on Home or Ledger to create one.`, citations: [] };
    }
    const lines = secStats.slice(0, 8).map((s) =>
      `• **${s.sec.Name}**: ${formatPhp(s.collected)} (${s.receiptCount} receipt(s)${s.unpaid.length ? `, ${s.unpaid.length} unpaid` : ""})`
    );
    return {
      text: `**Folders in ${room.Name} (${secStats.length}):**\n${lines.join("\n")}`,
      citations: topCitations
    };
  }

  // 9. Totals / collections / general fallback summary
  const baseSummary = `**${room.Name} Summary:**\n• Gross Collected: **${formatPhp(gross)}** (${roomPays.length} receipt(s); today: ${formatPhp(todayGross)} / ${todayPays.length})\n• Expenses: ${formatPhp(expTotal)} · Releases: ${formatPhp(disbTotal)}\n• Net Fund Balance: **${formatPhp(netBalance)}**\n• Cash on Hand: ${formatPhp(cashOnHand)}\n• Active Folders: ${roomSecs.length}`;
  if (secStats.length > 0 && /\b(collect|collected|total|gross|net|balance|today|how\s+much|summary)\b/i.test(ql)) {
    const folderLines = secStats.slice(0, 4).map((s) => `• ${s.sec.Name}: **${formatPhp(s.collected)}** (${s.receiptCount} receipts)`);
    return {
      text: `${baseSummary}\n\n**By Folder:**\n${folderLines.join("\n")}`,
      citations: topCitations
    };
  }
  return { text: baseSummary, citations: topCitations };
}

function formatAssistantText(raw) {
  return esc(String(raw ?? "").trim())
    .replace(/\*\*(.+?)\*\*/g, "<strong>$1</strong>")
    .replace(/(^|[^\*])\*([^\*\n]+?)\*/g, "$1<em>$2</em>");
}

function renderAssistantBody() {
  const body = document.getElementById("assistant-body");
  if (!body) return;
  if (assistantState.editingServer) {
    body.innerHTML = `
      <div class="card stack" style="padding:12px;gap:8px;">
        <strong class="small">Custom Ledger Server (Optional)</strong>
        <div class="small muted">Leave blank to use the built-in Grounded Ledger Assistant, or enter a running PaymentTracker.Server URL for cloud LLM responses:</div>
        <input id="assistant-srv-input" class="input-box" style="min-height:38px;padding:6px 10px;" placeholder="http://localhost:5210 (optional)" value="${esc(assistantState.serverUrl)}" />
        <div style="display:flex;gap:8px;">
          <button type="button" class="btn btn-accent btn-sm" id="assistant-srv-save">Save</button>
          <button type="button" class="btn btn-secondary btn-sm" id="assistant-srv-cancel">Cancel</button>
        </div>
      </div>`;
    document.getElementById("assistant-srv-save")?.addEventListener("click", async () => {
      const val = (document.getElementById("assistant-srv-input")?.value || "").trim().replace(/\/$/, "");
      assistantState.serverUrl = val;
      assistantState.editingServer = false;
      localStorage.setItem("pt_server_url", val);
      await refreshAssistantQuota();
      renderAssistantBody();
    });
    document.getElementById("assistant-srv-cancel")?.addEventListener("click", () => {
      assistantState.editingServer = false;
      renderAssistantBody();
    });
    return;
  }

  let html = "";
  if (assistantState.serverUrl && assistantState.quota && !assistantState.quota.consentAccepted) {
    html += `
      <div class="card stack" style="padding:12px;gap:8px;">
        <strong class="small">Privacy &amp; AI Disclosure</strong>
        <div class="small muted">Ledger Assistant sends summarized ledger records (receipt numbers, amounts, minimized initials) to your server AI endpoint. Totals are computed deterministically by the server.</div>
        <button type="button" class="btn btn-accent btn-sm" id="assistant-accept-consent">Accept &amp; Enable Assistant</button>
      </div>`;
  } else {
    if (assistantState.messages.length === 0) {
      html += `<div class="small muted">Try asking:</div>`;
      html += ASSISTANT_STARTERS.map((q) =>
        `<button type="button" class="btn btn-secondary btn-sm assistant-starter" data-q="${esc(q)}" style="justify-content:flex-start;text-align:left;height:auto;padding:8px 10px;">${esc(q)}</button>`
      ).join("");
    }
    html += assistantState.messages.map((m) => {
      const citationsHtml = m.citations?.length
        ? `<div class="citation-row">${m.citations.map((c) => `<button type="button" class="citation-chip" data-sec="${esc(c.sectionId || "")}">${esc(c.label)}</button>`).join("")}</div>`
        : "";
      return `<div class="assistant-msg ${m.isUser ? "user" : "bot"}"><div class="assistant-msg-text">${formatAssistantText(m.text)}</div>${citationsHtml}</div>`;
    }).join("");
  }
  body.innerHTML = html;
  body.scrollTop = body.scrollHeight;

  document.getElementById("assistant-accept-consent")?.addEventListener("click", async () => {
    const token = await getAssistantBearerToken();
    if (!token) return;
    await fetch(`${assistantState.serverUrl}/assistant/consent`, { method: "POST", headers: { Authorization: `Bearer ${token}` } }).catch(() => {});
    await refreshAssistantQuota();
    renderAssistantBody();
  });
  body.querySelectorAll(".assistant-starter").forEach((b) => b.addEventListener("click", () => askAssistant(b.dataset.q)));
  body.querySelectorAll(".citation-chip").forEach((b) => b.addEventListener("click", () => {
    assistantState.open = false;
    document.getElementById("assistant-sheet")?.classList.add("hidden");
    if (b.dataset.sec) {
      goNav("ledger", b.dataset.sec);
    } else {
      goNav("ledger", null);
    }
  }));
}

async function askAssistant(question) {
  if (!question || assistantState.busy) return;
  assistantState.messages.push({ isUser: true, text: question, citations: [] });
  assistantState.busy = true;
  renderAssistantBody();

  try {
    if (assistantState.serverUrl && navigator.onLine) {
      const token = await getAssistantBearerToken();
      if (token) {
        try {
          const ctrl = new AbortController();
          const tid = setTimeout(() => ctrl.abort(), 6000);
          const resp = await fetch(`${assistantState.serverUrl}/assistant/ask`, {
            method: "POST",
            headers: { "Content-Type": "application/json", Authorization: `Bearer ${token}` },
            body: JSON.stringify({ question, roomId: state.activeRoomId || null, crossRoom: false }),
            signal: ctrl.signal
          });
          clearTimeout(tid);
          const data = await resp.json().catch(() => ({}));
          if (resp.ok) {
            if (data.quota) assistantState.quota = data.quota;
            assistantState.messages.push({ isUser: false, text: data.answer || "No response.", citations: data.citations || [] });
            await refreshAssistantQuota();
            return;
          }
          if (resp.status === 429 || resp.status === 403) {
            assistantState.messages.push({ isUser: false, text: data.message || `Error (${resp.status})`, citations: [] });
            return;
          }
        } catch {
          // Server unreachable -> transparently fall back to built-in grounded assistant
        }
      }
    }

    const local = answerLedgerQuestionLocally(question);
    assistantState.messages.push({ isUser: false, text: local.text, citations: local.citations });
    const label = document.getElementById("assistant-quota-label");
    if (label) label.textContent = "Grounded Assistant · Active";
  } finally {
    assistantState.busy = false;
    renderAssistantBody();
  }
}

document.getElementById("assistant-fab")?.addEventListener("click", async () => {
  const sheet = document.getElementById("assistant-sheet");
  if (!sheet) return;
  assistantState.open = sheet.classList.contains("hidden");
  sheet.classList.toggle("hidden", !assistantState.open);
  if (assistantState.open) {
    await refreshAssistantQuota();
    renderAssistantBody();
  }
});
document.getElementById("assistant-srv-btn")?.addEventListener("click", () => {
  assistantState.editingServer = !assistantState.editingServer;
  renderAssistantBody();
});
document.getElementById("assistant-close")?.addEventListener("click", () => {
  assistantState.open = false;
  document.getElementById("assistant-sheet")?.classList.add("hidden");
});
document.getElementById("assistant-form")?.addEventListener("submit", (e) => {
  e.preventDefault();
  const inp = document.getElementById("assistant-input");
  const q = (inp?.value || "").trim();
  if (!q) return;
  inp.value = "";
  askAssistant(q);
});
window.addEventListener("online", updateAssistantFabState);
window.addEventListener("offline", updateAssistantFabState);
updateAssistantFabState();
