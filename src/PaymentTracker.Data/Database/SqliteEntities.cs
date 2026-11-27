using System.Globalization;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using SQLite;

namespace PaymentTracker.Data.Database;

internal static class DecimalText
{
    public static string Encode(decimal value) => value.ToString("G", CultureInfo.InvariantCulture);
    public static decimal Decode(string? raw) =>
        decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
}

[Table("Rooms")]
public sealed class RoomRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    public string Name { get; set; } = string.Empty;
    public string OrganizationSubtitle { get; set; } = string.Empty;
    [Indexed(Unique = true)]
    public string RoomKey { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public string OwnerUserId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public bool RequireApproval { get; set; }
    public long? KeyExpiresAt { get; set; }
    public bool IsArchived { get; set; }
    public string ReceiptPrefix { get; set; } = Room.DefaultReceiptPrefix;
    public string ReceiptFooterNote { get; set; } = string.Empty;
    public string EnabledPaymentModes { get; set; } = Room.DefaultPaymentModesCsv;
    public bool RequireProofPhotoForOnline { get; set; }
    public int DefaultJoinRole { get; set; }
    public bool IsLocalWorkspace { get; set; }

    public Room ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        Name = Name,
        OrganizationSubtitle = OrganizationSubtitle,
        RoomKey = RoomKey,
        PasswordHash = PasswordHash,
        PasswordSalt = PasswordSalt,
        OwnerUserId = OwnerUserId,
        OwnerName = OwnerName,
        IsLocked = IsLocked,
        RequireApproval = RequireApproval,
        KeyExpiresAt = KeyExpiresAt,
        IsArchived = IsArchived,
        ReceiptPrefix = ReceiptPrefix,
        ReceiptFooterNote = ReceiptFooterNote,
        EnabledPaymentModes = EnabledPaymentModes,
        RequireProofPhotoForOnline = RequireProofPhotoForOnline,
        DefaultJoinRole = (RoomRole)DefaultJoinRole,
        IsLocalWorkspace = IsLocalWorkspace
    };

    public static RoomRow FromDomain(Room r) => new()
    {
        Id = r.Id,
        CreatedAt = r.CreatedAt,
        UpdatedAt = r.UpdatedAt,
        SyncState = (int)r.SyncState,
        IsDeleted = r.IsDeleted,
        Name = r.Name,
        OrganizationSubtitle = r.OrganizationSubtitle,
        RoomKey = r.RoomKey,
        PasswordHash = r.PasswordHash,
        PasswordSalt = r.PasswordSalt,
        OwnerUserId = r.OwnerUserId,
        OwnerName = r.OwnerName,
        IsLocked = r.IsLocked,
        RequireApproval = r.RequireApproval,
        KeyExpiresAt = r.KeyExpiresAt,
        IsArchived = r.IsArchived,
        ReceiptPrefix = r.ReceiptPrefix,
        ReceiptFooterNote = r.ReceiptFooterNote,
        EnabledPaymentModes = r.EnabledPaymentModes,
        RequireProofPhotoForOnline = r.RequireProofPhotoForOnline,
        DefaultJoinRole = (int)r.DefaultJoinRole,
        IsLocalWorkspace = r.IsLocalWorkspace
    };
}

[Table("RoomMembers")]
public sealed class RoomMemberRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    [Indexed]
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public int Role { get; set; }
    public int Status { get; set; }
    public string DeviceInfo { get; set; } = string.Empty;
    public long JoinedAt { get; set; }

    public RoomMember ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        RoomId = RoomId,
        UserId = UserId,
        UserName = UserName,
        UserEmail = UserEmail,
        Role = (RoomRole)Role,
        Status = (MemberStatus)Status,
        DeviceInfo = DeviceInfo,
        JoinedAt = JoinedAt
    };

    public static RoomMemberRow FromDomain(RoomMember m) => new()
    {
        Id = m.Id,
        CreatedAt = m.CreatedAt,
        UpdatedAt = m.UpdatedAt,
        SyncState = (int)m.SyncState,
        IsDeleted = m.IsDeleted,
        RoomId = m.RoomId,
        UserId = m.UserId,
        UserName = m.UserName,
        UserEmail = m.UserEmail,
        Role = (int)m.Role,
        Status = (int)m.Status,
        DeviceInfo = m.DeviceInfo,
        JoinedAt = m.JoinedAt
    };
}

