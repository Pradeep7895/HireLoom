namespace Recruitment.Infrastructure.Configuration;

/// <summary>
/// Unified chat/LLM configuration supporting OpenAI-compatible providers
/// (e.g. Groq, OpenAI, Ollama) as well as Azure OpenAI.
/// Leave Endpoint, ApiKey, or Model blank to use the built-in offline fallback.
/// </summary>
public class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>"OpenAICompatible" (default — Groq, OpenAI, Ollama, etc.) or "AzureOpenAI".</summary>
    public string Provider { get; set; } = "OpenAICompatible";

    /// <summary>
    /// API base URL. Example for Groq: "https://api.groq.com/openai/v1".
    /// Example for Azure OpenAI: "https://your-resource.openai.azure.com/".
    /// </summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Provider API key. Prefer user-secrets or environment variables over committing keys.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Model ID (Groq/OpenAI) or deployment name (Azure OpenAI).</summary>
    public string Model { get; set; } = string.Empty;

    public bool IsAzureOpenAI =>
        string.Equals(Provider, "AzureOpenAI", StringComparison.OrdinalIgnoreCase);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Endpoint) &&
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(Model);
}
