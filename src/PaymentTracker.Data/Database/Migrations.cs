using SQLite;

namespace PaymentTracker.Data.Database;

public interface IMigration
{
    int Version { get; }
    void Apply(SQLiteConnection db);
}

public static class DatabaseMigrationRunner
{
    public static readonly IReadOnlyList<IMigration> Migrations =
    [
        new Migration_001_Initial(),
        new Migration_002_CashTurnoversAndOutbox()
    ];

    public static int LatestVersion => Migrations[^1].Version;

    public static void MigrateToLatest(SQLiteConnection db)
    {
        var currentVersion = db.ExecuteScalar<int>("PRAGMA user_version;");
        foreach (var migration in Migrations.OrderBy(m => m.Version))
        {
            if (migration.Version <= currentVersion)
            {
                continue;
            }

            db.RunInTransaction(() =>
            {
                migration.Apply(db);
                db.Execute($"PRAGMA user_version = {migration.Version};");
            });
            currentVersion = migration.Version;
        }
    }

    internal static void AddColumnIfMissing(SQLiteConnection db, string table, string column, string sqlTypeAndDefault)
    {
        var cols = db.Query<TableInfoRow>($"PRAGMA table_info(\"{table}\");");
        if (cols.Any(c => string.Equals(c.name, column, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }
        db.Execute($"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {sqlTypeAndDefault};");
    }

    private sealed class TableInfoRow
    {
        public string name { get; set; } = string.Empty;
    }
}

public sealed class Migration_001_Initial : IMigration
{
    public int Version => 1;

    public void Apply(SQLiteConnection db)
    {
        db.Execute("""
            CREATE TABLE IF NOT EXISTS "Rooms" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "Name" TEXT NOT NULL,
                "OrganizationSubtitle" TEXT NOT NULL DEFAULT '',
                "RoomKey" TEXT NOT NULL,
                "PasswordHash" TEXT NOT NULL DEFAULT '',
                "PasswordSalt" TEXT NOT NULL DEFAULT '',
                "OwnerUserId" TEXT NOT NULL DEFAULT '',
                "OwnerName" TEXT NOT NULL DEFAULT '',
                "IsLocked" INTEGER NOT NULL DEFAULT 0,
                "RequireApproval" INTEGER NOT NULL DEFAULT 1,
                "KeyExpiresAt" INTEGER NULL,
                "IsArchived" INTEGER NOT NULL DEFAULT 0,
                "ReceiptPrefix" TEXT NOT NULL DEFAULT 'RCP',
                "ReceiptFooterNote" TEXT NOT NULL DEFAULT '',
                "EnabledPaymentModes" TEXT NOT NULL DEFAULT 'Cash,GCash,Maya,GoTyme,Bank Transfer,Other Online',
                "RequireProofPhotoForOnline" INTEGER NOT NULL DEFAULT 0,
                "DefaultJoinRole" INTEGER NOT NULL DEFAULT 1,
                "IsLocalWorkspace" INTEGER NOT NULL DEFAULT 0
            );
            """);
        db.Execute("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Rooms_RoomKey\" ON \"Rooms\" (\"RoomKey\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "RoomMembers" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "RoomId" TEXT NOT NULL,
                "UserId" TEXT NOT NULL,
                "UserName" TEXT NOT NULL,
                "UserEmail" TEXT NOT NULL DEFAULT '',
                "Role" INTEGER NOT NULL DEFAULT 1,
                "Status" INTEGER NOT NULL DEFAULT 0,
                "DeviceInfo" TEXT NOT NULL DEFAULT '',
                "JoinedAt" INTEGER NOT NULL
            );
            """);
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_RoomMembers_RoomId\" ON \"RoomMembers\" (\"RoomId\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "Sections" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "RoomId" TEXT NOT NULL,
                "ParentSectionId" TEXT NULL,
                "Name" TEXT NOT NULL,
                "Description" TEXT NOT NULL DEFAULT '',
                "TargetFeeAmount" TEXT NOT NULL DEFAULT '0',
                "MergeGrossToParent" INTEGER NOT NULL DEFAULT 0
            );
            """);
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_Sections_RoomId\" ON \"Sections\" (\"RoomId\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "Payments" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "RoomId" TEXT NOT NULL,
                "SectionId" TEXT NOT NULL,
                "SectionName" TEXT NOT NULL DEFAULT '',
                "ReceiptNo" TEXT NOT NULL,
                "FirstName" TEXT NOT NULL,
                "LastName" TEXT NOT NULL,
                "StudentNumber" TEXT NULL,
                "StudentIdentityKey" TEXT NOT NULL DEFAULT '',
                "Purpose" TEXT NOT NULL DEFAULT '',
                "Amount" TEXT NOT NULL DEFAULT '0',
                "AmountDue" TEXT NOT NULL DEFAULT '0',
                "RemainingBalance" TEXT NOT NULL DEFAULT '0',
                "PaymentMode" TEXT NOT NULL DEFAULT 'Cash',
                "ReferenceNumber" TEXT NULL,
                "LocalProofPath" TEXT NULL,
                "RemoteProofUrl" TEXT NULL,
                "Status" INTEGER NOT NULL DEFAULT 0,
                "VoidReason" TEXT NULL,
                "VoidedAt" INTEGER NULL,
                "DuplicateOverrideReason" TEXT NULL,
                "Signature" TEXT NOT NULL DEFAULT '',
                "LastEditedByName" TEXT NULL,
                "LastEditedAt" INTEGER NULL,
                "ActorUserId" TEXT NOT NULL DEFAULT '',
                "ActorName" TEXT NOT NULL DEFAULT '',
                "ActorRole" INTEGER NOT NULL DEFAULT 0
            );
            """);
        db.Execute("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Payments_ReceiptNo\" ON \"Payments\" (\"ReceiptNo\");");
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_Payments_SectionId\" ON \"Payments\" (\"SectionId\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "Expenses" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "RoomId" TEXT NOT NULL,
                "SectionId" TEXT NOT NULL,
                "SectionName" TEXT NOT NULL DEFAULT '',
                "Title" TEXT NOT NULL,
                "Amount" TEXT NOT NULL DEFAULT '0',
                "Category" INTEGER NOT NULL DEFAULT 5,
                "Notes" TEXT NOT NULL DEFAULT '',
                "LocalProofPath" TEXT NULL,
                "RemoteProofUrl" TEXT NULL,
                "Status" INTEGER NOT NULL DEFAULT 0,
                "VoidReason" TEXT NULL,
                "VoidedAt" INTEGER NULL,
                "ActorUserId" TEXT NOT NULL DEFAULT '',
                "ActorName" TEXT NOT NULL DEFAULT '',
                "ActorRole" INTEGER NOT NULL DEFAULT 0
            );
            """);
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_Expenses_SectionId\" ON \"Expenses\" (\"SectionId\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "RosterStudents" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "RoomId" TEXT NOT NULL,
                "SectionId" TEXT NOT NULL,
                "FirstName" TEXT NOT NULL,
                "LastName" TEXT NOT NULL,
                "StudentNumber" TEXT NULL
            );
            """);
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_RosterStudents_SectionId\" ON \"RosterStudents\" (\"SectionId\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "AuditLogs" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "RoomId" TEXT NOT NULL,
                "SectionId" TEXT NULL,
                "SectionName" TEXT NULL,
                "ReceiptNo" TEXT NULL,
                "ActionType" TEXT NOT NULL,
                "Details" TEXT NOT NULL DEFAULT '',
                "ActorUserId" TEXT NOT NULL DEFAULT '',
                "ActorName" TEXT NOT NULL DEFAULT '',
                "ActorRole" INTEGER NOT NULL DEFAULT 0,
                "DeviceInfo" TEXT NOT NULL DEFAULT ''
            );
            """);
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_AuditLogs_RoomId\" ON \"AuditLogs\" (\"RoomId\");");
    }
}

