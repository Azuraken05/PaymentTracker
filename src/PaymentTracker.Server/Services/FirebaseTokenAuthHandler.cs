using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Server.Services;

public sealed class FirebaseTokenAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private sealed record CachedFirebaseIdentity(ClaimsPrincipal Principal, DateTime ExpiresUtc);

    private static readonly ConcurrentDictionary<string, CachedFirebaseIdentity> TokenCache = new(StringComparer.Ordinal);
    private readonly IHttpClientFactory _httpFactory;

    public FirebaseTokenAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IHttpClientFactory httpFactory)
        : base(options, logger, encoder)
    {
        _httpFactory = httpFactory;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authHeader = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = authHeader["Bearer ".Length..].Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return AuthenticateResult.NoResult();
        }

        var cacheKey = RoomSecurityService.Sha256Hex(token);
        if (TokenCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresUtc > DateTime.UtcNow)
        {
            return AuthenticateResult.Success(new AuthenticationTicket(cached.Principal, Scheme.Name));
        }

        var apiKey = DotEnvLoader.Get("FIREBASE_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return AuthenticateResult.Fail("Firebase API key is not configured on server.");
        }

        try
        {
            var client = _httpFactory.CreateClient();
            using var resp = await client.PostAsJsonAsync(
                $"https://identitytoolkit.googleapis.com/v1/accounts:lookup?key={Uri.EscapeDataString(apiKey)}",
                new { idToken = token },
                Context.RequestAborted);
            if (!resp.IsSuccessStatusCode)
            {
                return AuthenticateResult.Fail("Invalid Firebase ID token.");
            }

            var raw = await resp.Content.ReadAsStringAsync(Context.RequestAborted);
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("users", out var users) || users.GetArrayLength() == 0)
            {
                return AuthenticateResult.Fail("Firebase user not found.");
            }

            var u = users[0];
            if (u.TryGetProperty("disabled", out var dis) && dis.GetBoolean())
            {
                return AuthenticateResult.Fail("Firebase account is disabled.");
            }

            var uid = u.GetProperty("localId").GetString() ?? string.Empty;
            var email = u.TryGetProperty("email", out var em) ? (em.GetString() ?? string.Empty) : string.Empty;
            var displayName = u.TryGetProperty("displayName", out var dn) ? (dn.GetString() ?? email) : email;
            if (string.IsNullOrWhiteSpace(uid))
            {
                return AuthenticateResult.Fail("Firebase user id missing.");
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, uid),
                new(JwtRegisteredClaimNames.Sub, uid),
                new(ClaimTypes.Email, email),
                new(JwtRegisteredClaimNames.Email, email),
                new(ClaimTypes.Name, string.IsNullOrWhiteSpace(displayName) ? "User" : displayName),
                new("firebase_id_token", token)
            };

            var platformEmails = DotEnvLoader.Get("PLATFORM_ADMIN_EMAILS")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!string.IsNullOrWhiteSpace(email) &&
                platformEmails.Any(e => string.Equals(e, email, StringComparison.OrdinalIgnoreCase)))
            {
                claims.Add(new Claim(ClaimTypes.Role, AdminTierPolicy.PlatformAdminRole));
                claims.Add(new Claim(AdminTierPolicy.RoleClaimType, AdminTierPolicy.PlatformAdminRole));
            }

            var identity = new ClaimsIdentity(claims, Scheme.Name);
            var principal = new ClaimsPrincipal(identity);
            TokenCache[cacheKey] = new CachedFirebaseIdentity(principal, DateTime.UtcNow.AddMinutes(5));
            return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
        }
        catch (Exception ex)
        {
            return AuthenticateResult.Fail(ex);
        }
    }

    public static bool LooksLikeFirebaseToken(string? authHeader)
    {
        if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;
        var token = authHeader["Bearer ".Length..].Trim();
        try
        {
            var handler = new JwtSecurityTokenHandler();
            if (!handler.CanReadToken(token)) return false;
            var jwt = handler.ReadJwtToken(token);
            return jwt.Issuer.StartsWith("https://securetoken.google.com/", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
