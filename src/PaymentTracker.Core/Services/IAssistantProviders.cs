using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed record LlmCompletionOptions(
    string Model,
    int MaxTokens = 512,
    double Temperature = 0.2);

public sealed record LlmCompletionResult(
    string Content,
    int TokensIn,
    int TokensOut,
    string ModelId);

public sealed class ProviderRateLimitException : Exception
{
    public ProviderRateLimitException(string message) : base(message) { }
}

public interface ILlmProvider
{
    Task<LlmCompletionResult> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        LlmCompletionOptions options,
        CancellationToken ct = default);
}

public interface IEmbeddingProvider
{
    Task<float[]> EmbedAsync(string text, CancellationToken ct = default);
}

public interface IAssistantClient
{
    Task<AssistantQuotaInfo> GetQuotaAsync(string? roomId = null, string? orgId = null, CancellationToken ct = default);

    Task<(bool Success, AssistantAskResponse? Response, int StatusCode, string? ErrorMessage)> AskAsync(
        AssistantAskRequest request,
        CancellationToken ct = default);

    Task<bool> AcceptConsentAsync(string? orgId = null, CancellationToken ct = default);
}
