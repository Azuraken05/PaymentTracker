using PaymentTracker.Core.Enums;

namespace PaymentTracker.Core.Models;

/// <summary>
/// Base entity with GUID primary key, UTC tick timestamps, sync state, and soft-delete tombstone.
/// </summary>
public abstract class EntityBase
{
    public string Id { get; set; } = Guid.NewGuid().ToString("D");
    public long CreatedAt { get; set; } = DateTime.UtcNow.Ticks;
    public long UpdatedAt { get; set; } = DateTime.UtcNow.Ticks;
    public SyncState SyncState { get; set; } = SyncState.LocalOnly;
    public bool IsDeleted { get; set; }
}

public sealed class Room : EntityBase
{
    public const string DefaultReceiptPrefix = "RCP";
    public const string DefaultPaymentModesCsv = "Cash,GCash,Maya,GoTyme,Bank Transfer,Other Online";

    public string Name { get; set; } = string.Empty;
    public string OrganizationSubtitle { get; set; } = string.Empty;
    public string RoomKey { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public string OwnerUserId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public bool RequireApproval { get; set; } = true;
    public long? KeyExpiresAt { get; set; }
    public bool IsArchived { get; set; }
    public string ReceiptPrefix { get; set; } = DefaultReceiptPrefix;
    public string ReceiptFooterNote { get; set; } = string.Empty;
    public string EnabledPaymentModes { get; set; } = DefaultPaymentModesCsv;
    public bool RequireProofPhotoForOnline { get; set; }
    public RoomRole DefaultJoinRole { get; set; } = RoomRole.Collector;
    public bool IsLocalWorkspace { get; set; }

    public bool IsKeyExpired(long nowUtcTicks) => KeyExpiresAt.HasValue && KeyExpiresAt.Value > 0 && nowUtcTicks > KeyExpiresAt.Value;

    public IReadOnlyList<string> GetEnabledPaymentModesList()
    {
        if (string.IsNullOrWhiteSpace(EnabledPaymentModes))
        {
            return DefaultPaymentModesCsv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        return EnabledPaymentModes
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool IsPaymentModeEnabled(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return true;
        }
        return GetEnabledPaymentModesList().Any(m => string.Equals(m, mode.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public string GetCleanReceiptPrefix()
    {
        if (string.IsNullOrWhiteSpace(ReceiptPrefix))
        {
            return DefaultReceiptPrefix;
        }
        var clean = new string(ReceiptPrefix.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (clean.Length < 2)
        {
            return DefaultReceiptPrefix;
        }
        return clean.Length > 6 ? clean[..6] : clean;
    }
}

public sealed class RoomMember : EntityBase
{
    public string RoomId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public RoomRole Role { get; set; } = RoomRole.Collector;
    public MemberStatus Status { get; set; } = MemberStatus.Active;
    public string DeviceInfo { get; set; } = string.Empty;
    public long JoinedAt { get; set; } = DateTime.UtcNow.Ticks;
}

public sealed class Section : EntityBase
{
    public string RoomId { get; set; } = string.Empty;
    public string? ParentSectionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal TargetFeeAmount { get; set; }
    public long? DueDate { get; set; }
    public bool MergeGrossToParent { get; set; }

    public bool IsSubfolder => !string.IsNullOrWhiteSpace(ParentSectionId);
}

public sealed class Payment : EntityBase
{
    public string RoomId { get; set; } = string.Empty;
    public string SectionId { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public string ReceiptNo { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? StudentNumber { get; set; }
    public string StudentIdentityKey { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal AmountDue { get; set; }
    public decimal RemainingBalance { get; set; }
    public string PaymentMode { get; set; } = "Cash";
    public string? ReferenceNumber { get; set; }
    public string? LocalProofPath { get; set; }
    public string? RemoteProofUrl { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Paid;
    public string? VoidReason { get; set; }
    public long? VoidedAt { get; set; }
    public string? DuplicateOverrideReason { get; set; }
    public string Signature { get; set; } = string.Empty;
    public string? TurnoverId { get; set; }
    public string? LastEditedByName { get; set; }
    public long? LastEditedAt { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public RoomRole ActorRole { get; set; } = RoomRole.Owner;

    public string FullName => $"{FirstName} {LastName}".Trim();
    public bool IsVoided => Status == PaymentStatus.Voided;
    public bool IsPartial => Status == PaymentStatus.Partial && RemainingBalance > 0m;
    public bool IsEdited => LastEditedAt.HasValue && LastEditedAt.Value > 0;
    public string QrPayload => $"{ReceiptNo}|{Signature}";
    public string ActorAttribution => string.IsNullOrWhiteSpace(ActorName)
        ? "Owner (Local)"
        : $"{ActorName.Trim()} ({ActorRole.ToString().ToUpperInvariant()})";
}

public sealed class Expense : EntityBase
{
    public string RoomId { get; set; } = string.Empty;
    public string SectionId { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public ExpenseCategory Category { get; set; } = ExpenseCategory.Other;
    public string Notes { get; set; } = string.Empty;
    public bool PaidFromCash { get; set; } = true;
    public string? LocalProofPath { get; set; }
    public string? RemoteProofUrl { get; set; }
    public ExpenseStatus Status { get; set; } = ExpenseStatus.Active;
    public string? VoidReason { get; set; }
    public long? VoidedAt { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public RoomRole ActorRole { get; set; } = RoomRole.Owner;

    public bool IsVoided => Status == ExpenseStatus.Voided;
    public string ActorAttribution => string.IsNullOrWhiteSpace(ActorName)
        ? "Owner (Local)"
        : $"{ActorName.Trim()} ({ActorRole.ToString().ToUpperInvariant()})";
}

public sealed class RosterStudent : EntityBase
{
    public string RoomId { get; set; } = string.Empty;
    public string SectionId { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? StudentNumber { get; set; }

    public string FullName => $"{FirstName} {LastName}".Trim();
}

public sealed class AuditLog : EntityBase
{
    public string RoomId { get; set; } = string.Empty;
    public string? SectionId { get; set; }
    public string? SectionName { get; set; }
    public string? ReceiptNo { get; set; }
    public string ActionType { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public RoomRole ActorRole { get; set; } = RoomRole.Owner;
    public string DeviceInfo { get; set; } = string.Empty;

    public string ActorAttribution => string.IsNullOrWhiteSpace(ActorName)
        ? "Owner (Local)"
        : $"{ActorName.Trim()} ({ActorRole.ToString().ToUpperInvariant()})";
}

public static class AuditActions
{
    public const string RoomCreated = "ROOM_CREATED";
    public const string RoomSettingsUpdated = "ROOM_SETTINGS_UPDATED";
    public const string RoomArchived = "ROOM_ARCHIVED";
    public const string RoomUnarchived = "ROOM_UNARCHIVED";
    public const string RoomDeleted = "ROOM_DELETED";

    public const string MemberJoined = "MEMBER_JOINED";
    public const string MemberRoleChanged = "MEMBER_ROLE_CHANGED";
    public const string MemberRemoved = "MEMBER_REMOVED";

    public const string FolderCreated = "FOLDER_CREATED";
    public const string FolderUpdated = "FOLDER_UPDATED";
    public const string FolderDeleted = "FOLDER_DELETED";
    public const string FolderMergeUpdated = "FOLDER_MERGE_UPDATED";

    public const string PaymentRecorded = "PAYMENT_RECORDED";
    public const string PaymentVoided = "PAYMENT_VOIDED";
    public const string ReceiptEdited = "RECEIPT_EDITED";

    public const string ExpenseRecorded = "EXPENSE_RECORDED";
    public const string ExpenseVoided = "EXPENSE_VOIDED";

    public const string RosterStudentAdded = "ROSTER_STUDENT_ADDED";
    public const string RosterStudentRemoved = "ROSTER_STUDENT_REMOVED";

    public const string ExcelExported = "EXCEL_EXPORTED";
    public const string DatabaseBackup = "DATABASE_BACKUP";
    public const string QrVerificationFailed = "QR_VERIFICATION_FAILED";

    public const string DuplicatePaymentBlocked = "DUPLICATE_PAYMENT_BLOCKED";
    public const string DuplicatePaymentOverride = "DUPLICATE_PAYMENT_OVERRIDE";
    public const string DuplicateSyncConflict = "DUPLICATE_SYNC_CONFLICT";

    public const string CashTurnoverSubmitted = "CASH_TURNOVER_SUBMITTED";
    public const string CashTurnoverConfirmed = "CASH_TURNOVER_CONFIRMED";
    public const string CashTurnoverDisputed = "CASH_TURNOVER_DISPUTED";
    public const string CashDayClosed = "CASH_TURNOVER_DAY_CLOSED";

    public const string SecurityRoomLocked = "SECURITY_ROOM_LOCKED";
    public const string SecurityRoomUnlocked = "SECURITY_ROOM_UNLOCKED";
    public const string SecurityCredentialsRotated = "SECURITY_CREDENTIALS_ROTATED";
    public const string SecurityKeyRotated = "SECURITY_KEY_ROTATED";
    public const string SecuritySecretRotated = "SECURITY_SECRET_ROTATED";
    public const string SecurityMemberApproved = "SECURITY_MEMBER_APPROVED";
    public const string SecurityMemberBanned = "SECURITY_MEMBER_BANNED";
    public const string SecurityJoinFailed = "SECURITY_JOIN_FAILED";
}

public sealed class CashTurnover : EntityBase
{
    public string RoomId { get; set; } = string.Empty;
    public string SlipNo { get; set; } = string.Empty;
    public string CollectorId { get; set; } = string.Empty;
    public string CollectorName { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public decimal ExpectedAmount { get; set; }
    public decimal CountedAmount { get; set; }
    public decimal? OwnerCountedAmount { get; set; }
    public decimal Variance { get; set; }
    public string DenominationsJson { get; set; } = "{}";
    public string PaymentIdsJson { get; set; } = "[]";
    public string Note { get; set; } = string.Empty;
    public string? OwnerResponseNote { get; set; }
    public string? DisputeReason { get; set; }
    public TurnoverStatus Status { get; set; } = TurnoverStatus.Submitted;
    public string Signature { get; set; } = string.Empty;
    public long? ConfirmedAt { get; set; }

    public string QrPayload => $"TURNOVER|{SlipNo}|{Signature}";
}

public sealed class SyncOutboxItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("D");
    public string RoomId { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public SyncOperation Operation { get; set; } = SyncOperation.Upsert;
    public string PayloadJson { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public long NextAttemptAt { get; set; } = DateTime.UtcNow.Ticks;
    public long CreatedAt { get; set; } = DateTime.UtcNow.Ticks;
}

public sealed class Entitlement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("D");
    public string Scope { get; set; } = "User";
    public PlanTier Plan { get; set; } = PlanTier.Free;
    public bool HasRemoveAds { get; set; }
    public string? OrganizationName { get; set; }
    public EntitlementSource Source { get; set; } = EntitlementSource.Store;
    public long? ExpiresAt { get; set; }
    public long LastVerifiedAt { get; set; } = DateTime.UtcNow.Ticks;

    public bool IsActive(long nowUtcTicks) => !ExpiresAt.HasValue || ExpiresAt.Value > nowUtcTicks;

    public static string RoomScope(string roomId) => $"Room:{roomId}";
}