public sealed class Migration_002_CashTurnoversAndOutbox : IMigration
{
    public int Version => 2;

    public void Apply(SQLiteConnection db)
    {
        DatabaseMigrationRunner.AddColumnIfMissing(db, "Sections", "DueDate", "INTEGER NULL");
        DatabaseMigrationRunner.AddColumnIfMissing(db, "Payments", "TurnoverId", "TEXT NULL");
        DatabaseMigrationRunner.AddColumnIfMissing(db, "Expenses", "PaidFromCash", "INTEGER NOT NULL DEFAULT 1");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "CashTurnovers" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "UpdatedAt" INTEGER NOT NULL,
                "SyncState" INTEGER NOT NULL DEFAULT 0,
                "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                "RoomId" TEXT NOT NULL,
                "SlipNo" TEXT NOT NULL,
                "CollectorId" TEXT NOT NULL,
                "CollectorName" TEXT NOT NULL,
                "OwnerId" TEXT NOT NULL DEFAULT '',
                "OwnerName" TEXT NOT NULL DEFAULT '',
                "ExpectedAmount" TEXT NOT NULL DEFAULT '0',
                "CountedAmount" TEXT NOT NULL DEFAULT '0',
                "OwnerCountedAmount" TEXT NULL,
                "Variance" TEXT NOT NULL DEFAULT '0',
                "DenominationsJson" TEXT NOT NULL DEFAULT '{}',
                "PaymentIdsJson" TEXT NOT NULL DEFAULT '[]',
                "Note" TEXT NOT NULL DEFAULT '',
                "OwnerResponseNote" TEXT NULL,
                "DisputeReason" TEXT NULL,
                "Status" INTEGER NOT NULL DEFAULT 0,
                "Signature" TEXT NOT NULL DEFAULT '',
                "ConfirmedAt" INTEGER NULL
            );
            """);
        db.Execute("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_CashTurnovers_SlipNo\" ON \"CashTurnovers\" (\"SlipNo\");");
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_CashTurnovers_RoomId\" ON \"CashTurnovers\" (\"RoomId\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "SyncOutbox" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "RoomId" TEXT NOT NULL,
                "EntityType" TEXT NOT NULL,
                "EntityId" TEXT NOT NULL,
                "Operation" INTEGER NOT NULL DEFAULT 0,
                "PayloadJson" TEXT NOT NULL DEFAULT '',
                "Attempts" INTEGER NOT NULL DEFAULT 0,
                "LastError" TEXT NULL,
                "NextAttemptAt" INTEGER NOT NULL DEFAULT 0,
                "CreatedAt" INTEGER NOT NULL DEFAULT 0
            );
            """);
        db.Execute("CREATE INDEX IF NOT EXISTS \"IX_SyncOutbox_RoomId\" ON \"SyncOutbox\" (\"RoomId\");");

        db.Execute("""
            CREATE TABLE IF NOT EXISTS "Entitlements" (
                "Id" TEXT PRIMARY KEY NOT NULL,
                "Scope" TEXT NOT NULL DEFAULT 'User',
                "Plan" INTEGER NOT NULL DEFAULT 0,
                "HasRemoveAds" INTEGER NOT NULL DEFAULT 0,
                "OrganizationName" TEXT NULL,
                "Source" INTEGER NOT NULL DEFAULT 0,
                "ExpiresAt" INTEGER NULL,
                "LastVerifiedAt" INTEGER NOT NULL DEFAULT 0
            );
            """);
    }
}
