using System.Text.Json;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Server.Data;

namespace PaymentTracker.Server.Services;

public sealed class LedgerVectorIndexer
{
    private readonly ServerDatabase _db;
    private readonly IEmbeddingProvider _embedder;

    public LedgerVectorIndexer(ServerDatabase db, IEmbeddingProvider embedder)
    {
        _db = db;
        _embedder = embedder;
    }

    public async Task IndexSyncedItemAsync(string orgId, string roomId, SyncOutboxItem item, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(item.EntityType) || string.IsNullOrWhiteSpace(item.EntityId)) return;

        var isDeleted = item.Operation == Core.Enums.SyncOperation.Delete;
        string sectionId = string.Empty;
        string label = item.EntityId;
        string compactText = string.Empty;

        try
        {
            switch (item.EntityType)
            {
                case "Payment":
                {
                    var p = JsonSerializer.Deserialize<Payment>(item.PayloadJson);
                    if (p is null) return;
                    isDeleted = isDeleted || p.IsDeleted;
                    sectionId = p.SectionId;
                    label = string.IsNullOrWhiteSpace(p.ReceiptNo) ? p.Id : p.ReceiptNo;
                    // Minimize PII: initials + student number + receipt details
                    var initials = BuildInitials(p.FirstName, p.LastName);
                    compactText = $"Payment Receipt {p.ReceiptNo} | Folder {p.SectionName} | Payer {initials} ({p.StudentNumber}) | Purpose {p.Purpose} | Amount {CurrencyFormatter.FormatPhp(p.Amount)} | Mode {p.PaymentMode} | Status {p.Status} | Ref {p.ReferenceNumber}";
                    break;
                }
                case "Expense":
                {
                    var e = JsonSerializer.Deserialize<Expense>(item.PayloadJson);
                    if (e is null) return;
                    isDeleted = isDeleted || e.IsDeleted;
                    sectionId = e.SectionId;
                    label = string.IsNullOrWhiteSpace(e.Title) ? e.Id : e.Title;
                    compactText = $"Expense {e.Title} | Folder {e.SectionName} | Category {e.Category} | Amount {CurrencyFormatter.FormatPhp(e.Amount)} | Status {e.Status} | Notes {e.Notes}";
                    break;
                }
                case "Disbursement":
                {
                    var d = JsonSerializer.Deserialize<Disbursement>(item.PayloadJson);
                    if (d is null) return;
                    isDeleted = isDeleted || d.IsDeleted;
                    sectionId = d.SectionId;
                    label = $"{d.Type}: {d.PayeeName}";
                    compactText = $"Disbursement {d.Type} | Folder {d.SectionName} | Payee {d.PayeeName} | Amount {CurrencyFormatter.FormatPhp(d.Amount)} | Mode {d.PaymentMode} | LinkedPayment {d.LinkedPaymentId} | Reason {d.Reason} | Status {d.Status}";
                    break;
                }
                case "Section":
                {
                    var s = JsonSerializer.Deserialize<Section>(item.PayloadJson);
                    if (s is null) return;
                    isDeleted = isDeleted || s.IsDeleted;
                    sectionId = s.Id;
                    label = s.Name;
                    compactText = $"Folder {s.Name} | Description {s.Description} | TargetFee {CurrencyFormatter.FormatPhp(s.TargetFeeAmount)}";
                    break;
                }
                case "RosterStudent":
                {
                    var r = JsonSerializer.Deserialize<RosterStudent>(item.PayloadJson);
                    if (r is null) return;
                    isDeleted = isDeleted || r.IsDeleted;
                    sectionId = r.SectionId;
                    label = string.IsNullOrWhiteSpace(r.StudentNumber) ? BuildInitials(r.FirstName, r.LastName) : r.StudentNumber;
                    compactText = $"Roster Student {BuildInitials(r.FirstName, r.LastName)} ({r.StudentNumber}) | SectionId {r.SectionId}";
                    break;
                }
                case "AuditLog":
                {
                    var a = JsonSerializer.Deserialize<AuditLog>(item.PayloadJson);
                    if (a is null) return;
                    isDeleted = isDeleted || a.IsDeleted;
                    sectionId = a.SectionId ?? string.Empty;
                    label = $"{a.ActionType} {a.ReceiptNo}".Trim();
                    compactText = $"Audit {a.ActionType} | Folder {a.SectionName} | Receipt {a.ReceiptNo} | {a.Details}";
                    break;
                }
                default:
                    return;
            }
        }
        catch
        {
            return;
        }

        await IndexRecordAsync(orgId, roomId, sectionId, item.EntityType, item.EntityId, label, compactText, isDeleted, ct);
    }

    public async Task IndexRecordAsync(
        string orgId,
        string roomId,
        string sectionId,
        string entityType,
        string entityId,
        string label,
        string compactText,
        bool isDeleted,
        CancellationToken ct = default)
    {
        var vecId = $"{roomId}:{entityType}:{entityId}";
        await using var conn = await _db.OpenConnectionAsync(ct);

        if (isDeleted)
        {
            await using var del = conn.CreateCommand();
            del.CommandText = "DELETE FROM AssistantVectors WHERE Id = $id;";
            del.Parameters.AddWithValue("$id", vecId);
            await del.ExecuteNonQueryAsync(ct);
            return;
        }

        float[] vector = Array.Empty<float>();
        try
        {
            vector = await _embedder.EmbedAsync(compactText, ct);
        }
        catch
        {
            // Keep empty vector so lexical retrieval still succeeds when embedder is busy/unconfigured
        }

        var vectorJson = JsonSerializer.Serialize(vector);
        await using var up = conn.CreateCommand();
        up.CommandText = """
            INSERT INTO AssistantVectors (Id, OrgId, RoomId, SectionId, EntityType, EntityId, Label, ContentText, VectorJson, UpdatedAt)
            VALUES ($id, $orgId, $roomId, $secId, $type, $eid, $label, $text, $vec, $now)
            ON CONFLICT(Id) DO UPDATE SET
                OrgId = excluded.OrgId,
                SectionId = excluded.SectionId,
                Label = excluded.Label,
                ContentText = excluded.ContentText,
                VectorJson = excluded.VectorJson,
                UpdatedAt = excluded.UpdatedAt;
            """;
        up.Parameters.AddWithValue("$id", vecId);
        up.Parameters.AddWithValue("$orgId", orgId ?? string.Empty);
        up.Parameters.AddWithValue("$roomId", roomId);
        up.Parameters.AddWithValue("$secId", sectionId ?? string.Empty);
        up.Parameters.AddWithValue("$type", entityType);
        up.Parameters.AddWithValue("$eid", entityId);
        up.Parameters.AddWithValue("$label", label);
        up.Parameters.AddWithValue("$text", compactText);
        up.Parameters.AddWithValue("$vec", vectorJson);
        up.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
        await up.ExecuteNonQueryAsync(ct);
    }

    private static string BuildInitials(string firstName, string lastName)
    {
        var f = string.IsNullOrWhiteSpace(firstName) ? "?" : $"{char.ToUpperInvariant(firstName.Trim()[0])}.";
        var l = string.IsNullOrWhiteSpace(lastName) ? string.Empty : $"{char.ToUpperInvariant(lastName.Trim()[0])}.";
        return $"{f} {l}".Trim();
    }
}
