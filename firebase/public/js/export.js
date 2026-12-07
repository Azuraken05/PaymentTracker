import { nowTicksPair, ticksToDateStr } from "./crypto.js?v=6";

let xlsxPromise = null;
async function getXlsx() {
  if (!xlsxPromise) {
    xlsxPromise = import("https://cdn.jsdelivr.net/npm/xlsx@0.18.5/+esm")
      .then((m) => m.default || m)
      .catch(() => null);
  }
  return xlsxPromise;
}

export async function exportSectionWorkbook(section, sections, payments, expenses, turnovers, audits, disbursements = []) {
  const scopeIds = new Set([section.Id]);
  if (!section.ParentSectionId) {
    for (const s of sections) {
      if (!s.IsDeleted && s.ParentSectionId === section.Id && s.MergeGrossToParent) {
        scopeIds.add(s.Id);
      }
    }
  }

  const pRows = payments.filter((p) => !p.IsDeleted && scopeIds.has(p.SectionId));
  const eRows = expenses.filter((e) => !e.IsDeleted && scopeIds.has(e.SectionId));
  const dRows = (disbursements || []).filter((d) => !d.IsDeleted && scopeIds.has(d.SectionId));
  const aRows = audits.filter((a) => !a.IsDeleted && (!a.SectionId || scopeIds.has(a.SectionId)));
  const tRows = turnovers.filter((t) => !t.IsDeleted);

  const now = new Date();
  const stamp = `${now.getFullYear()}${String(now.getMonth() + 1).padStart(2, "0")}${String(now.getDate()).padStart(2, "0")}_${String(now.getHours()).padStart(2, "0")}${String(now.getMinutes()).padStart(2, "0")}`;
  const safeName = (section.Name || "Section").replace(/[^a-zA-Z0-9_-]/g, "_");
  const fileName = `${safeName}_Payments_${stamp}.xlsx`;

  const XLSX = await getXlsx();
  if (!XLSX) {
    // Offline fallback CSV if SheetJS hasn't been cached yet
    const lines = ["ReceiptNo,Student,StudentNo,Purpose,Amount,Mode,Reference,Status,ProofUrl,RecordedBy,Date"];
    for (const p of pRows) {
      const cells = [
        p.ReceiptNo, `${p.FirstName} ${p.LastName}`, p.StudentNumber || "",
        p.Purpose, Number(p.Amount).toFixed(2), p.PaymentMode,
        p.ReferenceNumber || "", p.Status === 2 ? "Voided" : p.Status === 1 ? "Partial" : "Paid",
        p.RemoteProofUrl || "", p.ActorName || "Owner", ticksToDateStr(p.CreatedAt)
      ].map((c) => `"${String(c).replace(/"/g, '""')}"`);
      lines.push(cells.join(","));
    }
    const blob = new Blob([lines.join("\n")], { type: "text/csv;charset=utf-8;" });
    triggerDownload(blob, `${safeName}_Payments_${stamp}.csv`);
    return `${safeName}_Payments_${stamp}.csv`;
  }

  const wb = XLSX.utils.book_new();

  const payData = pRows.map((p) => ({
    "Receipt No.": String(p.ReceiptNo || ""),
    "Student Name": `${p.FirstName || ""} ${p.LastName || ""}`.trim(),
    "Student No.": String(p.StudentNumber || ""),
    "Folder": p.SectionName || "",
    "Purpose": p.Purpose || "",
    "Amount (PHP)": Number(p.Amount || 0),
    "Mode": p.PaymentMode || "",
    "Reference ID": String(p.ReferenceNumber || ""),
    "Proof URL": p.RemoteProofUrl || "",
    "Status": p.Status === 2 ? "Voided" : p.Status === 1 ? "Partial" : "Paid",
    "Recorded By": p.ActorName || "Owner",
    "Date": ticksToDateStr(p.CreatedAt)
  }));
  const gross = pRows.filter((p) => p.Status !== 2).reduce((s, p) => s + Number(p.Amount || 0), 0);
  const expSum = eRows.filter((e) => e.Status !== 1).reduce((s, e) => s + Number(e.Amount || 0), 0);
  const disbSum = dRows.filter((d) => d.Status !== 1).reduce((s, d) => s + Number(d.Amount || 0), 0);
  payData.push({ "Receipt No.": "SUMMARY GROSS", "Amount (PHP)": gross });
  payData.push({ "Receipt No.": "SUMMARY EXPENSES", "Amount (PHP)": expSum });
  payData.push({ "Receipt No.": "SUMMARY DISBURSEMENTS", "Amount (PHP)": disbSum });
  payData.push({ "Receipt No.": "NET BALANCE", "Amount (PHP)": gross - expSum - disbSum });

  const wsPay = XLSX.utils.json_to_sheet(payData);
  XLSX.utils.book_append_sheet(wb, wsPay, "Payments");

  const expData = eRows.map((e) => ({
    "Title": e.Title || "",
    "Category": String(e.Category ?? ""),
    "Amount (PHP)": Number(e.Amount || 0),
    "Paid From Cash": e.PaidFromCash ? "Yes" : "No",
    "Status": e.Status === 1 ? "Voided" : "Active",
    "Notes": e.Notes || "",
    "Proof URL": e.RemoteProofUrl || "",
    "Recorded By": e.ActorName || "Owner",
    "Date": ticksToDateStr(e.CreatedAt)
  }));
  XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(expData.length ? expData : [{ Info: "No expenses" }]), "Expenses");

  const disbData = dRows.map((d) => ({
    "Type": d.Type || "Release",
    "Payee": d.PayeeName || "",
    "Student ID": d.PayeeStudentIdentity || "",
    "Reason": d.Reason || "",
    "Amount (PHP)": Number(d.Amount || 0),
    "Mode": d.PaymentMode || "Cash",
    "Status": d.Status === 1 ? "Voided" : "Released",
    "Recorded By": d.ActorName || "Owner",
    "Date": ticksToDateStr(d.CreatedAt)
  }));
  XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(disbData.length ? disbData : [{ Info: "No disbursements" }]), "Disbursements");

  const trnData = tRows.map((t) => ({
    "Slip No.": String(t.SlipNo || ""),
    "Collector": t.CollectorName || "",
    "Expected (PHP)": Number(t.ExpectedAmount || 0),
    "Counted (PHP)": Number(t.CountedAmount || 0),
    "Variance (PHP)": Number(t.Variance || 0),
    "Status": t.Status === 3 ? "DaySnapshot" : "Turnover",
    "Note": t.Note || "",
    "Date": ticksToDateStr(t.CreatedAt)
  }));
  XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(trnData.length ? trnData : [{ Info: "No turnovers" }]), "Cash Turnovers");

  const audData = aRows.map((a) => ({
    "Action": a.ActionType || "",
    "Receipt No.": String(a.ReceiptNo || ""),
    "Details": a.Details || "",
    "Actor": a.ActorName || "Owner",
    "Date": ticksToDateStr(a.CreatedAt)
  }));
  XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(audData.length ? audData : [{ Info: "No audit logs" }]), "Audit Log");

  XLSX.writeFile(wb, fileName);
  return fileName;
}

