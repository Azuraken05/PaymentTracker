import {
  buildStudentIdentityKey,
  computePaymentSignature,
  computeTurnoverSignature,
  downloadReceiptPng,
  formatPhp,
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
  validateStudentNumber,
  verifyPaymentSignature,
  verifyTurnoverSignature
} from "./crypto.js?v=3";
import {
  compressImageFile,
  fetchEntitlementSummary,
  firebaseForgotPassword,
  firebaseLogin,
  firebaseRefreshVerified,
  firebaseRegister,
  firebaseResendVerification,
  firebaseSignOut,
  getSecret,
  idbGetAll,
  idbPut,
  idbPutMany,
  onFirebaseAuthChange,
  setSecret,
  uploadProofToCloudinary
} from "./db.js?v=3";
import {
  buildPortableBackupJson,
  downloadTextFile,
  exportSectionWorkbook,
  parsePortableBackupJson
} from "./export.js?v=3";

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
  mode: localStorage.getItem("pt_web_mode") || null, // "guest" | "cloud" | null
  user: null,
  entitlement: { label: "Guest (Local)", isPro: false },
  nav: "home",
  activeRoomId: localStorage.getItem("pt_web_room_id") || null,
  activeSectionId: null,
  folderTab: "payments",
  statusFilter: "All",
  searchText: "",
  auditCategory: "All",
  auditSearch: "",
  use24h: localStorage.getItem("pt_web_24h") === "1",
  guestBannerDismissed: localStorage.getItem("pt_web_guest_banner") === "1",
  theme: JSON.parse(localStorage.getItem("pt_web_theme") || '{"palette":"navy","mode":"light","amoled":false}'),
  denoms: Object.fromEntries(DENOMINATIONS.map((d) => [d, 0])),
  cash: { rooms: [], sections: [], payments: [], expenses: [], roster: [], turnovers: [], audits: [] },
  authIsSignup: false,
  scannerStream: null,
  scannerRaf: null
};

let clockInterval = null;
let deferredInstallPrompt = null;

if ("serviceWorker" in navigator) {
  navigator.serviceWorker.register("/sw.js").catch(() => {});
}

window.addEventListener("beforeinstallprompt", (e) => {
  e.preventDefault();
  deferredInstallPrompt = e;
  document.getElementById("btn-install-pwa")?.classList.remove("hidden");
});

document.getElementById("btn-install-pwa")?.addEventListener("click", async () => {
  if (!deferredInstallPrompt) return;
  deferredInstallPrompt.prompt();
  await deferredInstallPrompt.userChoice;
  deferredInstallPrompt = null;
  document.getElementById("btn-install-pwa")?.classList.add("hidden");
});

function applyTheme() {
  const pal = PALETTES.find((p) => p.id === state.theme.palette) || PALETTES[0];
  const prefersDark = window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches;
  const isDark = state.theme.mode === "dark" || (state.theme.mode === "system" && prefersDark);
  const t = isDark ? { ...pal.dark } : { ...pal.light };
  if (isDark && state.theme.amoled) t.surface = "#000000";

  const root = document.documentElement.style;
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
  localStorage.setItem("pt_web_theme", JSON.stringify(state.theme));
}
applyTheme();

async function reloadData() {
  const [rooms, sections, payments, expenses, roster, turnovers, audits] = await Promise.all([
    idbGetAll("rooms"),
    idbGetAll("sections"),
    idbGetAll("payments"),
    idbGetAll("expenses"),
    idbGetAll("roster"),
    idbGetAll("turnovers"),
    idbGetAll("audits")
  ]);
  state.cash = {
    rooms: rooms.filter((r) => !r.IsDeleted),
    sections: sections.filter((s) => !s.IsDeleted),
    payments: payments.filter((p) => !p.IsDeleted),
    expenses: expenses.filter((e) => !e.IsDeleted),
    roster: roster.filter((r) => !r.IsDeleted),
    turnovers: turnovers.filter((t) => !t.IsDeleted),
    audits: audits.filter((a) => !a.IsDeleted).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt))
  };
}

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
  await setSecret(roomId, randomHex(32));
  await idbPut("rooms", room);
  await addAudit(room.Id, null, room.Name, null, "ROOM_CREATED", `Initialized workspace "${room.Name}".`);
  state.activeRoomId = roomId;
  localStorage.setItem("pt_web_room_id", roomId);
  await reloadData();
  return room;
}

