using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Data.Cloud;

public sealed class HttpAssistantClient : IAssistantClient
{
    private readonly HttpClient _http;
    private readonly ISessionService _session;
    private readonly CloudOptions _options;

    public HttpAssistantClient(HttpClient http, ISessionService session, CloudOptions options)
    {
        _http = http;
        _session = session;
        _options = options;
    }

    public async Task<AssistantQuotaInfo> GetQuotaAsync(string? roomId = null, string? orgId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return new AssistantQuotaInfo(0, 20, DateTime.UtcNow.AddMonths(1).Ticks, "Server Required", false, "Connect a Ledger Server URL in Settings to enable Ledger Assistant.");
        }

        var token = await _session.GetAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            return new AssistantQuotaInfo(0, 20, DateTime.UtcNow.AddMonths(1).Ticks, "Sign In Required", false, "Sign in to use Ledger Assistant.");
        }

        try
        {
            var qs = new List<string>();
            if (!string.IsNullOrWhiteSpace(roomId)) qs.Add($"roomId={Uri.EscapeDataString(roomId)}");
            if (!string.IsNullOrWhiteSpace(orgId)) qs.Add($"orgId={Uri.EscapeDataString(orgId)}");
            var query = qs.Count > 0 ? "?" + string.Join("&", qs) : string.Empty;

            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_options.BaseUrl.TrimEnd('/')}/assistant/quota{query}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new AssistantQuotaInfo(0, 20, DateTime.UtcNow.AddMonths(1).Ticks, "Free", false, "Unavailable right now.");
            }
            return await resp.Content.ReadFromJsonAsync<AssistantQuotaInfo>(cancellationToken: ct)
                ?? new AssistantQuotaInfo(0, 20, DateTime.UtcNow.AddMonths(1).Ticks, "Free", false, "Unavailable right now.");
        }
        catch
        {
            return new AssistantQuotaInfo(0, 20, DateTime.UtcNow.AddMonths(1).Ticks, "Offline", false, "Ledger Assistant needs an internet connection.");
        }
    }

    public async Task<(bool Success, AssistantAskResponse? Response, int StatusCode, string? ErrorMessage)> AskAsync(
        AssistantAskRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            return (false, null, 503, "Connect a Ledger Server URL in Settings to use Ledger Assistant.");
        }

        var token = await _session.GetAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            return (false, null, 401, "Sign in required.");
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/assistant/ask");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(request);

        using var resp = await _http.SendAsync(req, ct);
        if (resp.IsSuccessStatusCode)
        {
            var data = await resp.Content.ReadFromJsonAsync<AssistantAskResponse>(cancellationToken: ct);
            return (data is not null, data, (int)resp.StatusCode, null);
        }

        string? msg = null;
        try
        {
            var raw = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.TryGetProperty("message", out var m))
            {
                msg = m.GetString();
            }
        }
        catch { }

        return (false, null, (int)resp.StatusCode, msg ?? $"Request failed ({(int)resp.StatusCode}).");
    }

    public async Task<bool> AcceptConsentAsync(string? orgId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl)) return false;
        var token = await _session.GetAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(token)) return false;

        var qs = string.IsNullOrWhiteSpace(orgId) ? string.Empty : $"?orgId={Uri.EscapeDataString(orgId)}";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/assistant/consent{qs}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await _http.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }
}