export function exportChangeLogsCsv(logs) {
  const lines = ["Seq,Id,Operation,EntityType,EntityId,ChangedFields,Actor,Role,Date,RowHash"];
  for (const c of logs || []) {
    const cells = [
      c.Seq ?? "",
      c.Id || "",
      c.Operation || "",
      c.EntityType || "",
      c.EntityId || "",
      c.ChangedFields || "",
      c.ActorName || "",
      c.ActorRole || "",
      ticksToDateStr(c.CreatedAt),
      c.RowHash || ""
    ].map((v) => `"${String(v).replace(/"/g, '""')}"`);
    lines.push(cells.join(","));
  }
  const name = `CRUD_Tracker_${Date.now()}.csv`;
  downloadTextFile(lines.join("\n"), name, "text/csv;charset=utf-8;");
  return name;
}

export function buildPortableBackupJson(room, secret, sections, payments, expenses, roster, turnovers, audits, disbursements = []) {
  const stripRaw = (arr) => arr.map((item) => {
    const copy = { ...item };
    const rawCreated = copy._rawCreatedAt;
    delete copy._rawCreatedAt;
    if (copy.LocalProofPath && String(copy.LocalProofPath).startsWith("data:")) {
      copy.LocalProofPath = null;
    }
    return { copy, rawCreated };
  });

  const bundle = {
    BackupVersion: 4,
    ExportedAt: nowTicksPair().num,
    RoomSigningSecret: secret || "",
    Room: room,
    Sections: sections,
    Payments: stripRaw(payments).map((x) => x.copy),
    Expenses: expenses,
    Disbursements: disbursements,
    RosterStudents: roster,
    CashTurnovers: turnovers,
    AuditLogs: audits
  };

  let json = JSON.stringify(bundle, null, 2);
  // Restore any exact 18-digit .NET ticks from imported MAUI files so HMAC signatures stay byte-identical
  for (const p of payments) {
    if (p._rawCreatedAt && p.Id) {
      const marker = `"Id": "${p.Id}"`;
      const idx = json.indexOf(marker);
      if (idx !== -1) {
        const sub = json.slice(idx, idx + 450);
        const replaced = sub.replace(/("CreatedAt":\s*)\d+/, `$1${p._rawCreatedAt}`);
        json = json.slice(0, idx) + replaced + json.slice(idx + 450);
      }
    }
  }
  return json;
}

export function parsePortableBackupJson(text) {
  // Capture exact 18-digit .NET ticks as strings before JSON.parse rounds precision
  const tagged = text.replace(/"CreatedAt"\s*:\s*(\d{15,20})/g, '"CreatedAt": $1, "_rawCreatedAt": "$1"');
  const bundle = JSON.parse(tagged);
  if (!bundle || !bundle.Room) {
    throw new Error("Invalid QR Payment Tracker JSON backup file.");
  }
  return bundle;
}

export function downloadTextFile(content, fileName, mime = "application/json") {
  const blob = new Blob([content], { type: mime });
  triggerDownload(blob, fileName);
}

function triggerDownload(blob, fileName) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = fileName;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