[Table("Sections")]
public sealed class SectionRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    [Indexed]
    public string? ParentSectionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string TargetFeeAmount { get; set; } = "0";
    public long? DueDate { get; set; }
    public bool MergeGrossToParent { get; set; }

    public Section ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        RoomId = RoomId,
        ParentSectionId = ParentSectionId,
        Name = Name,
        Description = Description,
        TargetFeeAmount = DecimalText.Decode(TargetFeeAmount),
        DueDate = DueDate,
        MergeGrossToParent = MergeGrossToParent
    };

    public static SectionRow FromDomain(Section s) => new()
    {
        Id = s.Id,
        CreatedAt = s.CreatedAt,
        UpdatedAt = s.UpdatedAt,
        SyncState = (int)s.SyncState,
        IsDeleted = s.IsDeleted,
        RoomId = s.RoomId,
        ParentSectionId = s.ParentSectionId,
        Name = s.Name,
        Description = s.Description,
        TargetFeeAmount = DecimalText.Encode(s.TargetFeeAmount),
        DueDate = s.DueDate,
        MergeGrossToParent = s.MergeGrossToParent
    };
}

[Table("Payments")]
public sealed class PaymentRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    [Indexed]
    public string SectionId { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    [Indexed(Unique = true)]
    public string ReceiptNo { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? StudentNumber { get; set; }
    [Indexed]
    public string StudentIdentityKey { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string Amount { get; set; } = "0";
    public string AmountDue { get; set; } = "0";
    public string RemainingBalance { get; set; } = "0";
    public string PaymentMode { get; set; } = "Cash";
    public string? ReferenceNumber { get; set; }
    public string? LocalProofPath { get; set; }
    public string? RemoteProofUrl { get; set; }
    public int Status { get; set; }
    public string? VoidReason { get; set; }
    public long? VoidedAt { get; set; }
    public string? DuplicateOverrideReason { get; set; }
    public string Signature { get; set; } = string.Empty;
    public string? TurnoverId { get; set; }
    public string? LastEditedByName { get; set; }
    public long? LastEditedAt { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public int ActorRole { get; set; }

    public Payment ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        RoomId = RoomId,
        SectionId = SectionId,
        SectionName = SectionName,
        ReceiptNo = ReceiptNo,
        FirstName = FirstName,
        LastName = LastName,
        StudentNumber = StudentNumber,
        StudentIdentityKey = StudentIdentityKey,
        Purpose = Purpose,
        Amount = DecimalText.Decode(Amount),
        AmountDue = DecimalText.Decode(AmountDue),
        RemainingBalance = DecimalText.Decode(RemainingBalance),
        PaymentMode = PaymentMode,
        ReferenceNumber = ReferenceNumber,
        LocalProofPath = LocalProofPath,
        RemoteProofUrl = RemoteProofUrl,
        Status = (PaymentStatus)Status,
        VoidReason = VoidReason,
        VoidedAt = VoidedAt,
        DuplicateOverrideReason = DuplicateOverrideReason,
        Signature = Signature,
        TurnoverId = TurnoverId,
        LastEditedByName = LastEditedByName,
        LastEditedAt = LastEditedAt,
        ActorUserId = ActorUserId,
        ActorName = ActorName,
        ActorRole = (RoomRole)ActorRole
    };

    public static PaymentRow FromDomain(Payment p) => new()
    {
        Id = p.Id,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt,
        SyncState = (int)p.SyncState,
        IsDeleted = p.IsDeleted,
        RoomId = p.RoomId,
        SectionId = p.SectionId,
        SectionName = p.SectionName,
        ReceiptNo = p.ReceiptNo,
        FirstName = p.FirstName,
        LastName = p.LastName,
        StudentNumber = p.StudentNumber,
        StudentIdentityKey = p.StudentIdentityKey,
        Purpose = p.Purpose,
        Amount = DecimalText.Encode(p.Amount),
        AmountDue = DecimalText.Encode(p.AmountDue),
        RemainingBalance = DecimalText.Encode(p.RemainingBalance),
        PaymentMode = p.PaymentMode,
        ReferenceNumber = p.ReferenceNumber,
        LocalProofPath = p.LocalProofPath,
        RemoteProofUrl = p.RemoteProofUrl,
        Status = (int)p.Status,
        VoidReason = p.VoidReason,
        VoidedAt = p.VoidedAt,
        DuplicateOverrideReason = p.DuplicateOverrideReason,
        Signature = p.Signature,
        TurnoverId = p.TurnoverId,
        LastEditedByName = p.LastEditedByName,
        LastEditedAt = p.LastEditedAt,
        ActorUserId = p.ActorUserId,
        ActorName = p.ActorName,
        ActorRole = (int)p.ActorRole
    };
}

[Table("Expenses")]
public sealed class ExpenseRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    [Indexed]
    public string SectionId { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Amount { get; set; } = "0";
    public int Category { get; set; }
    public string Notes { get; set; } = string.Empty;
    public bool PaidFromCash { get; set; }
    public string? LocalProofPath { get; set; }
    public string? RemoteProofUrl { get; set; }
    public int Status { get; set; }
    public string? VoidReason { get; set; }
    public long? VoidedAt { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public int ActorRole { get; set; }

    public Expense ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        RoomId = RoomId,
        SectionId = SectionId,
        SectionName = SectionName,
        Title = Title,
        Amount = DecimalText.Decode(Amount),
        Category = (ExpenseCategory)Category,
        Notes = Notes,
        PaidFromCash = PaidFromCash,
        LocalProofPath = LocalProofPath,
        RemoteProofUrl = RemoteProofUrl,
        Status = (ExpenseStatus)Status,
        VoidReason = VoidReason,
        VoidedAt = VoidedAt,
        ActorUserId = ActorUserId,
        ActorName = ActorName,
        ActorRole = (RoomRole)ActorRole
    };

    public static ExpenseRow FromDomain(Expense e) => new()
    {
        Id = e.Id,
        CreatedAt = e.CreatedAt,
        UpdatedAt = e.UpdatedAt,
        SyncState = (int)e.SyncState,
        IsDeleted = e.IsDeleted,
        RoomId = e.RoomId,
        SectionId = e.SectionId,
        SectionName = e.SectionName,
        Title = e.Title,
        Amount = DecimalText.Encode(e.Amount),
        Category = (int)e.Category,
        Notes = e.Notes,
        PaidFromCash = e.PaidFromCash,
        LocalProofPath = e.LocalProofPath,
        RemoteProofUrl = e.RemoteProofUrl,
        Status = (int)e.Status,
        VoidReason = e.VoidReason,
        VoidedAt = e.VoidedAt,
        ActorUserId = e.ActorUserId,
        ActorName = e.ActorName,
        ActorRole = (int)e.ActorRole
    };
}

[Table("RosterStudents")]
public sealed class RosterStudentRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    [Indexed]
    public string SectionId { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? StudentNumber { get; set; }

    public RosterStudent ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        RoomId = RoomId,
        SectionId = SectionId,
        FirstName = FirstName,
        LastName = LastName,
        StudentNumber = StudentNumber
    };

    public static RosterStudentRow FromDomain(RosterStudent s) => new()
    {
        Id = s.Id,
        CreatedAt = s.CreatedAt,
        UpdatedAt = s.UpdatedAt,
        SyncState = (int)s.SyncState,
        IsDeleted = s.IsDeleted,
        RoomId = s.RoomId,
        SectionId = s.SectionId,
        FirstName = s.FirstName,
        LastName = s.LastName,
        StudentNumber = s.StudentNumber
    };
}

[Table("AuditLogs")]
public sealed class AuditLogRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    public string? SectionId { get; set; }
    public string? SectionName { get; set; }
    public string? ReceiptNo { get; set; }
    [Indexed]
    public string ActionType { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public int ActorRole { get; set; }
    public string DeviceInfo { get; set; } = string.Empty;

    public AuditLog ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        RoomId = RoomId,
        SectionId = SectionId,
        SectionName = SectionName,
        ReceiptNo = ReceiptNo,
        ActionType = ActionType,
        Details = Details,
        ActorUserId = ActorUserId,
        ActorName = ActorName,
        ActorRole = (RoomRole)ActorRole,
        DeviceInfo = DeviceInfo
    };

    public static AuditLogRow FromDomain(AuditLog l) => new()
    {
        Id = l.Id,
        CreatedAt = l.CreatedAt,
        UpdatedAt = l.UpdatedAt,
        SyncState = (int)l.SyncState,
        IsDeleted = l.IsDeleted,
        RoomId = l.RoomId,
        SectionId = l.SectionId,
        SectionName = l.SectionName,
        ReceiptNo = l.ReceiptNo,
        ActionType = l.ActionType,
        Details = l.Details,
        ActorUserId = l.ActorUserId,
        ActorName = l.ActorName,
        ActorRole = (int)l.ActorRole,
        DeviceInfo = l.DeviceInfo
    };
}

