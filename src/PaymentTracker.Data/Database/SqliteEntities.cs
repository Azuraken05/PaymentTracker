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
    public bool RequireApprovalForRelease { get; set; }
    public int DefaultJoinRole { get; set; }
    public bool IsLocalWorkspace { get; set; }
    public string? OrgId { get; set; }
    public string PrimaryColorHex { get; set; } = string.Empty;
    public string LogoUrl { get; set; } = string.Empty;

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
        RequireApprovalForRelease = RequireApprovalForRelease,
        DefaultJoinRole = (RoomRole)DefaultJoinRole,
        IsLocalWorkspace = IsLocalWorkspace,
        OrgId = OrgId,
        PrimaryColorHex = PrimaryColorHex,
        LogoUrl = LogoUrl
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
        RequireApprovalForRelease = r.RequireApprovalForRelease,
        DefaultJoinRole = (int)r.DefaultJoinRole,
        IsLocalWorkspace = r.IsLocalWorkspace,
        OrgId = r.OrgId,
        PrimaryColorHex = r.PrimaryColorHex,
        LogoUrl = r.LogoUrl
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
    public string? BatchId { get; set; }
    public string ItemsHash { get; set; } = string.Empty;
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
        BatchId = BatchId,
        ItemsHash = ItemsHash,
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
        BatchId = p.BatchId,
        ItemsHash = p.ItemsHash,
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

[Table("Orgs")]
public sealed class OrgRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string LogoUrl { get; set; } = string.Empty;
    public string PrimaryColorHex { get; set; } = "#0F172A";
    public int LicenseStatus { get; set; }
    public int Seats { get; set; } = 250;
    public int SeatsUsed { get; set; }
    public string EmailDomains { get; set; } = string.Empty;
    public string OwnerUserId { get; set; } = string.Empty;

    public Org ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        Name = Name, Subtitle = Subtitle, LogoUrl = LogoUrl, PrimaryColorHex = PrimaryColorHex,
        LicenseStatus = (OrgLicenseStatus)LicenseStatus, Seats = Seats, SeatsUsed = SeatsUsed,
        EmailDomains = EmailDomains, OwnerUserId = OwnerUserId
    };

    public static OrgRow FromDomain(Org o) => new()
    {
        Id = o.Id, CreatedAt = o.CreatedAt, UpdatedAt = o.UpdatedAt, SyncState = (int)o.SyncState, IsDeleted = o.IsDeleted,
        Name = o.Name, Subtitle = o.Subtitle, LogoUrl = o.LogoUrl, PrimaryColorHex = o.PrimaryColorHex,
        LicenseStatus = (int)o.LicenseStatus, Seats = o.Seats, SeatsUsed = o.SeatsUsed,
        EmailDomains = o.EmailDomains, OwnerUserId = o.OwnerUserId
    };
}

[Table("OrgMembers")]
public sealed class OrgMemberRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    [Indexed] public string OrgId { get; set; } = string.Empty;
    [Indexed] public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public int Role { get; set; }
    public string? ApprovedBy { get; set; }
    public long? ApprovedAt { get; set; }

    public OrgMember ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        OrgId = OrgId, UserId = UserId, UserName = UserName, UserEmail = UserEmail,
        Role = (OrgRole)Role, ApprovedBy = ApprovedBy, ApprovedAt = ApprovedAt
    };

    public static OrgMemberRow FromDomain(OrgMember m) => new()
    {
        Id = m.Id, CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt, SyncState = (int)m.SyncState, IsDeleted = m.IsDeleted,
        OrgId = m.OrgId, UserId = m.UserId, UserName = m.UserName, UserEmail = m.UserEmail,
        Role = (int)m.Role, ApprovedBy = m.ApprovedBy, ApprovedAt = m.ApprovedAt
    };
}