async function addAudit(roomId, sectionId, sectionName, receiptNo, actionType, details) {
  const ticks = nowTicksPair();
  const actor = actorMeta();
  await idbPut("audits", {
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

function calcFolderFinancials(section, allSections, roomPayments, roomExpenses) {
  const directGross = roomPayments
    .filter((p) => p.SectionId === section.Id && p.Status !== 2)
    .reduce((s, p) => s + Number(p.Amount || 0), 0);
  const directExp = roomExpenses
    .filter((e) => e.SectionId === section.Id && e.Status !== 1)
    .reduce((s, e) => s + Number(e.Amount || 0), 0);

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
  return { gross, expenses: directExp, net: gross - directExp, mergedGross, mergedCount };
}

function calcRoomCashOnHand(roomId) {
  const cashIn = state.cash.payments
    .filter((p) => p.RoomId === roomId && p.Status !== 2 && p.PaymentMode.toLowerCase() === "cash")
    .reduce((s, p) => s + Number(p.Amount || 0), 0);
  const cashOut = state.cash.expenses
    .filter((e) => e.RoomId === roomId && e.Status !== 1 && e.PaidFromCash)
    .reduce((s, e) => s + Number(e.Amount || 0), 0);
  return cashIn - cashOut;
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
  await ensureDefaultWorkspace(firstName);
  if (state.mode === "cloud" && state.user) {
    state.entitlement = await fetchEntitlementSummary(state.user);
  } else {
    state.entitlement = { label: "Guest (Local)", isPro: false };
  }
  renderView();
}

document.getElementById("btn-guest").addEventListener("click", async () => {
  state.mode = "guest";
  localStorage.setItem("pt_web_mode", "guest");
  await enterShell();
});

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
  } else if (state.mode === "guest") {
    await enterShell();
  } else {
    showWelcome();
  }
});

/* ---------- Navigation ---------- */
document.querySelectorAll(".nav-item").forEach((btn) => {
  btn.addEventListener("click", () => {
    state.nav = btn.getAttribute("data-nav");
    if (state.nav !== "ledger") state.activeSectionId = null;
    if (state.nav !== "scan") stopScanner();
    document.querySelectorAll(".nav-item").forEach((b) => b.classList.toggle("active", b === btn));
    renderView();
  });
});

function goNav(nav, sectionId = null) {
  state.nav = nav;
  state.activeSectionId = sectionId;
  if (nav !== "scan") stopScanner();
  document.querySelectorAll(".nav-item").forEach((b) => b.classList.toggle("active", b.getAttribute("data-nav") === nav));
  renderView();
}

