namespace Virgil.Api.Services;

/// <summary>
/// Result wrapper returned by any LLM provider.
/// </summary>
public sealed class LlmResult
{
    public bool   Success    { get; init; }
    public string Content    { get; init; } = string.Empty; // Raw JSON string from the model
    public int    DurationMs { get; init; }
    public string? Error     { get; init; }
}

/// <summary>
/// Single interface that all LLM providers implement.
/// Swap Ollama ↔ OpenAI by changing one line in appsettings.json.
/// </summary>
public interface ILlmService
{
    /// <param name="systemPrompt">Sets the model's role and output format.</param>
    /// <param name="userPrompt">The actual task with data.</param>
    /// <param name="temperature">Lower = more deterministic. Use 0.1–0.3 for structured output.</param>
    Task<LlmResult> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        double temperature = 0.2,
        CancellationToken ct = default);
}
