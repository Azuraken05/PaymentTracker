using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using PaymentTracker.Server.Data;
using Xunit;

namespace PaymentTracker.Server.Tests;

internal sealed class FakeLlmProvider : ILlmProvider
{
    public bool SimulateRateLimit { get; set; }
    public string LastSystemPrompt { get; private set; } = string.Empty;
    public string LastUserPrompt { get; private set; } = string.Empty;

    public Task<LlmCompletionResult> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        LlmCompletionOptions options,
        CancellationToken ct = default)
    {
        if (SimulateRateLimit)
        {
            throw new ProviderRateLimitException("Simulated 429 busy");
        }
        LastSystemPrompt = systemPrompt;
        LastUserPrompt = userPrompt;
        var summaryLine = userPrompt.Split('\n').FirstOrDefault(l => l.Contains("Gross Collected")) ?? "Exact totals supplied.";
        return Task.FromResult(new LlmCompletionResult($"Grounded Answer -> {summaryLine}", 120, 45, options.Model));
    }
}

internal sealed class FakeEmbeddingProvider : IEmbeddingProvider
{
    public Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        var vec = new float[8];
        foreach (var ch in text)
        {
            vec[ch % 8] += 1f;
        }
        return Task.FromResult(vec);
    }
}

public sealed class AssistantRagIntegrationTests
{
    [Fact]
    public async Task LedgerAssistant_EnforcesDeterministicTotalsTenantIsolationKillSwitchQuotaAndAudits()
    {
        var fakeLlm = new FakeLlmProvider();
        var fakeEmbedder = new FakeEmbeddingProvider();

        using var baseFactory = new ServerTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AssistantOptions:FreeMonthlyQueries"] = "2",
                    ["AssistantOptions:ProMonthlyQueries"] = "10",
                    ["AssistantOptions:CacheTtlSeconds"] = "0"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ILlmProvider>();
                services.RemoveAll<IEmbeddingProvider>();
                services.AddSingleton<ILlmProvider>(fakeLlm);
                services.AddSingleton<IEmbeddingProvider>(fakeEmbedder);
            });
        });

        // Wait until first request initializes ServerDatabase & seeds admin
        var platClient = factory.CreateClient();
        var platLoginResp = await platClient.PostAsJsonAsync("/api/admin/login", new { Email = "admin@paymenttracker.local", Password = "AdminPass2026!" });
        platLoginResp.EnsureSuccessStatusCode();
        var platToken = JsonDocument.Parse(await platLoginResp.Content.ReadAsStringAsync()).RootElement.GetProperty("accessToken").GetString()!;
        platClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", platToken);

        // Create Org A and Org B
        (await platClient.PostAsJsonAsync("/api/admin/platform/orgs", new { Id = "org-a", Name = "Props Org", Subtitle = "Props", Seats = 50, EmailDomains = "props.edu.ph" })).EnsureSuccessStatusCode();
        (await platClient.PostAsJsonAsync("/api/admin/platform/orgs", new { Id = "org-b", Name = "Other Org", Subtitle = "Other", Seats = 50, EmailDomains = "other.edu.ph" })).EnsureSuccessStatusCode();

        // Register Owner/Co-Admin in Org A and User in Org B
        var options = new CloudOptions { BaseUrl = factory.Server.BaseAddress.ToString() };
        var aHttp = factory.CreateClient();
        var aSession = new TestSession();
        var aCloud = new HttpCloudApi(aHttp, aSession, options);
        var aReg = await aCloud.RegisterAsync("Alice Props", "alice@props.edu.ph", "AlicePass1!");
        Assert.True(aReg.Success);
        await aSession.SetCloudSessionAsync(aReg);
        Assert.True(await aCloud.VerifyEmailAsync("alice@props.edu.ph", "123456"));

        (await platClient.PostAsJsonAsync("/api/admin/platform/orgs/org-a/assign-coadmin", new { Email = "alice@props.edu.ph", FullName = "Alice Props" })).EnsureSuccessStatusCode();
        // Set org-a license to Suspended/Free so Alice's Free user quota (2) can be tested directly, OR keep org-a Free:
        // Wait: Orgs created via POST default to Active org license! Let's suspend org-a's org-wide Pro license or test Org vs Free!
        // Actually let's also register a Free standalone user in Org B (no org license) AND give Org A an explicit room:
        var aLogin = await aCloud.LoginAsync("alice@props.edu.ph", "AlicePass1!");
        await aSession.SetCloudSessionAsync(aLogin);
        aHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", aLogin.AccessToken);

        var roomA = new Room { Id = "room-a1", OrgId = "org-a", Name = "Props Room", RoomKey = "PROPS-1234", OwnerUserId = aLogin.UserId ?? string.Empty, OwnerName = "Alice Props" };
        Assert.True((await aCloud.CreateRoomAsync(roomA, "secret-a")).Success);

        var secA = new Section { Id = "sec-a1", RoomId = roomA.Id, Name = "Division Shirt" };
        var p1 = new Payment { Id = "pay-a1", RoomId = roomA.Id, SectionId = secA.Id, SectionName = secA.Name, ReceiptNo = "RCP-001", FirstName = "Juan", LastName = "Dela Cruz", StudentNumber = "02000111222", StudentIdentityKey = "02000111222", Purpose = "Division Shirt", Amount = 500m, PaymentMode = "Cash", Status = PaymentStatus.Paid };
        var p2 = new Payment { Id = "pay-a2", RoomId = roomA.Id, SectionId = secA.Id, SectionName = secA.Name, ReceiptNo = "RCP-002", FirstName = "Ana", LastName = "Reyes", StudentNumber = "02000333444", StudentIdentityKey = "02000333444", Purpose = "Division Shirt", Amount = 300m, PaymentMode = "GCash", Status = PaymentStatus.Paid };
        var e1 = new Expense { Id = "exp-a1", RoomId = roomA.Id, SectionId = secA.Id, SectionName = secA.Name, Title = "Printing Ink", Amount = 150m, Status = ExpenseStatus.Active };
        var d1 = new Disbursement { Id = "disb-a1", RoomId = roomA.Id, SectionId = secA.Id, SectionName = secA.Name, Type = DisbursementType.Refund, PayeeName = "Refundee", Reason = "Overpayment refund", Amount = 100m, Status = DisbursementStatus.Released };

        var pushRes = await aCloud.PushOutboxAsync(roomA.Id,
        [
            new SyncOutboxItem { RoomId = roomA.Id, EntityType = "Section", EntityId = secA.Id, PayloadJson = JsonSerializer.Serialize(secA) },
            new SyncOutboxItem { RoomId = roomA.Id, EntityType = "Payment", EntityId = p1.Id, PayloadJson = JsonSerializer.Serialize(p1) },
            new SyncOutboxItem { RoomId = roomA.Id, EntityType = "Payment", EntityId = p2.Id, PayloadJson = JsonSerializer.Serialize(p2) },
            new SyncOutboxItem { RoomId = roomA.Id, EntityType = "Expense", EntityId = e1.Id, PayloadJson = JsonSerializer.Serialize(e1) },
            new SyncOutboxItem { RoomId = roomA.Id, EntityType = "Disbursement", EntityId = d1.Id, PayloadJson = JsonSerializer.Serialize(d1) }
        ]);
        Assert.Equal(5, pushRes.AcceptedCount);

        var aAssistant = new HttpAssistantClient(aHttp, aSession, options);

        // 1. Deterministic totals & citations check
        var (ok1, resp1, code1, err1) = await aAssistant.AskAsync(new AssistantAskRequest("How much did Props collect in total?", roomA.Id, "org-a"));
        Assert.True(ok1, err1);
        Assert.Equal(200, code1);
        Assert.NotNull(resp1);
        Assert.Contains("₱800.00", fakeLlm.LastUserPrompt);
        Assert.Contains("₱150.00", fakeLlm.LastUserPrompt);
        Assert.Contains("₱100.00", fakeLlm.LastUserPrompt);
        Assert.Contains("₱550.00", fakeLlm.LastUserPrompt);
        Assert.Contains("₱800.00", resp1!.Answer);
        Assert.Contains(resp1.Citations, c => c.Label.Contains("RCP-001") || c.Label.Contains("RCP-002"));

        // Verify AssistantQueryLogs + ChangeLogs Read entry written
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ServerDatabase>();
            await using var conn = await db.OpenConnectionAsync();
            await using var qCmd = conn.CreateCommand();
            qCmd.CommandText = "SELECT COUNT(1) FROM AssistantQueryLogs WHERE UserId = $uid;";
            qCmd.Parameters.AddWithValue("$uid", aLogin.UserId);
            Assert.Equal(1L, Convert.ToInt64(await qCmd.ExecuteScalarAsync()));

            await using var cCmd = conn.CreateCommand();
            cCmd.CommandText = "SELECT COUNT(1) FROM ChangeLogs WHERE EntityType = 'LedgerAssistant' AND Operation = 'Read';";
            Assert.Equal(1L, Convert.ToInt64(await cCmd.ExecuteScalarAsync()));
        }

        // 2. Provider 429 rate limit surfaces 503 and does NOT burn user quota
        fakeLlm.SimulateRateLimit = true;
        var (okBusy, _, codeBusy, _) = await aAssistant.AskAsync(new AssistantAskRequest("Show refunds over 500", roomA.Id, "org-a"));
        Assert.False(okBusy);
        Assert.Equal(503, codeBusy);
        var quotaAfterBusy = await aAssistant.GetQuotaAsync(roomA.Id, "org-a");
        Assert.Equal(1, quotaAfterBusy.Used);
        fakeLlm.SimulateRateLimit = false;

        // 3. Cross-tenant isolation check: User B (standalone Free user in Org B) cannot access Org A or Room A
        var bHttp = factory.CreateClient();
        var bSession = new TestSession();
        var bCloud = new HttpCloudApi(bHttp, bSession, options);
        var bReg = await bCloud.RegisterAsync("Bob Other", "bob@gmail.com", "BobPass1!");
        Assert.True(bReg.Success);
        await bSession.SetCloudSessionAsync(bReg);
        Assert.True(await bCloud.VerifyEmailAsync("bob@gmail.com", "123456"));
        var bAssistant = new HttpAssistantClient(bHttp, bSession, options);

        var (okCrossOrg, _, codeCrossOrg, _) = await bAssistant.AskAsync(new AssistantAskRequest("Total?", roomA.Id, "org-a"));
        Assert.False(okCrossOrg);
        Assert.Equal(403, codeCrossOrg);

        var (okCrossRoom, _, codeCrossRoom, _) = await bAssistant.AskAsync(new AssistantAskRequest("Total?", roomA.Id, null));
        Assert.False(okCrossRoom);
        Assert.Equal(403, codeCrossRoom);

        // 4. Free quota check: Bob reaches Free cap (2) on his own workspace, 3rd returns 429
        var roomB = new Room { Id = "room-b1", Name = "Bob Room", RoomKey = "BOB-9999", OwnerUserId = bReg.UserId ?? string.Empty, OwnerName = "Bob Other" };
        Assert.True((await bCloud.CreateRoomAsync(roomB, "secret-b")).Success);
        Assert.Equal(200, (await bAssistant.AskAsync(new AssistantAskRequest("Total?", roomB.Id))).StatusCode);
        Assert.Equal(200, (await bAssistant.AskAsync(new AssistantAskRequest("Who paid?", roomB.Id))).StatusCode);
        Assert.Equal(429, (await bAssistant.AskAsync(new AssistantAskRequest("Anything else?", roomB.Id))).StatusCode);

        // 5. Co-Admin kill-switch: disabling org-a blocks queries with 403; re-enabling restores 200
        var disableResp = await aHttp.PutAsJsonAsync("/orgs/org-a/assistant-settings", new OrgAssistantSettingsDto(false, "Owner,Collector,Auditor,CoAdmin", true));
        disableResp.EnsureSuccessStatusCode();
        var (okDisabled, _, codeDisabled, _) = await aAssistant.AskAsync(new AssistantAskRequest("Total?", roomA.Id, "org-a"));
        Assert.False(okDisabled);
        Assert.Equal(403, codeDisabled);

        var enableResp = await aHttp.PutAsJsonAsync("/orgs/org-a/assistant-settings", new OrgAssistantSettingsDto(true, "Owner,Collector,Auditor,CoAdmin", true));
        enableResp.EnsureSuccessStatusCode();
        var (okReenabled, _, codeReenabled, _) = await aAssistant.AskAsync(new AssistantAskRequest("Total?", roomA.Id, "org-a"));
        Assert.True(okReenabled);
        Assert.Equal(200, codeReenabled);
    }
}
