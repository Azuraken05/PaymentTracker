using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Server.Services;

public sealed record AuthenticatedUserRecord(
    string Id,
    string FullName,
    string Email,
    bool EmailVerified,
    bool IsAdmin,
    bool IsSuspended);

public sealed class JwtTokenService
{
    private readonly ServerOptions _options;
    private readonly SymmetricSecurityKey _signingKey;

    public JwtTokenService(IOptions<ServerOptions> options)
    {
        _options = options.Value;
        var keyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(_options.JwtSigningSecret));
        _signingKey = new SymmetricSecurityKey(keyBytes);
    }

    public SymmetricSecurityKey SigningKey => _signingKey;

    public (string AccessToken, string RefreshToken, long RefreshExpiresAtTicks) IssueTokens(AuthenticatedUserRecord user)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.IsAdmin ? "Admin" : "User")
        };

        var creds = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _options.JwtIssuer,
            audience: _options.JwtAudience,
            claims: claims,
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(_options.AccessTokenMinutes),
            signingCredentials: creds);

        var accessToken = new JwtSecurityTokenHandler().WriteToken(token);
        Span<byte> refreshBytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(refreshBytes);
        var refreshToken = Convert.ToBase64String(refreshBytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var refreshExpiry = now.AddDays(_options.RefreshTokenDays).Ticks;
        return (accessToken, refreshToken, refreshExpiry);
    }

    public static string HashRefreshToken(string refreshToken) =>
        RoomSecurityService.Sha256Hex(refreshToken);

    public static string? GetUserId(ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimTypes.NameIdentifier) ??
        principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
}
