using PaymentTracker.AdminWeb.Components;
using PaymentTracker.AdminWeb.Services;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using PaymentTracker.Data.Database;
using PaymentTracker.Data.Services;
using PaymentTracker.Data.Sync;

var builder = WebApplication.CreateBuilder(args);
DotEnvLoader.LoadFromAppOrRepoRoot();
if (!builder.Environment.IsDevelopment())
{
    Microsoft.AspNetCore.Hosting.StaticWebAssets.StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);
}

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PaymentTrackerAdminWeb");
Directory.CreateDirectory(dataDir);

builder.Services.AddSingleton(new CloudOptions
{
    PreferredMode = CloudBackendMode.Simulated,
    FirebaseApiKey = DotEnvLoader.Get("FIREBASE_API_KEY"),
    FirebaseProjectId = DotEnvLoader.Get("FIREBASE_PROJECT_ID"),
    FirebaseAuthDomain = DotEnvLoader.Get("FIREBASE_AUTH_DOMAIN")
});
builder.Services.AddSingleton(new MonetizationOptions());

builder.Services.AddScoped<ISecretStore, AdminSecretStore>();
builder.Services.AddScoped<AdminSessionService>();
builder.Services.AddScoped<ISessionService>(sp => sp.GetRequiredService<AdminSessionService>());
builder.Services.AddScoped<ISyncCursorStore, AdminSyncCursorStore>();
builder.Services.AddSingleton<IDeviceInfoService, AdminDeviceInfoService>();
builder.Services.AddSingleton<ILocalWorkspaceStore>(_ => new SqliteWorkspaceStore(Path.Combine(dataDir, "admin_ledger.db")));
builder.Services.AddSingleton<IFeatureGate, FeatureGate>();

builder.Services.AddHttpClient<HttpCloudApi>();
builder.Services.AddHttpClient<HttpAssistantClient>();
builder.Services.AddScoped<IAssistantClient>(sp => sp.GetRequiredService<HttpAssistantClient>());
builder.Services.AddHttpClient<FirebaseCloudinaryCloudApi>();
builder.Services.AddSingleton<SimulatedRealtimeBus>();
builder.Services.AddSingleton<SignalRRoomRealtimeClient>();
builder.Services.AddScoped<SimulatedCloudApi>(sp => new SimulatedCloudApi(
    Path.Combine(dataDir, "admin_sim_cloud.db"),
    sp.GetRequiredService<ISessionService>(),
    sp.GetRequiredService<SimulatedRealtimeBus>()));
builder.Services.AddScoped<IRoomRealtimeClient, RoomRealtimeRouter>();
builder.Services.AddScoped<ICloudApi, CloudApiRouter>();

builder.Services.AddScoped<LedgerWorkspaceService>();
builder.Services.AddScoped<JsonBackupService>();
builder.Services.AddScoped<SyncEngine>();
builder.Services.AddScoped<AdminOrgCoordinator>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.MapStaticAssets();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
