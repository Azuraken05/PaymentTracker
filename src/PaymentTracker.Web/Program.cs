using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using PaymentTracker.Data.Database;
using PaymentTracker.Data.Services;
using PaymentTracker.Data.Sync;
using PaymentTracker.Web.Components;
using PaymentTracker.Web.Services;

var builder = WebApplication.CreateBuilder(args);
DotEnvLoader.LoadFromAppOrRepoRoot();
if (!builder.Environment.IsDevelopment())
{
    Microsoft.AspNetCore.Hosting.StaticWebAssets.StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);
}

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PaymentTrackerWeb");
Directory.CreateDirectory(dataDir);

builder.Services.AddSingleton(new CloudOptions
{
    PreferredMode = CloudBackendMode.Simulated,
    FirebaseApiKey = DotEnvLoader.Get("FIREBASE_API_KEY"),
    FirebaseProjectId = DotEnvLoader.Get("FIREBASE_PROJECT_ID"),
    FirebaseAuthDomain = DotEnvLoader.Get("FIREBASE_AUTH_DOMAIN"),
    CloudinaryCloudName = DotEnvLoader.Get("CLOUDINARY_CLOUD_NAME"),
    CloudinaryUploadPreset = DotEnvLoader.Get("CLOUDINARY_UPLOAD_PRESET"),
    CloudinaryFolder = DotEnvLoader.Get("CLOUDINARY_FOLDER", "payment_tracker/proofs")
});
builder.Services.AddSingleton(new MonetizationOptions());

builder.Services.AddScoped<ISecretStore, WebSecretStore>();
builder.Services.AddScoped<ISessionService, WebSessionService>();
builder.Services.AddScoped<ISyncCursorStore, WebSyncCursorStore>();
builder.Services.AddSingleton<IDeviceInfoService, WebDeviceInfoService>();
builder.Services.AddSingleton<IQrScanner, WebQrScanner>();
builder.Services.AddSingleton<ILocalWorkspaceStore>(_ => new SqliteWorkspaceStore(Path.Combine(dataDir, "web_ledger.db")));
builder.Services.AddSingleton<IFeatureGate, FeatureGate>();

builder.Services.AddHttpClient<HttpCloudApi>();
builder.Services.AddHttpClient<HttpAssistantClient>();
builder.Services.AddScoped<IAssistantClient>(sp => sp.GetRequiredService<HttpAssistantClient>());
builder.Services.AddHttpClient<FirebaseCloudinaryCloudApi>();
builder.Services.AddSingleton<SimulatedRealtimeBus>();
builder.Services.AddSingleton<SignalRRoomRealtimeClient>();
builder.Services.AddScoped<SimulatedCloudApi>(sp => new SimulatedCloudApi(
    Path.Combine(dataDir, "web_sim_cloud.db"),
    sp.GetRequiredService<ISessionService>(),
    sp.GetRequiredService<SimulatedRealtimeBus>()));
builder.Services.AddScoped<IRoomRealtimeClient, RoomRealtimeRouter>();
builder.Services.AddScoped<ICloudApi, CloudApiRouter>();

builder.Services.AddScoped<LedgerWorkspaceService>();
builder.Services.AddScoped<JsonBackupService>();
builder.Services.AddScoped<SyncEngine>();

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