/* ---------- Render Views ---------- */
function renderView() {
  if (clockInterval) { clearInterval(clockInterval); clockInterval = null; }
  const room = activeRoom();
  document.getElementById("sidebar-room-name").textContent = room?.Name || "Personal Ledger";
  const main = document.getElementById("main-content");

  if (state.nav === "home") renderHome(main, room);
  else if (state.nav === "ledger") {
    if (state.activeSectionId) renderFolderDetail(main, room, state.activeSectionId);
    else renderLedger(main, room);
  }
  else if (state.nav === "scan") renderScan(main, room);
  else if (state.nav === "cash") renderCashCount(main, room);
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
  const mainFolders = roomSecs.filter((s) => !s.ParentSectionId);
  const todayCount = roomPays.filter((p) => isSameLocalDay(p.CreatedAt)).length;
  const cashOnHand = room ? calcRoomCashOnHand(room.Id) : 0;
  const cloudCount = roomPays.filter((p) => p.RemoteProofUrl && p.RemoteProofUrl.startsWith("http")).length;

  main.innerHTML = `
    <div class="topbar">
      <button type="button" class="btn btn-secondary" id="home-room-btn">
        <span class="material-symbols-rounded">folder_open</span>
        <span>${esc(room?.Name || "Ledger")}</span>
        <span class="material-symbols-rounded">expand_more</span>
      </button>
      <div class="row-gap">
        <span class="pill">${state.mode === "cloud" ? `Firebase · ${esc(state.user?.email || "Cloud")}` : "Guest · Offline Browser"}</span>
        <span class="pill ok">${esc(state.entitlement.label)}</span>
      </div>
    </div>

    ${state.mode === "guest" && !state.guestBannerDismissed ? `
      <div class="info-banner" style="margin-bottom:16px;">
        <span>Guest mode stores receipts locally in this browser. Sign in with Firebase or export JSON backups regularly.</span>
        <button type="button" class="btn btn-sm btn-secondary" id="dismiss-guest-banner">Dismiss</button>
      </div>` : ""}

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
        <span class="pill hero">${state.mode === "cloud" ? "Firebase Auth · Cloudinary Proofs" : "Local IndexedDB Storage"}</span>
      </div>
    </div>

    <div class="quick-actions">
      <div class="card qa-card" id="qa-pay"><span class="material-symbols-rounded" style="color:var(--accent);font-size:26px;">payments</span><span>New Payment</span></div>
      <div class="card qa-card" id="qa-scan"><span class="material-symbols-rounded" style="color:var(--primary);font-size:26px;">qr_code_scanner</span><span>Verify QR</span></div>
      <div class="card qa-card" id="qa-exp"><span class="material-symbols-rounded" style="color:var(--warning);font-size:26px;">trending_down</span><span>Add Expense</span></div>
      <div class="card qa-card" id="qa-cash"><span class="material-symbols-rounded" style="color:var(--success);font-size:26px;">savings</span><span>Cash Count</span></div>
      <div class="card qa-card" id="qa-backup"><span class="material-symbols-rounded" style="color:var(--primary);font-size:26px;">download</span><span>Backup JSON</span></div>
    </div>

    <div class="stats-strip">
      <div class="card"><div class="stat-label">Today's Receipts</div><div class="stat-val mono">${todayCount}</div></div>
      <div class="card"><div class="stat-label">Cash On Hand</div><div class="stat-val mono">${formatPhp(cashOnHand)}</div></div>
      <div class="card"><div class="stat-label">Cloudinary Proofs</div><div class="stat-val mono">${cloudCount} uploaded</div></div>
    </div>

    <div class="row-between" style="margin-bottom:12px;">
      <h2 style="margin:0;font-size:18px;">Collection Folders</h2>
      ${!room?.IsArchived ? `<button type="button" class="btn btn-primary btn-sm" id="home-new-folder"><span class="material-symbols-rounded">create_new_folder</span><span>New Folder</span></button>` : `<span class="pill warn">Room Archived (Read-Only)</span>`}
    </div>

    ${mainFolders.length === 0 ? `<div class="card muted">No collection folders yet. Click <strong>New Folder</strong> (e.g., BSIT 3A or Org Fee) to start issuing signed QR receipts.</div>` : `
      <div class="folders-grid">
        ${mainFolders.map((sec) => {
          const subs = roomSecs.filter((x) => x.ParentSectionId === sec.Id).length;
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
  document.getElementById("dismiss-guest-banner")?.addEventListener("click", () => {
    state.guestBannerDismissed = true;
    localStorage.setItem("pt_web_guest_banner", "1");
    renderView();
  });
  document.getElementById("home-room-btn")?.addEventListener("click", () => openRoomSwitcherModal());
  document.getElementById("home-new-folder")?.addEventListener("click", () => openFolderModal(room.Id, null));
  document.getElementById("qa-scan")?.addEventListener("click", () => goNav("scan"));
  document.getElementById("qa-cash")?.addEventListener("click", () => goNav("cash"));
  document.getElementById("qa-backup")?.addEventListener("click", () => exportRoomBackup(room));
  document.getElementById("qa-pay")?.addEventListener("click", () => {
    if (roomSecs.length === 0) openFolderModal(room.Id, null);
    else if (roomSecs.length === 1) openPaymentModal(room, roomSecs[0]);
    else goNav("ledger");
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
        const fin = calcFolderFinancials(sec, state.cash.sections.filter((s) => s.RoomId === room.Id), state.cash.payments.filter((p) => p.RoomId === room.Id), state.cash.expenses.filter((e) => e.RoomId === room.Id));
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

  const roomSecs = state.cash.sections.filter((s) => s.RoomId === room.Id);
  const roomPays = state.cash.payments.filter((p) => p.RoomId === room.Id);
  const roomExps = state.cash.expenses.filter((e) => e.RoomId === room.Id);
  const fin = calcFolderFinancials(sec, roomSecs, roomPays, roomExps);

  const parent = sec.ParentSectionId ? roomSecs.find((s) => s.Id === sec.ParentSectionId) : null;
  const subfolders = !sec.ParentSectionId ? roomSecs.filter((s) => s.ParentSectionId === sec.Id) : [];

  const secPays = roomPays.filter((p) => p.SectionId === sec.Id).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt));
  const secExps = roomExps.filter((e) => e.SectionId === sec.Id).sort((a, b) => Number(b.CreatedAt) - Number(a.CreatedAt));
  const secRoster = state.cash.roster.filter((r) => r.SectionId === sec.Id).sort((a, b) => (a.LastName || "").localeCompare(b.LastName || ""));

  const q = state.searchText.trim().toLowerCase();
  const filteredPays = secPays.filter((p) => {
    const stName = p.Status === 2 ? "Voided" : p.Status === 1 ? "Partial" : "Paid";
    if (state.statusFilter !== "All" && stName !== state.statusFilter) return false;
    return !q || `${p.FirstName} ${p.LastName}`.toLowerCase().includes(q) || (p.ReceiptNo || "").toLowerCase().includes(q) || (p.StudentNumber || "").includes(q);
  });

  const rosterStatus = secRoster.map((st) => {
    const match = findDuplicatePayment(secPays, sec.Id, st.StudentNumber, st.FirstName, st.LastName, "", sec.TargetFeeAmount);
    const status = !match.hasDuplicate ? "Unpaid" : (match.isPartial ? "Partial" : "Paid");
    return { st, status };
  });

  const targetExpected = Math.max(1, secRoster.length * Number(sec.TargetFeeAmount || 0));
  const targetPct = Number(sec.TargetFeeAmount) > 0 && secRoster.length > 0
    ? Math.min(100, Math.round((fin.gross / targetExpected) * 100))
    : 0;

  main.innerHTML = `
    <div class="topbar">
      <div class="row-gap">
        <button type="button" class="btn btn-secondary btn-icon" id="btn-back-folder">
          <span class="material-symbols-rounded">arrow_back</span>
        </button>
        <div>
          <div class="muted small">${parent ? `Ledger &gt; ${esc(parent.Name)} &gt; ` : "Ledger &gt; "}${esc(sec.Name)}</div>
          <h2 style="margin:0;">${esc(sec.Name)}</h2>
        </div>
      </div>
      <div class="row-gap">
        <button type="button" class="btn btn-secondary" id="btn-export-xlsx"><span class="material-symbols-rounded">table_view</span><span>Export Excel</span></button>
        ${!room.IsArchived ? `<button type="button" class="btn btn-accent" id="btn-folder-fab"><span class="material-symbols-rounded">add</span><span>${state.folderTab === "expenses" ? "Add Expense" : state.folderTab === "roster" ? "Add Student" : "New Payment"}</span></button>` : ""}
      </div>
    </div>

    ${sec.ParentSectionId ? `
      <div class="card row-between" style="margin-bottom:14px;padding:14px 18px;">
        <div>
          <div style="font-weight:600;">Merge gross collected into parent folder</div>
          <div class="muted small">Single-level subfolder rule: subfolders cannot contain nested subfolders.</div>
        </div>
        <label class="row-gap" style="cursor:pointer;">
          <input type="checkbox" id="chk-merge-parent" ${sec.MergeGrossToParent ? "checked" : ""} ${room.IsArchived ? "disabled" : ""} />
          <span class="small" style="font-weight:600;">Merge</span>
        </label>
      </div>` : ""}

    <div class="hero-card" style="margin-bottom:16px;">
      <div class="financial-grid">
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Gross Collected</div><div class="mono" style="font-size:22px;font-weight:700;">${formatPhp(fin.gross)}</div></div>
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Expenses</div><div class="mono" style="font-size:22px;font-weight:700;">${formatPhp(fin.expenses)}</div></div>
        <div><div class="stat-label" style="color:rgba(248,250,252,0.75);">Net Balance</div><div class="mono" style="font-size:22px;font-weight:700;color:#34d399;">${formatPhp(fin.net)}</div></div>
      </div>
      ${fin.mergedCount > 0 ? `<div class="small" style="opacity:0.85;">Includes ${formatPhp(fin.mergedGross)} from ${fin.mergedCount} merged subfolder(s).</div>` : ""}
      ${Number(sec.TargetFeeAmount) > 0 ? `
        <div style="margin-top:8px;">
          <div class="row-between small"><span>Target Fee: ${formatPhp(sec.TargetFeeAmount)} / student</span><span class="mono">${targetPct}%</span></div>
          <div class="progress-track"><div class="progress-fill" style="width:${targetPct}%;"></div></div>
        </div>` : ""}
    </div>

    ${!sec.ParentSectionId ? `
      <div class="card" style="margin-bottom:16px;padding:14px 18px;">
        <div class="row-between" style="margin-bottom:${subfolders.length ? "10px" : "0"};">
          <strong>Subfolders (${subfolders.length})</strong>
          ${!room.IsArchived ? `<button type="button" class="btn btn-secondary btn-sm" id="btn-add-sub">Add Subfolder</button>` : ""}
        </div>
        <div class="chips-row">
          ${subfolders.map((sub) => `<button type="button" class="chip-btn" data-sub="${sub.Id}">${esc(sub.Name)}</button>`).join("")}
        </div>
      </div>` : ""}

    <div class="row-between" style="margin-bottom:14px;">
      <div class="segmented-track cols-3" style="width:360px;max-width:100%;">
        <button type="button" class="seg-btn ${state.folderTab === "payments" ? "active" : ""}" data-ftab="payments">Payments (${secPays.length})</button>
        <button type="button" class="seg-btn ${state.folderTab === "expenses" ? "active" : ""}" data-ftab="expenses">Expenses (${secExps.length})</button>
        <button type="button" class="seg-btn ${state.folderTab === "roster" ? "active" : ""}" data-ftab="roster">Roster (${secRoster.length})</button>
      </div>
      <div class="input-box" style="min-width:260px;">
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
            <thead><tr><th>Student</th><th>Receipt No.</th><th>Amount</th><th>Mode</th><th>Proof</th><th>Status</th><th>Date</th></tr></thead>
            <tbody>
              ${filteredPays.map((p) => {
                const stText = p.Status === 2 ? "Voided" : p.Status === 1 ? "Partial" : "Paid";
                const cls = p.Status === 2 ? "bad" : p.Status === 1 ? "warn" : "ok";
                return `<tr class="clickable" data-pay-id="${p.Id}">
                  <td><strong>${esc(`${p.FirstName} ${p.LastName}`)}</strong><div class="muted small">${esc(p.StudentNumber || p.Purpose)}</div></td>
                  <td class="mono">${esc(p.ReceiptNo)}</td>
                  <td class="mono"><strong>${formatPhp(p.Amount)}</strong></td>
                  <td>${esc(p.PaymentMode)}</td>
                  <td>${p.RemoteProofUrl ? `<a href="${esc(p.RemoteProofUrl)}" target="_blank" onclick="event.stopPropagation();" style="color:var(--accent);font-weight:600;">Cloudinary</a>` : (p.LocalProofPath ? "Local" : esc(p.ReferenceNumber || "—"))}</td>
                  <td><span class="pill ${cls}">${stText}</span></td>
                  <td class="mono small">${esc(ticksToDateStr(p.CreatedAt))}</td>
                </tr>`;
              }).join("") || `<tr><td colspan="7" class="muted">No receipts found in this folder.</td></tr>`}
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
                  <td>${e.Status !== 1 && !room.IsArchived ? `<button type="button" class="btn btn-danger btn-sm" data-void-exp="${e.Id}">Void</button>` : "—"}</td>
                </tr>`).join("") || `<tr><td colspan="6" class="muted">No expenses recorded.</td></tr>`}
            </tbody>
          </table>
        </div>
      </div>` : ""}

    ${state.folderTab === "roster" ? `
      <div class="stack">
        <div class="row-gap">
          <button type="button" class="btn btn-secondary btn-sm" id="btn-copy-unpaid">Copy Unpaid List</button>
          ${!room.IsArchived ? `<button type="button" class="btn btn-secondary btn-sm" id="btn-bulk-roster">Paste Student List</button>` : ""}
        </div>
        <div class="card">
          <div class="table-wrap">
            <table>
              <thead><tr><th>Student Name</th><th>Student No.</th><th>Status</th><th>Quick Action</th></tr></thead>
              <tbody>
                ${rosterStatus.map(({ st, status }) => `
                  <tr>
                    <td><strong>${esc(`${st.FirstName} ${st.LastName}`)}</strong></td>
                    <td class="mono">${esc(st.StudentNumber || "—")}</td>
                    <td><span class="pill ${status === "Paid" ? "ok" : status === "Partial" ? "warn" : "bad"}">${status}</span></td>
                    <td>${!room.IsArchived ? `<button type="button" class="btn btn-primary btn-sm" data-pay-student="${st.Id}">Record Payment</button>` : "—"}</td>
                  </tr>`).join("") || `<tr><td colspan="4" class="muted">No students added to roster yet.</td></tr>`}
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
  document.getElementById("btn-add-sub")?.addEventListener("click", () => openFolderModal(room.Id, sec.Id));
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
    sec.MergeGrossToParent = e.target.checked;
    sec.UpdatedAt = nowTicksPair().num;
    await idbPut("sections", sec);
    await addAudit(room.Id, sec.Id, sec.Name, null, "FOLDER_MERGE_UPDATED", `MergeGrossToParent set to ${sec.MergeGrossToParent}.`);
    await reloadData();
    renderFolderDetail(main, room, sectionId);
  });
  document.getElementById("btn-export-xlsx")?.addEventListener("click", async () => {
    const file = await exportSectionWorkbook(sec, roomSecs, roomPays, roomExps, state.cash.turnovers.filter((t) => t.RoomId === room.Id), state.cash.audits.filter((a) => a.RoomId === room.Id));
    await addAudit(room.Id, sec.Id, sec.Name, null, "EXCEL_EXPORTED", `Exported ${file}`);
    alert(`Downloaded ${file}`);
  });
  document.getElementById("btn-folder-fab")?.addEventListener("click", () => {
    if (state.folderTab === "expenses") openExpenseModal(room, sec);
    else if (state.folderTab === "roster") openRosterStudentModal(room, sec);
    else openPaymentModal(room, sec);
  });
  main.querySelectorAll("[data-pay-id]").forEach((row) => {
    row.addEventListener("click", () => {
      const p = secPays.find((x) => x.Id === row.getAttribute("data-pay-id"));
      if (p) openReceiptModal(room, sec, p);
    });
  });
  main.querySelectorAll("[data-void-exp]").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const exp = secExps.find((x) => x.Id === btn.getAttribute("data-void-exp"));
      const reason = prompt(`Mandatory void reason for "${exp.Title}":`);
      if (!reason || reason.trim().length < 3) return;
      exp.Status = 1;
      exp.VoidReason = reason.trim();
      exp.VoidedAt = nowTicksPair().num;
      await idbPut("expenses", exp);
      await addAudit(room.Id, sec.Id, sec.Name, null, "EXPENSE_VOIDED", `Voided expense ${exp.Title} (${formatPhp(exp.Amount)}): ${reason}`);
      await reloadData();
      renderFolderDetail(main, room, sectionId);
    });
  });
  document.getElementById("btn-copy-unpaid")?.addEventListener("click", async () => {
    const unpaid = rosterStatus.filter((r) => r.status !== "Paid").map((r) => `- ${r.st.FirstName} ${r.st.LastName}${r.st.StudentNumber ? ` (${r.st.StudentNumber})` : ""} [${r.status}]`);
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
      RoomId: roomId,
      ParentSectionId: parentSectionId,
      Name: document.getElementById("mf-name").value.trim(),
      Description: document.getElementById("mf-desc").value.trim(),
      TargetFeeAmount: Number(document.getElementById("mf-fee").value || 0),
      DueDate: null,
      MergeGrossToParent: false
    };
    await idbPut("sections", sec);
    await addAudit(roomId, sec.Id, sec.Name, null, "FOLDER_CREATED", `Created ${parentSectionId ? "subfolder" : "folder"} "${sec.Name}".`);
    await reloadData();
    closeModal();
    goNav("ledger", sec.Id);
  });
}