[Table("CashTurnovers")]
public sealed class CashTurnoverRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }

    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    [Indexed(Unique = true)]
    public string SlipNo { get; set; } = string.Empty;
    public string CollectorId { get; set; } = string.Empty;
    public string CollectorName { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public string ExpectedAmount { get; set; } = "0";
    public string CountedAmount { get; set; } = "0";
    public string? OwnerCountedAmount { get; set; }
    public string Variance { get; set; } = "0";
    public string DenominationsJson { get; set; } = "{}";
    public string PaymentIdsJson { get; set; } = "[]";
    public string Note { get; set; } = string.Empty;
    public string? OwnerResponseNote { get; set; }
    public string? DisputeReason { get; set; }
    public int Status { get; set; }
    public string Signature { get; set; } = string.Empty;
    public long? ConfirmedAt { get; set; }

    public CashTurnover ToDomain() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        SyncState = (SyncState)SyncState,
        IsDeleted = IsDeleted,
        RoomId = RoomId,
        SlipNo = SlipNo,
        CollectorId = CollectorId,
        CollectorName = CollectorName,
        OwnerId = OwnerId,
        OwnerName = OwnerName,
        ExpectedAmount = DecimalText.Decode(ExpectedAmount),
        CountedAmount = DecimalText.Decode(CountedAmount),
        OwnerCountedAmount = OwnerCountedAmount is null ? null : DecimalText.Decode(OwnerCountedAmount),
        Variance = DecimalText.Decode(Variance),
        DenominationsJson = DenominationsJson,
        PaymentIdsJson = PaymentIdsJson,
        Note = Note,
        OwnerResponseNote = OwnerResponseNote,
        DisputeReason = DisputeReason,
        Status = (TurnoverStatus)Status,
        Signature = Signature,
        ConfirmedAt = ConfirmedAt
    };

    public static CashTurnoverRow FromDomain(CashTurnover t) => new()
    {
        Id = t.Id,
        CreatedAt = t.CreatedAt,
        UpdatedAt = t.UpdatedAt,
        SyncState = (int)t.SyncState,
        IsDeleted = t.IsDeleted,
        RoomId = t.RoomId,
        SlipNo = t.SlipNo,
        CollectorId = t.CollectorId,
        CollectorName = t.CollectorName,
        OwnerId = t.OwnerId,
        OwnerName = t.OwnerName,
        ExpectedAmount = DecimalText.Encode(t.ExpectedAmount),
        CountedAmount = DecimalText.Encode(t.CountedAmount),
        OwnerCountedAmount = t.OwnerCountedAmount.HasValue ? DecimalText.Encode(t.OwnerCountedAmount.Value) : null,
        Variance = DecimalText.Encode(t.Variance),
        DenominationsJson = t.DenominationsJson,
        PaymentIdsJson = t.PaymentIdsJson,
        Note = t.Note,
        OwnerResponseNote = t.OwnerResponseNote,
        DisputeReason = t.DisputeReason,
        Status = (int)t.Status,
        Signature = t.Signature,
        ConfirmedAt = t.ConfirmedAt
    };
}

