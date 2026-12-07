using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using PaymentTracker.Core.Services;
using PaymentTracker.Server;
using PaymentTracker.Server.Data;
using PaymentTracker.Server.Endpoints;
using PaymentTracker.Server.Hubs;
using PaymentTracker.Server.Services;

var builder = WebApplication.CreateBuilder(args);
DotEnvLoader.LoadFromAppOrRepoRoot();

builder.Services.Configure<ServerOptions>(builder.Configuration.GetSection("ServerOptions"));
builder.Services.PostConfigure<ServerOptions>(opts =>
{
    var envSecret = DotEnvLoader.Get("SERVER_JWT_SIGNING_SECRET");
    if (string.IsNullOrWhiteSpace(opts.JwtSigningSecret) && !string.IsNullOrWhiteSpace(envSecret))
        opts.JwtSigningSecret = envSecret;
});
builder.Services.Configure<AdminSeedOptions>(builder.Configuration.GetSection("AdminSeed"));
builder.Services.PostConfigure<AdminSeedOptions>(opts =>
{
    var envEmail = DotEnvLoader.Get("SERVER_ADMIN_EMAIL");
    var envPw = DotEnvLoader.Get("SERVER_ADMIN_PASSWORD");
    if (string.IsNullOrWhiteSpace(opts.Email) && !string.IsNullOrWhiteSpace(envEmail)) opts.Email = envEmail;
    if (string.IsNullOrWhiteSpace(opts.Password) && !string.IsNullOrWhiteSpace(envPw)) opts.Password = envPw;
});
builder.Services.Configure<AssistantOptions>(builder.Configuration.GetSection("AssistantOptions"));
builder.Services.PostConfigure<AssistantOptions>(opts =>
{
    var groqKey = DotEnvLoader.Get("GROQ_API_KEY");
    var geminiKey = DotEnvLoader.Get("GEMINI_API_KEY");
    if (string.IsNullOrWhiteSpace(opts.Groq.ApiKey) && !string.IsNullOrWhiteSpace(groqKey)) opts.Groq.ApiKey = groqKey;
    if (string.IsNullOrWhiteSpace(opts.Gemini.ApiKey) && !string.IsNullOrWhiteSpace(geminiKey)) opts.Gemini.ApiKey = geminiKey;
});

builder.Services.AddHttpClient<GroqLlmProvider>();
builder.Services.AddHttpClient<GeminiEmbeddingProvider>();
builder.Services.AddSingleton<ILlmProvider>(sp => sp.GetRequiredService<GroqLlmProvider>());
builder.Services.AddSingleton<IEmbeddingProvider>(sp => sp.GetRequiredService<GeminiEmbeddingProvider>());
builder.Services.AddSingleton<LedgerVectorIndexer>();
builder.Services.AddSingleton<LedgerAssistantService>();

builder.Services.AddSingleton<ServerDatabase>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<SignedMediaService>();
builder.Services.AddSingleton<StoreBillingValidator>();
builder.Services.AddSingleton<MonetizationOptions>();
builder.Services.AddSingleton<IFeatureGate, FeatureGate>();

builder.Services.AddSignalR();
builder.Services.AddCors(opts =>
{
    opts.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

builder.Services.AddAuthentication(opts =>
{
    opts.DefaultScheme = "DualAuth";
    opts.DefaultChallengeScheme = "DualAuth";
})
.AddPolicyScheme("DualAuth", "JWT or Firebase ID Token", opts =>
{
    opts.ForwardDefaultSelector = ctx =>
        FirebaseTokenAuthHandler.LooksLikeFirebaseToken(ctx.Request.Headers.Authorization.ToString())
            ? "Firebase"
            : JwtBearerDefaults.AuthenticationScheme;
})
.AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, FirebaseTokenAuthHandler>("Firebase", _ => { })
.AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<JwtTokenService, Microsoft.Extensions.Options.IOptions<ServerOptions>>((options, jwt, serverOpts) =>
    {
        var cfg = serverOpts.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = cfg.JwtIssuer,
            ValidateAudience = true,
            ValidAudience = cfg.JwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwt.SigningKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/rooms"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(opts =>
{
    opts.AddPolicy(AdminTierPolicy.PlatformAdminPolicy, p =>
        p.RequireAssertion(ctx =>
            ctx.User.HasClaim(AdminTierPolicy.RoleClaimType, AdminTierPolicy.PlatformAdminRole) ||
            ctx.User.HasClaim(System.Security.Claims.ClaimTypes.Role, AdminTierPolicy.PlatformAdminRole)));
    opts.AddPolicy(AdminTierPolicy.CoAdminPolicy, p =>
        p.RequireAssertion(ctx =>
            (ctx.User.HasClaim(AdminTierPolicy.RoleClaimType, AdminTierPolicy.CoAdminRole) ||
             ctx.User.HasClaim(System.Security.Claims.ClaimTypes.Role, AdminTierPolicy.CoAdminRole)) &&
            !string.IsNullOrWhiteSpace(ctx.User.FindFirst(AdminTierPolicy.OrgIdClaimType)?.Value)));
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ServerDatabase>();
    await db.EnsureInitializedAsync();
}

app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

app.MapClientEndpoints();
app.MapAdminEndpoints();
app.MapAssistantEndpoints();
app.MapHub<RoomsHub>("/hubs/rooms");
app.MapFallbackToFile("/admin/{**slug}", "index.html");

app.Run();

public partial class Program { }
