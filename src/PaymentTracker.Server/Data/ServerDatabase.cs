using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Server.Data;

public sealed class ServerDatabase
{
    private readonly string _connectionString;
    private readonly AdminSeedOptions _adminSeed;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public ServerDatabase(IOptions<ServerOptions> options, IOptions<AdminSeedOptions> adminSeed)
    {
        var dbPath = options.Value.DatabasePath;
        var fullPath = Path.IsPathRooted(dbPath) ? dbPath : Path.Combine(AppContext.BaseDirectory, dbPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        _adminSeed = adminSeed.Value;
    }

    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct);
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        await cmd.ExecuteNonQueryAsync(ct);
        return conn;
    }

    public async Task EnsureInitializedAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        await _initLock.WaitAsync(ct);
        try
        {
            if (_initialized) return;

            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct);

            await using (var pragma = conn.CreateCommand())
            {
                pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
                await pragma.ExecuteNonQueryAsync(ct);
            }

            await using (var ddl = conn.CreateCommand())
            {
                ddl.CommandText = """
                    CREATE TABLE IF NOT EXISTS ServerMeta (
                        Key TEXT PRIMARY KEY NOT NULL,
                        Value TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS Users (
                        Id TEXT PRIMARY KEY NOT NULL,
                        FullName TEXT NOT NULL,
                        Email TEXT NOT NULL UNIQUE,
                        PasswordHash TEXT NOT NULL,
                        PasswordSalt TEXT NOT NULL,
                        EmailVerified INTEGER NOT NULL DEFAULT 0,
                        VerificationCode TEXT NOT NULL DEFAULT '123456',
                        IsAdmin INTEGER NOT NULL DEFAULT 0,
                        IsSuspended INTEGER NOT NULL DEFAULT 0,
                        CreatedAt INTEGER NOT NULL,
                        UpdatedAt INTEGER NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS RefreshTokens (
                        TokenHash TEXT PRIMARY KEY NOT NULL,
                        UserId TEXT NOT NULL,
                        ExpiresAt INTEGER NOT NULL,
                        RevokedAt INTEGER NULL,
                        CreatedAt INTEGER NOT NULL,
                        FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
                    );

                    CREATE TABLE IF NOT EXISTS Rooms (
                        Id TEXT PRIMARY KEY NOT NULL,
                        RoomKey TEXT NOT NULL UNIQUE,
                        OwnerUserId TEXT NOT NULL,
                        SigningSecret TEXT NOT NULL,
                        IsLocked INTEGER NOT NULL DEFAULT 0,
                        IsArchived INTEGER NOT NULL DEFAULT 0,
                        IsDeleted INTEGER NOT NULL DEFAULT 0,
                        RoomJson TEXT NOT NULL,
                        CreatedAt INTEGER NOT NULL,
                        UpdatedAt INTEGER NOT NULL,
                        ServerSeq INTEGER NOT NULL DEFAULT 0
                    );

                    CREATE TABLE IF NOT EXISTS RoomMembers (
                        RoomId TEXT NOT NULL,
                        UserId TEXT NOT NULL,
                        Role INTEGER NOT NULL,
                        Status INTEGER NOT NULL,
                        IsDeleted INTEGER NOT NULL DEFAULT 0,
                        MemberJson TEXT NOT NULL,
                        JoinedAt INTEGER NOT NULL,
                        UpdatedAt INTEGER NOT NULL,
                        ServerSeq INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (RoomId, UserId)
                    );
                    CREATE INDEX IF NOT EXISTS IX_ServerRoomMembers_User ON RoomMembers(UserId);

                    CREATE TABLE IF NOT EXISTS RoomRecords (
                        RoomId TEXT NOT NULL,
                        EntityType TEXT NOT NULL,
                        EntityId TEXT NOT NULL,
                        IsVoided INTEGER NOT NULL DEFAULT 0,
                        IsDeleted INTEGER NOT NULL DEFAULT 0,
                        IdentityLockKey TEXT NULL,
                        PayloadJson TEXT NOT NULL,
                        UpdatedAt INTEGER NOT NULL,
                        ServerSeq INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (RoomId, EntityType, EntityId)
                    );
                    CREATE INDEX IF NOT EXISTS IX_ServerRoomRecords_Seq ON RoomRecords(RoomId, ServerSeq);

                    CREATE TABLE IF NOT EXISTS Entitlements (
                        Id TEXT PRIMARY KEY NOT NULL,
                        UserId TEXT NOT NULL,
                        RoomId TEXT NULL,
                        Scope TEXT NOT NULL,
                        Plan INTEGER NOT NULL,
                        HasRemoveAds INTEGER NOT NULL DEFAULT 0,
                        OrganizationName TEXT NULL,
                        Source INTEGER NOT NULL DEFAULT 0,
                        PurchaseTokenHash TEXT NULL UNIQUE,
                        Platform TEXT NULL,
                        ExpiresAt INTEGER NULL,
                        LastVerifiedAt INTEGER NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_ServerEntitlements_User ON Entitlements(UserId);

                    CREATE TABLE IF NOT EXISTS OrgLicenses (
                        Id TEXT PRIMARY KEY NOT NULL,
                        OrganizationName TEXT NOT NULL,
                        EmailDomain TEXT NOT NULL UNIQUE,
                        ContactEmail TEXT NOT NULL DEFAULT '',
                        MaxSeats INTEGER NOT NULL DEFAULT 100,
                        IsActive INTEGER NOT NULL DEFAULT 1,
                        ExpiresAt INTEGER NULL,
                        Notes TEXT NOT NULL DEFAULT '',
                        CreatedAt INTEGER NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS Orgs (
                        Id TEXT PRIMARY KEY NOT NULL,
                        Name TEXT NOT NULL,
                        Subtitle TEXT NOT NULL DEFAULT '',
                        LogoUrl TEXT NOT NULL DEFAULT '',
                        PrimaryColorHex TEXT NOT NULL DEFAULT '#047857',
                        LicenseStatus INTEGER NOT NULL DEFAULT 0,
                        Seats INTEGER NOT NULL DEFAULT 250,
                        SeatsUsed INTEGER NOT NULL DEFAULT 0,
                        EmailDomains TEXT NOT NULL DEFAULT '',
                        OwnerUserId TEXT NOT NULL DEFAULT '',
                        IdentityPolicyJson TEXT NULL,
                        CatalogJson TEXT NULL,
                        IsDeleted INTEGER NOT NULL DEFAULT 0,
                        CreatedAt INTEGER NOT NULL,
                        UpdatedAt INTEGER NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS OrgMembers (
                        Id TEXT PRIMARY KEY NOT NULL,
                        OrgId TEXT NOT NULL,
                        UserId TEXT NOT NULL,
                        UserName TEXT NOT NULL,
                        UserEmail TEXT NOT NULL,
                        Role INTEGER NOT NULL DEFAULT 2,
                        IsSuspended INTEGER NOT NULL DEFAULT 0,
                        ApprovedBy TEXT NULL,
                        ApprovedAt INTEGER NULL,
                        IsDeleted INTEGER NOT NULL DEFAULT 0,
                        CreatedAt INTEGER NOT NULL,
                        UpdatedAt INTEGER NOT NULL,
                        UNIQUE(OrgId, UserEmail)
                    );
                    CREATE INDEX IF NOT EXISTS IX_ServerOrgMembers_User ON OrgMembers(UserId, IsDeleted);

                    CREATE TABLE IF NOT EXISTS ChangeLogs (
                        Id TEXT PRIMARY KEY NOT NULL,
                        Seq INTEGER NOT NULL,
                        OrgId TEXT NULL,
                        RoomId TEXT NULL,
                        EntityType TEXT NOT NULL,
                        EntityId TEXT NOT NULL,
                        Operation TEXT NOT NULL,
                        BeforeJson TEXT NOT NULL DEFAULT '',
                        AfterJson TEXT NOT NULL DEFAULT '',
                        ChangedFields TEXT NOT NULL DEFAULT '',
                        ActorUserId TEXT NOT NULL DEFAULT '',
                        ActorName TEXT NOT NULL DEFAULT '',
                        ActorRole TEXT NOT NULL DEFAULT '',
                        Reason TEXT NULL,
                        PrevHash TEXT NOT NULL DEFAULT 'GENESIS',
                        RowHash TEXT NOT NULL DEFAULT '',
                        CreatedAt INTEGER NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_ServerChangeLogs_Org ON ChangeLogs(OrgId, CreatedAt);

                    CREATE TABLE IF NOT EXISTS AssistantVectors (
                        Id TEXT PRIMARY KEY NOT NULL,
                        OrgId TEXT NOT NULL DEFAULT '',
                        RoomId TEXT NOT NULL DEFAULT '',
                        SectionId TEXT NOT NULL DEFAULT '',
                        EntityType TEXT NOT NULL,
                        EntityId TEXT NOT NULL,
                        Label TEXT NOT NULL DEFAULT '',
                        ContentText TEXT NOT NULL,
                        VectorJson TEXT NOT NULL,
                        UpdatedAt INTEGER NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_AssistantVectors_Scope ON AssistantVectors(OrgId, RoomId, EntityType);

                    CREATE TABLE IF NOT EXISTS AssistantQueryLogs (
                        Id TEXT PRIMARY KEY NOT NULL,
                        OrgId TEXT NULL,
                        UserId TEXT NOT NULL,
                        RoomId TEXT NULL,
                        Question TEXT NOT NULL,
                        AnswerPreview TEXT NOT NULL,
                        RouteType TEXT NOT NULL,
                        RowsCited TEXT NOT NULL,
                        TokensIn INTEGER NOT NULL DEFAULT 0,
                        TokensOut INTEGER NOT NULL DEFAULT 0,
                        ModelId TEXT NOT NULL,
                        CreatedAt INTEGER NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_AssistantQueryLogs_User ON AssistantQueryLogs(UserId, CreatedAt);
                    CREATE INDEX IF NOT EXISTS IX_AssistantQueryLogs_Org ON AssistantQueryLogs(OrgId, CreatedAt);

                    CREATE TABLE IF NOT EXISTS OrgAssistantConfigs (
                        OrgId TEXT PRIMARY KEY NOT NULL,
                        AssistantEnabled INTEGER NOT NULL DEFAULT 1,
                        AllowedRoles TEXT NOT NULL DEFAULT 'Owner,Collector,Auditor,CoAdmin,PlatformAdmin',
                        ConsentAccepted INTEGER NOT NULL DEFAULT 0,
                        UpdatedAt INTEGER NOT NULL
                    );
                    """;
                await ddl.ExecuteNonQueryAsync(ct);
            }

            await SeedAdminUserAsync(conn, ct);
            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task SeedAdminUserAsync(SqliteConnection conn, CancellationToken ct)
    {
        var email = _adminSeed.Email.Trim().ToLowerInvariant();
        await using var check = conn.CreateCommand();
        check.CommandText = "SELECT COUNT(1) FROM Users WHERE Email = $email;";
        check.Parameters.AddWithValue("$email", email);
        var count = Convert.ToInt64(await check.ExecuteScalarAsync(ct));
        if (count > 0) return;

        var now = DateTime.UtcNow.Ticks;
        var salt = RoomSecurityService.GenerateSaltBase64();
        var hash = RoomSecurityService.HashPasswordPbkdf2(_adminSeed.Password, salt);

        await using var insert = conn.CreateCommand();
        insert.CommandText = """
            INSERT INTO Users (Id, FullName, Email, PasswordHash, PasswordSalt, EmailVerified, VerificationCode, IsAdmin, IsSuspended, CreatedAt, UpdatedAt)
            VALUES ($id, $name, $email, $hash, $salt, 1, '000000', 1, 0, $now, $now);
            """;
        insert.Parameters.AddWithValue("$id", "ADM-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant());
        insert.Parameters.AddWithValue("$name", _adminSeed.FullName.Trim());
        insert.Parameters.AddWithValue("$email", email);
        insert.Parameters.AddWithValue("$hash", hash);
        insert.Parameters.AddWithValue("$salt", salt);
        insert.Parameters.AddWithValue("$now", now);
        await insert.ExecuteNonQueryAsync(ct);
    }

    public static async Task<long> NextServerSeqAsync(SqliteConnection conn, SqliteTransaction tx, CancellationToken ct = default)
    {
        await using var upsert = conn.CreateCommand();
        upsert.Transaction = tx;
        upsert.CommandText = """
            INSERT INTO ServerMeta (Key, Value) VALUES ('seq', '1')
            ON CONFLICT(Key) DO UPDATE SET Value = CAST(CAST(Value AS INTEGER) + 1 AS TEXT)
            RETURNING CAST(Value AS INTEGER);
            """;
        var res = await upsert.ExecuteScalarAsync(ct);
        return Convert.ToInt64(res);
    }
}
