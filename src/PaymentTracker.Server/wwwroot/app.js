const state = {
  token: localStorage.getItem("pt_admin_token") || "",
  activeTab: "overview"
};

function ticksToDate(ticks) {
  if (!ticks) return "—";
  const epochTicks = 621355968000000000;
  const ms = (ticks - epochTicks) / 10000;
  return new Date(ms).toLocaleString();
}

async function apiFetch(path, options = {}) {
  const headers = { "Content-Type": "application/json", ...(options.headers || {}) };
  if (state.token) {
    headers["Authorization"] = `Bearer ${state.token}`;
  }
  const resp = await fetch(path, { ...options, headers });
  if (resp.status === 401) {
    signOut();
    throw new Error("Session expired");
  }
  if (!resp.ok) {
    let msg = `Request failed (${resp.status})`;
    try {
      const err = await resp.json();
      if (err && err.message) msg = err.message;
    } catch {}
    throw new Error(msg);
  }
  if (resp.status === 204) return null;
  const text = await resp.text();
  return text ? JSON.parse(text) : null;
}

function showShell(identityText) {
  document.getElementById("login-screen").classList.add("hidden");
  document.getElementById("app-shell").classList.remove("hidden");
  if (identityText) {
    document.getElementById("admin-identity").textContent = identityText;
  }
  loadActiveTab();
}

function signOut() {
  state.token = "";
  localStorage.removeItem("pt_admin_token");
  document.getElementById("app-shell").classList.add("hidden");
  document.getElementById("login-screen").classList.remove("hidden");
}

document.getElementById("login-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const errEl = document.getElementById("login-error");
  errEl.classList.add("hidden");
  try {
    const email = document.getElementById("login-email").value.trim();
    const password = document.getElementById("login-password").value;
    const res = await apiFetch("/api/admin/login", {
      method: "POST",
      body: JSON.stringify({ email, password })
    });
    state.token = res.accessToken;
    localStorage.setItem("pt_admin_token", state.token);
    showShell(`${res.fullName} (${res.email})`);
  } catch (err) {
    errEl.textContent = err.message || "Invalid admin credentials";
    errEl.classList.remove("hidden");
  }
});

document.getElementById("logout-btn").addEventListener("click", signOut);

document.getElementById("theme-toggle-btn").addEventListener("click", () => {
  const html = document.documentElement;
  const next = html.getAttribute("data-theme") === "dark" ? "light" : "dark";
  html.setAttribute("data-theme", next);
  localStorage.setItem("pt_admin_theme", next);
});

const savedTheme = localStorage.getItem("pt_admin_theme");
if (savedTheme) document.documentElement.setAttribute("data-theme", savedTheme);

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
  if (!state.token) return;
  if (state.activeTab === "overview") await loadOverview();
  else if (state.activeTab === "users") await loadUsers();
  else if (state.activeTab === "rooms") await loadRooms();
  else if (state.activeTab === "licenses") await loadLicenses();
  else if (state.activeTab === "entitlements") await loadEntitlements();
}

async function loadOverview() {
  const data = await apiFetch("/api/admin/overview");
  const kpis = [
    ["Total Users", data.totalUsers],
    ["Active Cloud Rooms", data.totalRooms],
    ["Active Receipts", data.activeReceipts],
    ["Collected Volume", data.totalPhpFormatted],
    ["Org Licenses", data.activeOrgLicenses],
    ["Store/Promo Grants", data.activeEntitlements]
  ];
  document.getElementById("kpi-grid").innerHTML = kpis
    .map(([label, val]) => `<div class="kpi-card"><div class="kpi-label">${label}</div><div class="kpi-value">${val}</div></div>`)
    .join("");

  document.getElementById("overview-audits-body").innerHTML = (data.recentAudits || [])
    .map((a) => `<tr>
      <td class="mono">${a.actionType}</td>
      <td>${escapeHtml(a.details)}</td>
      <td>${escapeHtml(a.actorName)} (${a.actorRole})</td>
      <td class="mono small">${ticksToDate(a.createdAt)}</td>
    </tr>`)
    .join("") || `<tr><td colspan="4" class="muted">No audit entries yet.</td></tr>`;
}

document.getElementById("refresh-overview-btn").addEventListener("click", loadOverview);

async function loadUsers() {
  const q = document.getElementById("user-search-input").value.trim();
  const list = await apiFetch(`/api/admin/users?q=${encodeURIComponent(q)}`);
  document.getElementById("users-body").innerHTML = list
    .map((u) => `<tr>
      <td><strong>${escapeHtml(u.fullName)}</strong></td>
      <td class="mono">${escapeHtml(u.email)}</td>
      <td>
        ${u.isAdmin ? '<span class="pill ok">ADMIN</span>' : ""}
        ${u.emailVerified ? '<span class="pill ok">VERIFIED</span>' : '<span class="pill warn">UNVERIFIED</span>'}
        ${u.isSuspended ? '<span class="pill bad">SUSPENDED</span>' : ""}
      </td>
      <td>
        <button class="btn btn-secondary btn-sm" onclick="grantUserPromo('${u.id}')">Grant 30d Pro</button>
        ${u.isAdmin ? "" : `<button class="btn btn-danger btn-sm" onclick="toggleSuspend('${u.id}')">${u.isSuspended ? "Restore" : "Suspend"}</button>`}
      </td>
    </tr>`)
    .join("");
}

document.getElementById("user-search-btn").addEventListener("click", loadUsers);

