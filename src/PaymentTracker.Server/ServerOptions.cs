namespace PaymentTracker.Server;

public sealed class ServerOptions
{
    public string DatabasePath { get; set; } = "App_Data/paymenttracker_server.db";
    public string MediaRootPath { get; set; } = "App_Data/uploads";
    public string JwtSigningSecret { get; set; } = string.Empty;
    public string JwtIssuer { get; set; } = "PaymentTracker.Server";
    public string JwtAudience { get; set; } = "PaymentTracker.Clients";
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 30;
    public bool AllowSandboxBillingTokens { get; set; } = true;
}

public sealed class AdminSeedOptions
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FullName { get; set; } = "System Administrator";
}
