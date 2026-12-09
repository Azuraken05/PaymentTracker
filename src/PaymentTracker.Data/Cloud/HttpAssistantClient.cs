using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Data.Cloud;

public sealed class HttpAssistantClient : IAssistantClient
{
    private const string GroqChatEndpoint = "https://api.groq.com/openai/v1/chat/completions";
    private sealed class LocalAssistantState
    {
        public bool ConsentAccepted { get; set; }
        public string MonthKey { get; set; } = DateTime.UtcNow.ToString("yyyyMM");
        public int Used { get; set; }
    }

    private readonly HttpClient _http;
    private readonly ISessionService _session;
    private readonly CloudOptions _options;
    private readonly ILocalWorkspaceStore? _store;
    private static readonly object StateLock = new();

    public HttpAssistantClient(
        HttpClient http,
        ISessionService session,
        CloudOptions options,
        ILocalWorkspaceStore? store = null)
    {
        _http = http;
        _session = session;
        _options = options;
        _store = store;
    }

    private bool UseRemoteServer => !string.IsNullOrWhiteSpace(_options.BaseUrl);

    public async Task<AssistantQuotaInfo> GetQuotaAsync(string? roomId = null, string? orgId = null, CancellationToken ct = default)
    {
        if (!UseRemoteServer)
        {
            return await BuildLocalQuotaAsync(ct).ConfigureAwait(false);
        }

        var token = await _session.GetAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            return new AssistantQuotaInfo(0, 20, NextMonthResetTicks(), "Sign In Required", false, "Sign in to use Ledger Assistant.");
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
                return new AssistantQuotaInfo(0, 20, NextMonthResetTicks(), "Free", false, "Unavailable right now.");
            }
            return await resp.Content.ReadFromJsonAsync<AssistantQuotaInfo>(cancellationToken: ct)
                ?? new AssistantQuotaInfo(0, 20, NextMonthResetTicks(), "Free", false, "Unavailable right now.");
        }
        catch
        {
            return new AssistantQuotaInfo(0, 20, NextMonthResetTicks(), "Offline", false, "Ledger Assistant needs an internet connection.");
        }
    }

    public async Task<(bool Success, AssistantAskResponse? Response, int StatusCode, string? ErrorMessage)> AskAsync(
        AssistantAskRequest request,
        CancellationToken ct = default)
    {
        if (!UseRemoteServer)
        {
            return await AskLocallyGroundedAsync(request, ct).ConfigureAwait(false);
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
        if (!UseRemoteServer)
        {
            var state = LoadLocalState();
            state.ConsentAccepted = true;
            SaveLocalState(state);
            return true;
        }

        var token = await _session.GetAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(token)) return false;

        var qs = string.IsNullOrWhiteSpace(orgId) ? string.Empty : $"?orgId={Uri.EscapeDataString(orgId)}";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/assistant/consent{qs}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await _http.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    private async Task<AssistantQuotaInfo> BuildLocalQuotaAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_session.Current.UserId) || !_session.Current.IsAuthenticated)
        {
            return new AssistantQuotaInfo(0, 20, NextMonthResetTicks(), "Sign In Required", false, "Sign in to use Ledger Assistant.");
        }

        var (limit, planLabel) = await ResolveLocalPlanAsync().ConfigureAwait(false);
        var state = LoadLocalState();
        return new AssistantQuotaInfo(
            state.Used,
            limit,
            NextMonthResetTicks(),
            planLabel,
            Enabled: true,
            DisabledReason: null,
            ConsentAccepted: state.ConsentAccepted);
    }

    private async Task<(int Limit, string PlanLabel)> ResolveLocalPlanAsync()
    {
        if (_store is null) return (20, "Free");
        try
        {
            var now = DateTime.UtcNow.Ticks;
            var entitlements = await _store.GetEntitlementsAsync().ConfigureAwait(false);
            var isPro = entitlements.Any(e => e.IsActive(now) && e.Plan != PlanTier.Free);
            return isPro ? (500, "Pro") : (20, "Free");
        }
        catch
        {
            return (20, "Free");
        }
    }

    private async Task<(bool Success, AssistantAskResponse? Response, int StatusCode, string? ErrorMessage)> AskLocallyGroundedAsync(
        AssistantAskRequest request,
        CancellationToken ct)
    {
        if (_store is null)
        {
            return (false, null, 503, "Local workspace store is unavailable.");
        }

        var quota = await BuildLocalQuotaAsync(ct).ConfigureAwait(false);
        if (!quota.ConsentAccepted)
        {
            return (false, null, 403, "Please accept Privacy & AI Disclosure first.");
        }
        if (quota.Used >= quota.Limit)
        {
            return (false, null, 429, $"Monthly limit ({quota.Limit}) reached for {quota.PlanLabel}. Upgrade for more queries.");
        }

        var roomId = request.RoomId ?? _session.Current.ActiveRoomId;
        var rooms = await _store.GetRoomsAsync().ConfigureAwait(false);
        var room = !string.IsNullOrWhiteSpace(roomId)
            ? rooms.FirstOrDefault(r => string.Equals(r.Id, roomId, StringComparison.Ordinal))
            : rooms.FirstOrDefault(r => !r.IsDeleted);

        if (room is null)
        {
            return (false, null, 404, "No active room found. Create or select a room first.");
        }

        var sectionsTask = _store.GetSectionsAsync(room.Id);
        var paymentsTask = _store.GetPaymentsByRoomAsync(room.Id);
        var expensesTask = _store.GetExpensesByRoomAsync(room.Id);
        var disbursementsTask = _store.GetDisbursementsByRoomAsync(room.Id);
        var rosterTask = _store.GetRosterByRoomAsync(room.Id);
        await Task.WhenAll(sectionsTask, paymentsTask, expensesTask, disbursementsTask, rosterTask).ConfigureAwait(false);

        var sections = sectionsTask.Result.Where(s => !s.IsDeleted).ToList();
        var payments = paymentsTask.Result.Where(p => !p.IsDeleted).ToList();
        var expenses = expensesTask.Result.Where(e => !e.IsDeleted).ToList();
        var disbursements = disbursementsTask.Result.Where(d => !d.IsDeleted).ToList();
        var roster = rosterTask.Result.Where(r => !r.IsDeleted).ToList();

        var validPayments = payments.Where(p => !p.IsVoided).ToList();
        var validExpenses = expenses.Where(e => !e.IsVoided).ToList();
        var validDisbs = disbursements.Where(d => !d.IsVoided).ToList();

        var gross = validPayments.Sum(p => p.Amount);
        var expTotal = validExpenses.Sum(e => e.Amount);
        var disbTotal = validDisbs.Sum(d => d.Amount);
        var refundTotal = validDisbs.Where(d => d.Type == DisbursementType.Refund).Sum(d => d.Amount);
        var netBalance = gross - expTotal - disbTotal;

        var citations = new List<AssistantCitation>();
        var context = new StringBuilder();
        context.AppendLine($"Room: {room.Name} (Key: {room.RoomKey})");
        context.AppendLine($"Gross Collected: {CurrencyFormatter.FormatPhp(gross)} across {validPayments.Count} active receipt(s)");
        context.AppendLine($"Expenses: {CurrencyFormatter.FormatPhp(expTotal)} ({validExpenses.Count} item(s))");
        context.AppendLine($"Releases/Disbursements: {CurrencyFormatter.FormatPhp(disbTotal)} (Refunds: {CurrencyFormatter.FormatPhp(refundTotal)})");
        context.AppendLine($"Net Fund Balance: {CurrencyFormatter.FormatPhp(netBalance)}");

        if (sections.Count > 0)
        {
            context.AppendLine("Folders:");
            foreach (var sec in sections.Take(20))
            {
                var secPays = validPayments.Where(p => string.Equals(p.SectionId, sec.Id, StringComparison.Ordinal)).ToList();
                var secExp = validExpenses.Where(e => string.Equals(e.SectionId, sec.Id, StringComparison.Ordinal)).Sum(e => e.Amount);
                var secRoster = roster.Where(r => string.Equals(r.SectionId, sec.Id, StringComparison.Ordinal)).ToList();
                var paidNumbers = secPays.Select(p => p.StudentNumber?.Trim()).Where(k => !string.IsNullOrEmpty(k)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var paidNames = secPays.Select(p => p.FullName).Where(k => !string.IsNullOrWhiteSpace(k)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var unpaidCount = secRoster.Count(r =>
                    !( !string.IsNullOrWhiteSpace(r.StudentNumber) && paidNumbers.Contains(r.StudentNumber.Trim()) ) &&
                    !paidNames.Contains(r.FullName));
                var partialCount = secPays.Count(p => p.IsPartial);
                var secCollected = secPays.Sum(p => p.Amount);
                context.AppendLine($"- {sec.Name} (target {CurrencyFormatter.FormatPhp(sec.TargetFeeAmount)}): collected {CurrencyFormatter.FormatPhp(secCollected)}, receipts {secPays.Count}, expenses {CurrencyFormatter.FormatPhp(secExp)}, partial {partialCount}, unpaid roster {unpaidCount}");
                if (citations.Count < 4)
                {
                    citations.Add(new AssistantCitation("Section", sec.Id, sec.Name, room.Id, sec.Id));
                }
            }
        }
        else
        {
            context.AppendLine("Folders: None created yet in this room.");
        }

        var topCategories = validPayments
            .GroupBy(p => string.IsNullOrWhiteSpace(p.Purpose) ? "General" : p.Purpose.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Purpose = g.Key, Total = g.Sum(x => x.Amount), Count = g.Count() })
            .OrderByDescending(x => x.Total)
            .Take(6)
            .ToList();
        if (topCategories.Count > 0)
        {
            context.AppendLine("Top Purposes / Categories:");
            foreach (var cat in topCategories)
            {
                context.AppendLine($"- {cat.Purpose}: {CurrencyFormatter.FormatPhp(cat.Total)} ({cat.Count} receipt(s))");
            }
        }

        if (validPayments.Count > 0)
        {
            context.AppendLine("Recent Receipts (minimized names):");
            foreach (var p in validPayments.OrderByDescending(x => x.CreatedAt).Take(12))
            {
                var initials = $"{(p.FirstName.Length > 0 ? p.FirstName[0].ToString() : "")}. {p.LastName}".Trim();
                context.AppendLine($"- {p.ReceiptNo}: {initials} · {CurrencyFormatter.FormatPhp(p.Amount)} · {p.SectionName} · {p.PaymentMode} ({p.Status})");
            }
        }

        if (validDisbs.Count > 0)
        {
            context.AppendLine("Recent Releases/Refunds:");
            foreach (var d in validDisbs.OrderByDescending(x => x.CreatedAt).Take(8))
            {
                context.AppendLine($"- {d.Type}: {d.PayeeName} · {CurrencyFormatter.FormatPhp(d.Amount)} · {d.Reason} ({d.Status})");
            }
        }

        var fallbackAnswer = $"Room \"{room.Name}\":\n" +
                             $"• Gross Collected: {CurrencyFormatter.FormatPhp(gross)} ({validPayments.Count} receipt(s))\n" +
                             $"• Expenses: {CurrencyFormatter.FormatPhp(expTotal)}\n" +
                             $"• Releases/Disbursements: {CurrencyFormatter.FormatPhp(disbTotal)} (Refunds: {CurrencyFormatter.FormatPhp(refundTotal)})\n" +
                             $"• Net Fund Balance: {CurrencyFormatter.FormatPhp(netBalance)}\n" +
                             $"• Folders: {sections.Count}";

        var groqKey = DotEnvLoader.Get("GROQ_API_KEY");
        var modelUsed = "deterministic-local";
        var tokensIn = 0;
        var tokensOut = 0;
        var finalAnswer = fallbackAnswer;

        if (!string.IsNullOrWhiteSpace(groqKey))
        {
            var models = quota.PlanLabel == "Pro"
                ? new[] { "openai/gpt-oss-120b", "openai/gpt-oss-20b", "llama-3.3-70b-versatile" }
                : new[] { "openai/gpt-oss-20b", "llama-3.3-70b-versatile" };

            var systemPrompt = """
                You are the QR Payment Tracker Ledger Assistant.
                Answer concisely using ONLY the grounded room data provided.
                Use plain text without markdown asterisks or tables.
                Never invent names, totals, or receipt numbers. Format all currency cleanly in PHP (₱).
                If there are 0 folders or 0 receipts, clearly say so and suggest creating a folder or recording a payment.
                """;
            var userPrompt = $"Question: {request.Question}\n\nGrounded Ledger Data:\n{context}";

            foreach (var model in models)
            {
                try
                {
                    using var chatReq = new HttpRequestMessage(HttpMethod.Post, GroqChatEndpoint);
                    chatReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", groqKey);
                    chatReq.Content = JsonContent.Create(new
                    {
                        model,
                        messages = new[]
                        {
                            new { role = "system", content = systemPrompt },
                            new { role = "user", content = userPrompt }
                        },
                        max_tokens = 512,
                        temperature = 0.2
                    });

                    using var chatResp = await _http.SendAsync(chatReq, ct).ConfigureAwait(false);
                    if (!chatResp.IsSuccessStatusCode) continue;

                    var raw = await chatResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(raw);
                    var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
                    if (!string.IsNullOrWhiteSpace(content))
                    {
                        finalAnswer = content.Trim();
                        modelUsed = model;
                        if (doc.RootElement.TryGetProperty("usage", out var usageEl))
                        {
                            if (usageEl.TryGetProperty("prompt_tokens", out var pt)) tokensIn = pt.GetInt32();
                            if (usageEl.TryGetProperty("completion_tokens", out var ctEl)) tokensOut = ctEl.GetInt32();
                        }
                        break;
                    }
                }
                catch
                {
                    // Try next fallback model or deterministic grounded summary
                }
            }
        }

        var nextState = LoadLocalState();
        nextState.Used++;
        SaveLocalState(nextState);

        var updatedQuota = quota with { Used = nextState.Used };
        var response = new AssistantAskResponse(
            finalAnswer,
            citations,
            nameof(AssistantRouteType.Hybrid),
            new AssistantUsage(tokensIn, tokensOut),
            updatedQuota,
            modelUsed,
            FromCache: false);
        return (true, response, 200, null);
    }

    private string GetLocalStatePath()
    {
        var uid = string.IsNullOrWhiteSpace(_session.Current.UserId) ? "anon" : _session.Current.UserId;
        var safeUid = new string(uid.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir)) baseDir = AppContext.BaseDirectory;
        return Path.Combine(baseDir, $"pt_assistant_state_{safeUid}.json");
    }

    private LocalAssistantState LoadLocalState()
    {
        var currentMonth = DateTime.UtcNow.ToString("yyyyMM");
        lock (StateLock)
        {
            try
            {
                var path = GetLocalStatePath();
                if (File.Exists(path))
                {
                    var state = JsonSerializer.Deserialize<LocalAssistantState>(File.ReadAllText(path));
                    if (state is not null)
                    {
                        if (!string.Equals(state.MonthKey, currentMonth, StringComparison.Ordinal))
                        {
                            state.MonthKey = currentMonth;
                            state.Used = 0;
                        }
                        return state;
                    }
                }
            }
            catch
            {
                // Ignore corrupt local state
            }
            return new LocalAssistantState { MonthKey = currentMonth };
        }
    }

    private void SaveLocalState(LocalAssistantState state)
    {
        lock (StateLock)
        {
            try
            {
                var path = GetLocalStatePath();
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, JsonSerializer.Serialize(state));
            }
            catch
            {
                // Ignore persistence failure
            }
        }
    }

    private static long NextMonthResetTicks()
    {
        var now = DateTime.UtcNow;
        var next = now.Month == 12 ? new DateTime(now.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc) : new DateTime(now.Year, now.Month + 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return next.Ticks;
    }
}