function openPaymentModal(room, sec, prefillStudent = null) {
  const modes = getEnabledModes(room);
  const snSuffix = prefillStudent?.StudentNumber?.startsWith("02000") ? prefillStudent.StudentNumber.slice(5) : (prefillStudent?.StudentNumber || "");
  let uploadedProofUrl = null;
  let localProofDataUrl = null;

  showModal(`
    <h3 style="margin-top:0;">Issue Signed QR Receipt</h3>
    <div class="muted small" style="margin-bottom:12px;">Folder: <strong>${esc(sec.Name)}</strong></div>
    <form id="mdl-pay-form" class="stack">
      <div class="grid-2">
        <div class="field"><label class="field-label">First Name</label><div class="input-box"><input type="text" id="mp-fn" value="${esc(prefillStudent?.FirstName || "")}" required /></div></div>
        <div class="field"><label class="field-label">Last Name</label><div class="input-box"><input type="text" id="mp-ln" value="${esc(prefillStudent?.LastName || "")}" required /></div></div>
      </div>
      <div class="field">
        <label class="field-label">Student Number (Optional)</label>
        <div class="row-gap">
          <span class="pill mono">02000</span>
          <div class="input-box" style="flex:1;"><input type="text" id="mp-sn" maxlength="11" placeholder="6 digits (e.g., 123456)" value="${esc(snSuffix)}" /></div>
        </div>
      </div>
      <div class="grid-2">
        <div class="field"><label class="field-label">Purpose</label><div class="input-box"><input type="text" id="mp-purpose" value="${esc(Number(sec.TargetFeeAmount) > 0 ? sec.Name : "")}" required /></div></div>
        <div class="field"><label class="field-label">Amount (PHP)</label><div class="input-box"><span class="mono" style="font-weight:700;color:var(--accent);">₱</span><input type="number" id="mp-amt" step="0.01" min="0.01" value="${Number(sec.TargetFeeAmount) > 0 ? Number(sec.TargetFeeAmount).toFixed(2) : ""}" required /></div></div>
      </div>
      <div class="field">
        <label class="field-label">Payment Mode</label>
        <div class="input-box">
          <select id="mp-mode">${modes.map((m) => `<option value="${esc(m)}">${esc(m)}</option>`).join("")}</select>
        </div>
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
    errEl.classList.add("hidden");

    const fn = document.getElementById("mp-fn").value.trim();
    const ln = document.getElementById("mp-ln").value.trim();
    const snRes = validateStudentNumber(document.getElementById("mp-sn").value);
    if (!snRes.valid) { errEl.textContent = snRes.error; errEl.classList.remove("hidden"); return; }

    const purpose = document.getElementById("mp-purpose").value.trim();
    const amount = Number(document.getElementById("mp-amt").value || 0);
    const mode = modeSel.value;
    const refId = document.getElementById("mp-ref").value.trim();
    const hasProof = !!(uploadedProofUrl || localProofDataUrl);

    if (mode.toLowerCase() !== "cash") {
      if (room.RequireProofPhotoForOnline && !hasProof) {
        errEl.textContent = "This room requires a proof screenshot for online payments."; errEl.classList.remove("hidden"); return;
      }
      if (!refId && !hasProof) {
        errEl.textContent = "For online payments, enter a Reference/Transaction ID or attach a Proof Image."; errEl.classList.remove("hidden"); return;
      }
    }

    const secPays = state.cash.payments.filter((p) => p.SectionId === sec.Id);
    const dup = findDuplicatePayment(secPays, sec.Id, snRes.normalized, fn, ln, purpose, sec.TargetFeeAmount);
    let overrideReason = null;
    if (dup.hasDuplicate) {
      const reason = prompt(`Duplicate payment detected (${dup.existing.ReceiptNo} - ${formatPhp(dup.existing.Amount)}). Enter mandatory override reason to record a separate item (or Cancel):`);
      if (!reason || reason.trim().length < 4) return;
      overrideReason = reason.trim();
    }

    const secret = (await getSecret(room.Id)) || randomHex(32);
    await setSecret(room.Id, secret);
    const ticks = nowTicksPair();
    const actor = actorMeta();
    const targetFee = Number(sec.TargetFeeAmount || 0);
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
      ReceiptNo: generateReceiptNo(room.ReceiptPrefix),
      FirstName: fn,
      LastName: ln,
      StudentNumber: snRes.normalized,
      StudentIdentityKey: buildStudentIdentityKey(sec.Id, snRes.normalized, fn, ln, purpose, targetFee),
      Purpose: purpose,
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
    await idbPut("payments", payment);
    await addAudit(room.Id, sec.Id, sec.Name, payment.ReceiptNo, "PAYMENT_RECORDED", `Issued ${payment.ReceiptNo} to ${fn} ${ln} (${formatPhp(amount)}, ${mode}).`);
    await reloadData();
    closeModal();
    openReceiptModal(room, sec, payment);
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
  });
}

function openReceiptModal(room, sec, p) {
  const statusText = p.Status === 2 ? "VOIDED" : p.Status === 1 ? "PARTIAL" : "PAID";
  const cls = p.Status === 2 ? "bad" : p.Status === 1 ? "warn" : "ok";
  showModal(`
    <div class="ticket-card" style="border:none;padding:0;">
      <div class="row-between">
        <div>
          <h3 style="margin:0;">${esc(room.Name)}</h3>
          <div class="muted small">${esc(room.OrganizationSubtitle)}</div>
        </div>
        <span class="pill ${cls}">${statusText}</span>
      </div>
      <div class="mono" style="font-size:32px;font-weight:700;margin:12px 0;">${formatPhp(p.Amount)}</div>
      <div class="ticket-row"><span class="muted">Receipt No.</span><strong class="mono">${esc(p.ReceiptNo)}</strong></div>
      <div class="ticket-row"><span class="muted">Student</span><strong>${esc(`${p.FirstName} ${p.LastName}`)}</strong></div>
      <div class="ticket-row"><span class="muted">Student No.</span><span class="mono">${esc(p.StudentNumber || "—")}</span></div>
      <div class="ticket-row"><span class="muted">Purpose</span><span>${esc(p.Purpose)}</span></div>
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
      <div class="grid-2" style="margin-top:16px;">
        <button type="button" class="btn btn-primary" id="rcp-dl-png"><span class="material-symbols-rounded">download</span><span>Save PNG</span></button>
        ${p.Status !== 2 && !room.IsArchived ? `<button type="button" class="btn btn-danger" id="rcp-void"><span class="material-symbols-rounded">block</span><span>Void Receipt</span></button>` : `<button type="button" class="btn btn-secondary" id="rcp-close">Close</button>`}
      </div>
    </div>
  `);

  const qrCanvas = document.getElementById("rcp-qr-canvas");
  if (qrCanvas) renderQrToCanvas(qrCanvas, `${p.ReceiptNo}|${p.Signature}`, 180);

  document.getElementById("rcp-dl-png")?.addEventListener("click", () => downloadReceiptPng(p, room));
  document.getElementById("rcp-close")?.addEventListener("click", closeModal);
  document.getElementById("rcp-void")?.addEventListener("click", async () => {
    const reason = prompt(`Enter mandatory void reason for ${p.ReceiptNo}:`);
    if (!reason || reason.trim().length < 3) return;
    p.Status = 2;
    p.VoidReason = reason.trim();
    p.VoidedAt = nowTicksPair().num;
    p.UpdatedAt = p.VoidedAt;
    await idbPut("payments", p);
    await addAudit(room.Id, sec.Id, sec.Name, p.ReceiptNo, "PAYMENT_VOIDED", `Voided ${p.ReceiptNo}: ${reason}`);
    await reloadData();
    closeModal();
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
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
    await idbPut("expenses", exp);
    await addAudit(room.Id, sec.Id, sec.Name, null, "EXPENSE_RECORDED", `Recorded expense "${exp.Title}" (${formatPhp(exp.Amount)}).`);
    await reloadData();
    closeModal();
    goNav("ledger", sec.Id);
  });
}

function openRosterStudentModal(room, sec) {
  showModal(`
    <h3 style="margin-top:0;">Add Student to Roster</h3>
    <form id="mdl-st-form" class="stack">
      <div class="field"><label class="field-label">First Name</label><div class="input-box"><input type="text" id="ms-fn" required /></div></div>
      <div class="field"><label class="field-label">Last Name</label><div class="input-box"><input type="text" id="ms-ln" required /></div></div>
      <div class="field"><label class="field-label">Student Number (Optional)</label><div class="input-box"><input type="text" id="ms-sn" placeholder="6 digits or 02000XXXXXX" /></div></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="ms-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Add Student</button>
      </div>
    </form>
  `);
  document.getElementById("ms-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-st-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const sn = validateStudentNumber(document.getElementById("ms-sn").value);
    if (!sn.valid) { alert(sn.error); return; }
    const ticks = nowTicksPair();
    await idbPut("roster", {
      Id: crypto.randomUUID(),
      CreatedAt: ticks.num,
      UpdatedAt: ticks.num,
      SyncState: 0,
      IsDeleted: false,
      RoomId: room.Id,
      SectionId: sec.Id,
      FirstName: document.getElementById("ms-fn").value.trim(),
      LastName: document.getElementById("ms-ln").value.trim(),
      StudentNumber: sn.normalized
    });
    await reloadData();
    closeModal();
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
  });
}

function openBulkRosterModal(room, sec) {
  showModal(`
    <h3 style="margin-top:0;">Bulk Add Roster Students</h3>
    <p class="muted small">One student per line: <code>FirstName LastName</code> or <code>FirstName LastName, 02000123456</code></p>
    <form id="mdl-bulk-form" class="stack">
      <div class="input-box"><textarea id="mb-lines" placeholder="Ana Reyes, 02000111222&#10;Juan Dela Cruz"></textarea></div>
      <div class="row-gap" style="justify-content:flex-end;">
        <button type="button" class="btn btn-secondary" id="mb-cancel">Cancel</button>
        <button type="submit" class="btn btn-primary">Import List</button>
      </div>
    </form>
  `);
  document.getElementById("mb-cancel").addEventListener("click", closeModal);
  document.getElementById("mdl-bulk-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const lines = document.getElementById("mb-lines").value.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
    const ticks = nowTicksPair();
    const items = [];
    for (const line of lines) {
      const [namePart, snPart] = line.split(",");
      const words = (namePart || "").trim().split(/\s+/);
      if (words.length < 1 || !words[0]) continue;
      const fn = words.slice(0, Math.max(1, words.length - 1)).join(" ");
      const ln = words.length > 1 ? words[words.length - 1] : "";
      const snRes = validateStudentNumber(snPart || "");
      items.push({
        Id: crypto.randomUUID(),
        CreatedAt: ticks.num,
        UpdatedAt: ticks.num,
        SyncState: 0,
        IsDeleted: false,
        RoomId: room.Id,
        SectionId: sec.Id,
        FirstName: fn,
        LastName: ln,
        StudentNumber: snRes.valid ? snRes.normalized : null
      });
    }
    await idbPutMany("roster", items);
    await reloadData();
    closeModal();
    renderFolderDetail(document.getElementById("main-content"), room, sec.Id);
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
    await idbPut("turnovers", trn);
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
    await idbPut("rooms", room);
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
      await idbPut("rooms", b.Room);
      if (b.RoomSigningSecret) await setSecret(b.Room.Id, b.RoomSigningSecret);
      await idbPutMany("sections", b.Sections);
      await idbPutMany("payments", b.Payments);
      await idbPutMany("expenses", b.Expenses);
      await idbPutMany("roster", b.RosterStudents);
      await idbPutMany("turnovers", b.CashTurnovers);
      await idbPutMany("audits", b.AuditLogs);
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
    state.cash.audits.filter((a) => a.RoomId === rId)
  );
  const name = `PaymentTracker_Backup_${new Date().toISOString().slice(0, 10)}.json`;
  downloadTextFile(json, name);
}

function openRoomSwitcherModal() {
  showModal(`
    <h3 style="margin-top:0;">Switch or Create Room</h3>
    <div class="stack">
      ${state.cash.rooms.map((r) => `
        <div class="card choice-card" data-pick-room="${r.Id}" style="padding:14px;">
          <div style="flex:1;">
            <strong>${esc(r.Name)}</strong>
            <div class="muted small mono">${esc(r.RoomKey)} ${r.IsArchived ? "· Archived" : ""}</div>
          </div>
          ${r.Id === state.activeRoomId ? `<span class="pill ok">Active</span>` : ""}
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
    await setSecret(roomId, randomHex(32));
    await idbPut("rooms", room);
    state.activeRoomId = roomId;
    localStorage.setItem("pt_web_room_id", roomId);
    await reloadData();
    closeModal();
    goNav("home");
  });
}
