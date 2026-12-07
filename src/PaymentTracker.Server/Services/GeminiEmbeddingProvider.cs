using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Server.Services;

public sealed class GeminiEmbeddingProvider : IEmbeddingProvider
{
    private readonly HttpClient _http;
    private readonly AssistantOptions _options;

    public GeminiEmbeddingProvider(HttpClient http, IOptions<AssistantOptions> options)
    {
        _http = http;
        _options = options.Value;
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Gemini.ApiKey) || string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<float>();
        }

        var primaryModel = string.IsNullOrWhiteSpace(_options.Gemini.EmbedModel)
            ? "text-embedding-004"
            : _options.Gemini.EmbedModel.Trim();

        var result = await TryEmbedWithModelAsync(primaryModel, text, ct);
        if (result is not null) return result;

        var fallback = _options.Gemini.FallbackEmbedModel?.Trim();
        if (!string.IsNullOrWhiteSpace(fallback) && !string.Equals(fallback, primaryModel, StringComparison.OrdinalIgnoreCase))
        {
            result = await TryEmbedWithModelAsync(fallback, text, ct);
            if (result is not null) return result;
        }

        return Array.Empty<float>();
    }

    private async Task<float[]?> TryEmbedWithModelAsync(string model, string text, CancellationToken ct)
    {
        var endpoint = $"{_options.Gemini.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(model)}:embedContent?key={Uri.EscapeDataString(_options.Gemini.ApiKey)}";

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var resp = await _http.PostAsJsonAsync(endpoint, new
            {
                model = $"models/{model}",
                content = new
                {
                    parts = new[] { new { text } }
                }
            }, ct);

            if (resp.StatusCode == (HttpStatusCode)429)
            {
                throw new ProviderRateLimitException("Embedding service is busy right now. Please try again shortly.");
            }

            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if ((int)resp.StatusCode >= 500 && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300 * (attempt + 1)), ct);
                continue;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var raw = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("embedding", out var emb) ||
                !emb.TryGetProperty("values", out var vals) ||
                vals.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var list = new List<float>(vals.GetArrayLength());
            foreach (var v in vals.EnumerateArray())
            {
                list.Add((float)v.GetDouble());
            }
            return list.ToArray();
        }

        return null;
    }
}
