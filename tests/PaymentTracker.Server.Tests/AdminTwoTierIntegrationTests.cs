using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using PaymentTracker.Data.Cloud;
using Xunit;

namespace PaymentTracker.Server.Tests;

public sealed class AdminTwoTierIntegrationTests
{
    [Fact]
    public async Task TwoTierAdminIsolation_EditDeleteAndChangeHistory_WorkEndToEnd()
    {
        using var factory = new ServerTestFactory();
        var options = new CloudOptions { BaseUrl = factory.Server.BaseAddress.ToString() };

        // 1. Register verified non-admin user -> must receive 403 on all admin & org endpoints
        var regClient = factory.CreateClient();
        var regSession = new TestSession();
        var regApi = new HttpCloudApi(regClient, regSession, options);
        var regRes = await regApi.RegisterAsync("Regular User", "regular@gmail.com", "UserPass1!");
        Assert.True(regRes.Success);
        await regSession.SetCloudSessionAsync(regRes);
        Assert.True(await regApi.VerifyEmailAsync("regular@gmail.com", "123456"));

        regClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", regRes.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await regClient.GetAsync("/api/admin/platform/orgs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await regClient.GetAsync("/api/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await regClient.GetAsync("/orgs/org-a/members")).StatusCode);

        // 2. Platform Admin signs in -> creates org-a and org-b, registers and assigns Co-Admins
        var platClient = factory.CreateClient();
        var platLoginResp = await platClient.PostAsJsonAsync("/api/admin/login", new { Email = "admin@paymenttracker.local", Password = "AdminPass2026!" });
        platLoginResp.EnsureSuccessStatusCode();
        var platJson = JsonDocument.Parse(await platLoginResp.Content.ReadAsStringAsync()).RootElement;
        var platToken = platJson.GetProperty("accessToken").GetString()!;
        platClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", platToken);

        var orgAResp = await platClient.PostAsJsonAsync("/api/admin/platform/orgs", new { Id = "org-a", Name = "STI Org", Subtitle = "STI", Seats = 50, EmailDomains = "sti.edu.ph" });
        orgAResp.EnsureSuccessStatusCode();
        var orgBResp = await platClient.PostAsJsonAsync("/api/admin/platform/orgs", new { Id = "org-b", Name = "CCS Org", Subtitle = "CCS", Seats = 40, EmailDomains = "ccs.edu.ph" });
        orgBResp.EnsureSuccessStatusCode();

        // Register Co-Admin user for org-a + an officer user
        var coClient = factory.CreateClient();
        var coApi = new HttpCloudApi(coClient, new TestSession(), options);
        var coReg = await coApi.RegisterAsync("Maria CoAdmin", "coadmin@sti.edu.ph", "CoAdmin1!");
        Assert.True(coReg.Success);
        await coApi.VerifyEmailAsync("coadmin@sti.edu.ph", "123456");

        var offClient = factory.CreateClient();
        var offApi = new HttpCloudApi(offClient, new TestSession(), options);
        var offReg = await offApi.RegisterAsync("Pedro Officer", "pedro@sti.edu.ph", "Officer1!");
        Assert.True(offReg.Success);
        await offApi.VerifyEmailAsync("pedro@sti.edu.ph", "123456");

        var assignResp = await platClient.PostAsJsonAsync("/api/admin/platform/orgs/org-a/assign-coadmin", new { Email = "coadmin@sti.edu.ph", FullName = "Maria CoAdmin" });
        assignResp.EnsureSuccessStatusCode();

        // 3. Re-login Co-Admin -> receives signed coadmin + orgId=org-a claim
        var coLogin = await coApi.LoginAsync("coadmin@sti.edu.ph", "CoAdmin1!");
        Assert.True(coLogin.Success);
        coClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", coLogin.AccessToken);

        // Co-Admin blocked from Platform endpoints AND other org (org-b)
        Assert.Equal(HttpStatusCode.Forbidden, (await coClient.GetAsync("/api/admin/platform/orgs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coClient.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coClient.GetAsync("/orgs/org-b/members")).StatusCode);

        // Co-Admin accesses own org (org-a)
        Assert.Equal(HttpStatusCode.OK, (await coClient.GetAsync("/orgs/org-a/members")).StatusCode);

        // Co-Admin adds Pedro to org-a, edits him, cannot promote him to CoAdmin (403), then removes him from org-a
        var addMemResp = await coClient.PostAsJsonAsync("/orgs/org-a/members", new { UserId = offReg.UserId, FullName = "Pedro Officer", Email = "pedro@sti.edu.ph", Role = OrgRole.OfficerApproved });
        addMemResp.EnsureSuccessStatusCode();

        var escResp = await coClient.PatchAsJsonAsync($"/orgs/org-a/members/{offReg.UserId}", new { Role = OrgRole.CoAdmin });
        Assert.Equal(HttpStatusCode.Forbidden, escResp.StatusCode);

        var editMemResp = await coClient.PatchAsJsonAsync($"/orgs/org-a/members/{offReg.UserId}", new { FullName = "Pedro Updated", Role = OrgRole.OfficerApproved });
        editMemResp.EnsureSuccessStatusCode();

        // Guard rail: cannot remove last Co-Admin of org-a (org endpoint OR global delete)
        var delLastCo = await platClient.DeleteAsync($"/orgs/org-a/members/{coReg.UserId}");
        Assert.Equal(HttpStatusCode.BadRequest, delLastCo.StatusCode);

        var platDelLastCo = await platClient.DeleteAsync($"/api/admin/users/{coReg.UserId}");
        Assert.Equal(HttpStatusCode.BadRequest, platDelLastCo.StatusCode);

        // Guard rail: self-delete refused for both Co-Admin and Platform Admin
        var coSelfDel = await coClient.DeleteAsync($"/orgs/org-a/members/{coReg.UserId}");
        Assert.Equal(HttpStatusCode.BadRequest, coSelfDel.StatusCode);

        var usersJson = await platClient.GetStringAsync("/api/admin/users?q=admin@paymenttracker.local");
        var platUserId = JsonDocument.Parse(usersJson).RootElement[0].GetProperty("id").GetString()!;
        var platSelfDel = await platClient.DeleteAsync($"/api/admin/users/{platUserId}");
        Assert.Equal(HttpStatusCode.BadRequest, platSelfDel.StatusCode);

        // Guard rail: Co-Admin cannot delete a Platform Admin (cross-tier refusal)
        var addPlatToOrg = await platClient.PostAsJsonAsync("/orgs/org-a/members", new { UserId = platUserId, FullName = "Platform Admin", Email = "admin@paymenttracker.local", Role = OrgRole.OfficerApproved });
        addPlatToOrg.EnsureSuccessStatusCode();
        var coDelPlat = await coClient.DeleteAsync($"/orgs/org-a/members/{platUserId}");
        Assert.Equal(HttpStatusCode.Forbidden, coDelPlat.StatusCode);

        // Co-Admin deletes Pedro from org-a -> 204 NoContent, global account still exists for Platform Admin
        var delMemResp = await coClient.DeleteAsync($"/orgs/org-a/members/{offReg.UserId}?reason=Graduated");
        Assert.Equal(HttpStatusCode.NoContent, delMemResp.StatusCode);

        var historyJson = await coClient.GetStringAsync("/orgs/org-a/change-history");
        Assert.Contains("Delete", historyJson);
        Assert.Contains("Graduated", historyJson);

        // 4. Platform Admin edits & deletes Pedro globally
        var platEditResp = await platClient.PatchAsJsonAsync($"/api/admin/users/{offReg.UserId}", new { FullName = "Pedro Global", Email = "pedro.new@sti.edu.ph" });
        platEditResp.EnsureSuccessStatusCode();
        var platEditDoc = JsonDocument.Parse(await platEditResp.Content.ReadAsStringAsync()).RootElement;
        Assert.False(platEditDoc.GetProperty("emailVerified").GetBoolean());

        var platDelResp = await platClient.DeleteAsync($"/api/admin/users/{offReg.UserId}?reason=Cleanup");
        Assert.Equal(HttpStatusCode.NoContent, platDelResp.StatusCode);
    }
}
