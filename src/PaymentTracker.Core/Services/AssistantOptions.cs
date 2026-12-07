namespace PaymentTracker.Core.Services;

public sealed class GroqOptions
{
    public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public string ApiKey { get; set; } = string.Empty;
    public string FreeModel { get; set; } = "llama-3.1-8b-instant";
    public string ProModel { get; set; } = "llama-3.3-70b-versatile";
    public int MaxTokens { get; set; } = 512;
    public double Temperature { get; set; } = 0.2;
}

public sealed class GeminiOptions
{
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    public string ApiKey { get; set; } = string.Empty;
    public string EmbedModel { get; set; } = "text-embedding-004";
    public string FallbackEmbedModel { get; set; } = "gemini-embedding-001";
}

public sealed class AssistantOptions
{
    public GroqOptions Groq { get; set; } = new();
    public GeminiOptions Gemini { get; set; } = new();
    public int FreeMonthlyQueries { get; set; } = 20;
    public int ProMonthlyQueries { get; set; } = 500;
    public int OrgMonthlyQueries { get; set; } = 5000;
    public int CacheTtlSeconds { get; set; } = 60;
    public int TopK { get; set; } = 8;
}