[Table("IdentityFormatPolicies")]
public sealed class IdentityFormatPolicyRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    public string? OrgId { get; set; }
    public string? RoomId { get; set; }
    public string Label { get; set; } = "Student No.";
    public string? Prefix { get; set; }
    public int BodyLength { get; set; } = 6;
    public int CharSet { get; set; }
    public string? Regex { get; set; }
    public bool Required { get; set; }
    public string Example { get; set; } = "02000123456";

    public IdentityFormatPolicy ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        OrgId = OrgId, RoomId = RoomId, Label = Label, Prefix = Prefix, BodyLength = BodyLength,
        CharSet = (IdentityCharSet)CharSet, Regex = Regex, Required = Required, Example = Example
    };

    public static IdentityFormatPolicyRow FromDomain(IdentityFormatPolicy p) => new()
    {
        Id = p.Id, CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt, SyncState = (int)p.SyncState, IsDeleted = p.IsDeleted,
        OrgId = p.OrgId, RoomId = p.RoomId, Label = p.Label, Prefix = p.Prefix, BodyLength = p.BodyLength,
        CharSet = (int)p.CharSet, Regex = p.Regex, Required = p.Required, Example = p.Example
    };
}

[Table("Categories")]
public sealed class CategoryRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    public string? OrgId { get; set; }
    public string? RoomId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public Category ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        OrgId = OrgId, RoomId = RoomId, Name = Name, SortOrder = SortOrder, IsActive = IsActive
    };

    public static CategoryRow FromDomain(Category c) => new()
    {
        Id = c.Id, CreatedAt = c.CreatedAt, UpdatedAt = c.UpdatedAt, SyncState = (int)c.SyncState, IsDeleted = c.IsDeleted,
        OrgId = c.OrgId, RoomId = c.RoomId, Name = c.Name, SortOrder = c.SortOrder, IsActive = c.IsActive
    };
}

[Table("CatalogItems")]
public sealed class CatalogItemRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    [Indexed] public string CategoryId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? DefaultUnitPrice { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public CatalogItem ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        CategoryId = CategoryId, Name = Name,
        DefaultUnitPrice = string.IsNullOrWhiteSpace(DefaultUnitPrice) ? null : DecimalText.Decode(DefaultUnitPrice),
        SortOrder = SortOrder, IsActive = IsActive
    };

    public static CatalogItemRow FromDomain(CatalogItem i) => new()
    {
        Id = i.Id, CreatedAt = i.CreatedAt, UpdatedAt = i.UpdatedAt, SyncState = (int)i.SyncState, IsDeleted = i.IsDeleted,
        CategoryId = i.CategoryId, Name = i.Name,
        DefaultUnitPrice = i.DefaultUnitPrice.HasValue ? DecimalText.Encode(i.DefaultUnitPrice.Value) : null,
        SortOrder = i.SortOrder, IsActive = i.IsActive
    };
}

[Table("PaymentBatches")]
public sealed class PaymentBatchRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    [Indexed] public string RoomId { get; set; } = string.Empty;
    public string SectionId { get; set; } = string.Empty;
    public string BatchReceiptNo { get; set; } = string.Empty;
    public string PayerName { get; set; } = string.Empty;
    public string TotalAmount { get; set; } = "0";
    public int PlayerCount { get; set; }
    public string PaymentMode { get; set; } = "Cash";
    public string? ReferenceNumber { get; set; }
    public string? LocalProofPath { get; set; }
    public string? RemoteProofUrl { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public int ActorRole { get; set; }

    public PaymentBatch ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        RoomId = RoomId, SectionId = SectionId, BatchReceiptNo = BatchReceiptNo, PayerName = PayerName,
        TotalAmount = DecimalText.Decode(TotalAmount), PlayerCount = PlayerCount, PaymentMode = PaymentMode,
        ReferenceNumber = ReferenceNumber, LocalProofPath = LocalProofPath, RemoteProofUrl = RemoteProofUrl,
        ActorUserId = ActorUserId, ActorName = ActorName, ActorRole = (RoomRole)ActorRole
    };

    public static PaymentBatchRow FromDomain(PaymentBatch b) => new()
    {
        Id = b.Id, CreatedAt = b.CreatedAt, UpdatedAt = b.UpdatedAt, SyncState = (int)b.SyncState, IsDeleted = b.IsDeleted,
        RoomId = b.RoomId, SectionId = b.SectionId, BatchReceiptNo = b.BatchReceiptNo, PayerName = b.PayerName,
        TotalAmount = DecimalText.Encode(b.TotalAmount), PlayerCount = b.PlayerCount, PaymentMode = b.PaymentMode,
        ReferenceNumber = b.ReferenceNumber, LocalProofPath = b.LocalProofPath, RemoteProofUrl = b.RemoteProofUrl,
        ActorUserId = b.ActorUserId, ActorName = b.ActorName, ActorRole = (int)b.ActorRole
    };
}

