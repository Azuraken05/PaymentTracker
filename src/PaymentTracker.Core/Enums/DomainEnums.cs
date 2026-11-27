namespace PaymentTracker.Core.Enums;

public enum AccountMode
{
    Guest = 0,
    Cloud = 1
}

public enum SyncState
{
    LocalOnly = 0,
    Pending = 1,
    Synced = 2,
    Conflict = 3
}

public enum RoomRole
{
    Owner = 0,
    Collector = 1,
    Auditor = 2
}

public enum MemberStatus
{
    Active = 0,
    PendingApproval = 1,
    Banned = 2
}

public enum PaymentStatus
{
    Paid = 0,
    Partial = 1,
    Voided = 2
}

public enum ExpenseStatus
{
    Active = 0,
    Voided = 1
}

public enum ExpenseCategory
{
    Supplies = 0,
    Printing = 1,
    FoodAndDrinks = 2,
    Transportation = 3,
    VenueEquipment = 4,
    Other = 5
}

public enum TurnoverStatus
{
    Submitted = 0,
    Confirmed = 1,
    Disputed = 2,
    ClosedDaySnapshot = 3
}

public enum PlanTier
{
    Free = 0,
    RoomPro = 1,
    ProMonthly = 2,
    OrgLicense = 3
}

public enum EntitlementSource
{
    Store = 0,
    OrgLicense = 1,
    Promo = 2
}

public enum Feature
{
    CloudSync = 0,
    CreateCloudRoom = 1,
    InviteMember = 2,
    ExcelExport = 3,
    CustomReceiptBranding = 4,
    CashTurnoverApproval = 5,
    ProTheme = 6,
    RemoveAds = 7
}

public enum ThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2
}

public enum ThemePaletteId
{
    LedgerNavy = 0,
    CampusMaroon = 1,
    OceanTeal = 2,
    ForestSage = 3,
    SunsetAmber = 4,
    RoyalViolet = 5,
    CustomAccent = 6
}

public enum QrVerificationVerdict
{
    AuthenticAndValid = 0,
    AuthenticButVoided = 1,
    UnverifiedOrTampered = 2
}

public enum SyncOperation
{
    Upsert = 0,
    Delete = 1,
    Void = 2,
    AppendAudit = 3
}