[Table("SyncOutbox")]
public sealed class SyncOutboxRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    [Indexed]
    public string RoomId { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public int Operation { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public long NextAttemptAt { get; set; }
    public long CreatedAt { get; set; }

    public SyncOutboxItem ToDomain() => new()
    {
        Id = Id,
        RoomId = RoomId,
        EntityType = EntityType,
        EntityId = EntityId,
        Operation = (SyncOperation)Operation,
        PayloadJson = PayloadJson,
        Attempts = Attempts,
        LastError = LastError,
        NextAttemptAt = NextAttemptAt,
        CreatedAt = CreatedAt
    };

    public static SyncOutboxRow FromDomain(SyncOutboxItem i) => new()
    {
        Id = i.Id,
        RoomId = i.RoomId,
        EntityType = i.EntityType,
        EntityId = i.EntityId,
        Operation = (int)i.Operation,
        PayloadJson = i.PayloadJson,
        Attempts = i.Attempts,
        LastError = i.LastError,
        NextAttemptAt = i.NextAttemptAt,
        CreatedAt = i.CreatedAt
    };
}

[Table("Entitlements")]
public sealed class EntitlementRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;
    public string Scope { get; set; } = "User";
    public int Plan { get; set; }
    public bool HasRemoveAds { get; set; }
    public string? OrganizationName { get; set; }
    public int Source { get; set; }
    public long? ExpiresAt { get; set; }
    public long LastVerifiedAt { get; set; }

    public Entitlement ToDomain() => new()
    {
        Id = Id,
        Scope = Scope,
        Plan = (PlanTier)Plan,
        HasRemoveAds = HasRemoveAds,
        OrganizationName = OrganizationName,
        Source = (EntitlementSource)Source,
        ExpiresAt = ExpiresAt,
        LastVerifiedAt = LastVerifiedAt
    };

    public static EntitlementRow FromDomain(Entitlement e) => new()
    {
        Id = e.Id,
        Scope = e.Scope,
        Plan = (int)e.Plan,
        HasRemoveAds = e.HasRemoveAds,
        OrganizationName = e.OrganizationName,
        Source = (int)e.Source,
        ExpiresAt = e.ExpiresAt,
        LastVerifiedAt = e.LastVerifiedAt
    };
}