[Table("PaymentItems")]
public sealed class PaymentItemRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    [Indexed] public string PaymentId { get; set; } = string.Empty;
    public string CategoryId { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string? CatalogItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public int Quantity { get; set; } = 1;
    public string UnitPrice { get; set; } = "0";
    public string LineTotal { get; set; } = "0";
    public string Note { get; set; } = string.Empty;

    public PaymentItem ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        PaymentId = PaymentId, CategoryId = CategoryId, CategoryName = CategoryName, CatalogItemId = CatalogItemId,
        ItemName = ItemName, Quantity = Quantity, UnitPrice = DecimalText.Decode(UnitPrice),
        LineTotal = DecimalText.Decode(LineTotal), Note = Note
    };

    public static PaymentItemRow FromDomain(PaymentItem i) => new()
    {
        Id = i.Id, CreatedAt = i.CreatedAt, UpdatedAt = i.UpdatedAt, SyncState = (int)i.SyncState, IsDeleted = i.IsDeleted,
        PaymentId = i.PaymentId, CategoryId = i.CategoryId, CategoryName = i.CategoryName, CatalogItemId = i.CatalogItemId,
        ItemName = i.ItemName, Quantity = i.Quantity, UnitPrice = DecimalText.Encode(i.UnitPrice),
        LineTotal = DecimalText.Encode(i.LineTotal), Note = i.Note
    };
}