window.grantUserPromo = async (id) => {
  await apiFetch(`/api/admin/users/${id}/grant-promo`, { method: "POST", body: JSON.stringify({ days: 30 }) });
  alert("Granted 30-day Pro Monthly promo.");
};

window.toggleSuspend = async (id) => {
  await apiFetch(`/api/admin/users/${id}/toggle-suspend`, { method: "POST" });
  await loadUsers();
};

async function loadRooms() {
  const rooms = await apiFetch("/api/admin/rooms");
  document.getElementById("rooms-body").innerHTML = rooms
    .map((r) => `<tr>
      <td><strong>${escapeHtml(r.name)}</strong><div class="muted small">${escapeHtml(r.organizationSubtitle)}</div></td>
      <td class="mono">${escapeHtml(r.roomKey)}</td>
      <td>${escapeHtml(r.ownerName)}</td>
      <td class="mono">${r.memberCount} / ${r.receiptCount}</td>
      <td>
        ${r.isLocked ? '<span class="pill bad">LOCKED</span>' : '<span class="pill ok">OPEN</span>'}
        ${r.isArchived ? '<span class="pill warn">ARCHIVED</span>' : ""}
      </td>
      <td>
        <button class="btn btn-secondary btn-sm" onclick="inspectRoom('${r.id}', '${escapeAttr(r.name)}')">Inspect</button>
        <button class="btn btn-secondary btn-sm" onclick="toggleRoomLock('${r.id}')">${r.isLocked ? "Unlock" : "Lock"}</button>
        <button class="btn btn-accent btn-sm" onclick="grantRoomPro('${r.id}')">Grant Room Pro</button>
      </td>
    </tr>`)
    .join("") || `<tr><td colspan="6" class="muted">No rooms created yet.</td></tr>`;
}

window.inspectRoom = async (id, name) => {
  const data = await apiFetch(`/api/admin/rooms/${id}/details`);
  document.getElementById("room-detail-title").textContent = `Room Inspector — ${name}`;
  document.getElementById("room-members-list").innerHTML = (data.members || [])
    .map((m) => `<div class="pill">${escapeHtml(m.userName)} (${m.role})</div>`)
    .join("") || '<span class="muted">No members</span>';
  document.getElementById("room-audits-list").innerHTML = (data.audits || [])
    .map((a) => `<div class="small"><span class="mono">${a.actionType}</span> — ${escapeHtml(a.details)}</div>`)
    .join("") || '<span class="muted">No audit entries</span>';
  document.getElementById("room-detail-panel").classList.remove("hidden");
};

document.getElementById("close-room-detail").addEventListener("click", () => {
  document.getElementById("room-detail-panel").classList.add("hidden");
});

window.toggleRoomLock = async (id) => {
  await apiFetch(`/api/admin/rooms/${id}/toggle-lock`, { method: "POST" });
  await loadRooms();
};

window.grantRoomPro = async (id) => {
  await apiFetch(`/api/admin/rooms/${id}/grant-pro`, { method: "POST", body: JSON.stringify({ days: 150 }) });
  alert("Granted 150-day Room Pro Pass.");
};

async function loadLicenses() {
  const rows = await apiFetch("/api/admin/org-licenses");
  document.getElementById("licenses-body").innerHTML = rows
    .map((l) => `<tr>
      <td><strong>${escapeHtml(l.organizationName)}</strong></td>
      <td class="mono">@${escapeHtml(l.emailDomain)}</td>
      <td class="mono">${l.maxSeats}</td>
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
  await apiFetch("/api/admin/org-licenses", {
    method: "POST",
    body: JSON.stringify({
      organizationName: document.getElementById("lic-org").value.trim(),
      emailDomain: document.getElementById("lic-domain").value.trim(),
      contactEmail: document.getElementById("lic-contact").value.trim(),
      maxSeats: Number(document.getElementById("lic-seats").value || 100),
      durationDays: Number(document.getElementById("lic-days").value || 0),
      notes: document.getElementById("lic-notes").value.trim()
    })
  });
  document.getElementById("org-license-form").reset();
  await loadLicenses();
});

window.toggleLicense = async (id, nextActive) => {
  await apiFetch(`/api/admin/org-licenses/${id}`, {
    method: "PATCH",
    body: JSON.stringify({ isActive: nextActive })
  });
  await loadLicenses();
};

window.deleteLicense = async (id) => {
  await apiFetch(`/api/admin/org-licenses/${id}`, { method: "DELETE" });
  await loadLicenses();
};

async function loadEntitlements() {
  const rows = await apiFetch("/api/admin/entitlements");
  document.getElementById("entitlements-body").innerHTML = rows
    .map((e) => `<tr>
      <td class="mono">${escapeHtml(e.userEmail)}</td>
      <td class="mono">${escapeHtml(e.scope)}</td>
      <td><strong>${escapeHtml(e.plan)}</strong></td>
      <td>${escapeHtml(e.source)}</td>
      <td>${escapeHtml(e.platform)}</td>
      <td class="mono small">${ticksToDate(e.lastVerifiedAt)}</td>
    </tr>`)
    .join("") || `<tr><td colspan="6" class="muted">No billing entitlements recorded yet.</td></tr>`;
}

function escapeHtml(str) {
  return String(str ?? "").replace(/[&<>"']/g, (m) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;"
  }[m]));
}

function escapeAttr(str) {
  return escapeHtml(str).replace(/'/g, "\\'");
}

if (state.token) {
  showShell("Signed In");
}
