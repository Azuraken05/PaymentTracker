using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Server.Services;

public sealed class GroqLlmProvider : ILlmProvider
{
    private readonly HttpClient _http;
    private readonly AssistantOptions _options;

    public GroqLlmProvider(HttpClient http, IOptions<AssistantOptions> options)
    {
        _http = http;
        _options = options.Value;
    }

    public async Task<LlmCompletionResult> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        LlmCompletionOptions options,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Groq.ApiKey))
        {
            throw new InvalidOperationException("Groq API key is not configured on the server.");
        }

        var endpoint = $"{_options.Groq.BaseUrl.TrimEnd('/')}/chat/completions";
        var model = string.IsNullOrWhiteSpace(options.Model) ? _options.Groq.FreeModel : options.Model;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.Groq.ApiKey);
            req.Content = JsonContent.Create(new
            {
                model,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                max_tokens = options.MaxTokens > 0 ? options.MaxTokens : _options.Groq.MaxTokens,
                temperature = options.Temperature
            });

            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == (HttpStatusCode)429)
            {
                throw new ProviderRateLimitException("Ledger Assistant is busy right now. Please try again in a moment.");
            }

            if ((int)resp.StatusCode >= 500 && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(350 * (attempt + 1)), ct);
                continue;
            }

            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Groq completion failed ({(int)resp.StatusCode}): {raw}");
            }

            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
            var tokensIn = root.TryGetProperty("usage", out var u) && u.TryGetProperty("prompt_tokens", out var pt) ? pt.GetInt32() : 0;
            var tokensOut = root.TryGetProperty("usage", out var u2) && u2.TryGetProperty("completion_tokens", out var ctProp) ? ctProp.GetInt32() : 0;
            var actualModel = root.TryGetProperty("model", out var m) ? (m.GetString() ?? model) : model;

            return new LlmCompletionResult(content.Trim(), tokensIn, tokensOut, actualModel);
        }

        throw new InvalidOperationException("Groq completion failed after retries.");
    }
}