[Table("Disbursements")]
public sealed class DisbursementRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    [Indexed] public string RoomId { get; set; } = string.Empty;
    [Indexed] public string SectionId { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public int Type { get; set; }
    public string PayeeName { get; set; } = string.Empty;
    public string? PayeeStudentIdentity { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Amount { get; set; } = "0";
    public string PaymentMode { get; set; } = "Cash";
    public string? ReferenceNumber { get; set; }
    public string? LocalProofPath { get; set; }
    public string? RemoteProofUrl { get; set; }
    public int Status { get; set; }
    public string? ApprovedByUserId { get; set; }
    public long? ApprovedAt { get; set; }
    public string? VoidReason { get; set; }
    public long? VoidedAt { get; set; }
    public string? LinkedPaymentId { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public int ActorRole { get; set; }

    public Disbursement ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        RoomId = RoomId, SectionId = SectionId, SectionName = SectionName, Type = (DisbursementType)Type,
        PayeeName = PayeeName, PayeeStudentIdentity = PayeeStudentIdentity, Reason = Reason,
        Amount = DecimalText.Decode(Amount), PaymentMode = PaymentMode, ReferenceNumber = ReferenceNumber,
        LocalProofPath = LocalProofPath, RemoteProofUrl = RemoteProofUrl, Status = (DisbursementStatus)Status,
        ApprovedByUserId = ApprovedByUserId, ApprovedAt = ApprovedAt, VoidReason = VoidReason, VoidedAt = VoidedAt,
        LinkedPaymentId = LinkedPaymentId, ActorUserId = ActorUserId, ActorName = ActorName, ActorRole = (RoomRole)ActorRole
    };

    public static DisbursementRow FromDomain(Disbursement d) => new()
    {
        Id = d.Id, CreatedAt = d.CreatedAt, UpdatedAt = d.UpdatedAt, SyncState = (int)d.SyncState, IsDeleted = d.IsDeleted,
        RoomId = d.RoomId, SectionId = d.SectionId, SectionName = d.SectionName, Type = (int)d.Type,
        PayeeName = d.PayeeName, PayeeStudentIdentity = d.PayeeStudentIdentity, Reason = d.Reason,
        Amount = DecimalText.Encode(d.Amount), PaymentMode = d.PaymentMode, ReferenceNumber = d.ReferenceNumber,
        LocalProofPath = d.LocalProofPath, RemoteProofUrl = d.RemoteProofUrl, Status = (int)d.Status,
        ApprovedByUserId = d.ApprovedByUserId, ApprovedAt = d.ApprovedAt, VoidReason = d.VoidReason, VoidedAt = d.VoidedAt,
        LinkedPaymentId = d.LinkedPaymentId, ActorUserId = d.ActorUserId, ActorName = d.ActorName, ActorRole = (int)d.ActorRole
    };
}

[Table("ChangeLogs")]
public sealed class ChangeLogRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    [Indexed] public string? RoomId { get; set; }
    public string? OrgId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public int Operation { get; set; }
    public string BeforeJson { get; set; } = string.Empty;
    public string AfterJson { get; set; } = string.Empty;
    public string ChangedFields { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public int ActorRole { get; set; }
    public string DeviceInfo { get; set; } = string.Empty;
    public string PrevHash { get; set; } = "GENESIS";
    public string RowHash { get; set; } = string.Empty;
    [Indexed] public long CreatedAt { get; set; }

    public ChangeLogEntry ToDomain() => new()
    {
        Id = Id, RoomId = RoomId, OrgId = OrgId, EntityType = EntityType, EntityId = EntityId,
        Operation = (ChangeOperation)Operation, BeforeJson = BeforeJson, AfterJson = AfterJson,
        ChangedFields = ChangedFields, Summary = Summary, ActorUserId = ActorUserId, ActorName = ActorName,
        ActorRole = (RoomRole)ActorRole, DeviceInfo = DeviceInfo, PrevHash = PrevHash, RowHash = RowHash, CreatedAt = CreatedAt
    };

    public static ChangeLogRow FromDomain(ChangeLogEntry c) => new()
    {
        Id = c.Id, RoomId = c.RoomId, OrgId = c.OrgId, EntityType = c.EntityType, EntityId = c.EntityId,
        Operation = (int)c.Operation, BeforeJson = c.BeforeJson, AfterJson = c.AfterJson,
        ChangedFields = c.ChangedFields, Summary = c.Summary, ActorUserId = c.ActorUserId, ActorName = c.ActorName,
        ActorRole = (int)c.ActorRole, DeviceInfo = c.DeviceInfo, PrevHash = c.PrevHash, RowHash = c.RowHash, CreatedAt = c.CreatedAt
    };
}

[Table("ReconciliationPeriods")]
public sealed class ReconciliationPeriodRow
{
    [PrimaryKey] public string Id { get; set; } = string.Empty;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public int SyncState { get; set; }
    public bool IsDeleted { get; set; }
    [Indexed] public string RoomId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public long PeriodStartTicks { get; set; }
    public long PeriodEndTicks { get; set; }
    public string OpeningBalance { get; set; } = "0";
    public string ExpectedIn { get; set; } = "0";
    public string ExpensesOut { get; set; } = "0";
    public string DisbursementsOut { get; set; } = "0";
    public string CountedCash { get; set; } = "0";
    public string Variance { get; set; } = "0";
    public string CarryForwardBalance { get; set; } = "0";
    public string ClosedByUserId { get; set; } = string.Empty;
    public string ClosedByName { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;

    public ReconciliationPeriod ToDomain() => new()
    {
        Id = Id, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, SyncState = (SyncState)SyncState, IsDeleted = IsDeleted,
        RoomId = RoomId, Label = Label, PeriodStartTicks = PeriodStartTicks, PeriodEndTicks = PeriodEndTicks,
        OpeningBalance = DecimalText.Decode(OpeningBalance), ExpectedIn = DecimalText.Decode(ExpectedIn),
        ExpensesOut = DecimalText.Decode(ExpensesOut), DisbursementsOut = DecimalText.Decode(DisbursementsOut),
        CountedCash = DecimalText.Decode(CountedCash), Variance = DecimalText.Decode(Variance),
        CarryForwardBalance = DecimalText.Decode(CarryForwardBalance), ClosedByUserId = ClosedByUserId,
        ClosedByName = ClosedByName, Notes = Notes
    };

    public static ReconciliationPeriodRow FromDomain(ReconciliationPeriod r) => new()
    {
        Id = r.Id, CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, SyncState = (int)r.SyncState, IsDeleted = r.IsDeleted,
        RoomId = r.RoomId, Label = r.Label, PeriodStartTicks = r.PeriodStartTicks, PeriodEndTicks = r.PeriodEndTicks,
        OpeningBalance = DecimalText.Encode(r.OpeningBalance), ExpectedIn = DecimalText.Encode(r.ExpectedIn),
        ExpensesOut = DecimalText.Encode(r.ExpensesOut), DisbursementsOut = DecimalText.Encode(r.DisbursementsOut),
        CountedCash = DecimalText.Encode(r.CountedCash), Variance = DecimalText.Encode(r.Variance),
        CarryForwardBalance = DecimalText.Encode(r.CarryForwardBalance), ClosedByUserId = r.ClosedByUserId,
        ClosedByName = r.ClosedByName, Notes = r.Notes
    };
}
