using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Virgil.Api.Services;

// ── Ollama wire types ─────────────────────────────────────────────────────

internal sealed class OllamaRequest
{
    [JsonPropertyName("model")]    public string            Model    { get; init; } = string.Empty;
    [JsonPropertyName("messages")] public List<OllamaMsg>  Messages { get; init; } = new();
    [JsonPropertyName("stream")]   public bool              Stream   { get; init; } = false;
    [JsonPropertyName("format")]   public string            Format   { get; init; } = "json";
    [JsonPropertyName("options")]  public OllamaOptions     Options  { get; init; } = new();
}

internal sealed class OllamaMsg
{
    [JsonPropertyName("role")]    public string Role    { get; init; } = string.Empty;
    [JsonPropertyName("content")] public string Content { get; init; } = string.Empty;
}

internal sealed class OllamaOptions
{
    [JsonPropertyName("temperature")] public double Temperature { get; init; } = 0.2;
    [JsonPropertyName("num_predict")] public int    NumPredict  { get; init; } = 2048;
    [JsonPropertyName("num_ctx")]     public int    NumCtx      { get; init; } = 4096;
}

internal sealed class OllamaResponse
{
    [JsonPropertyName("message")] public OllamaMsg? Message { get; init; }
    [JsonPropertyName("done")]    public bool        Done    { get; init; }
}

// ── Service ───────────────────────────────────────────────────────────────

public sealed class OllamaLlmService : ILlmService
{
    private readonly HttpClient _http;
    private readonly string     _model;
    private readonly ILogger<OllamaLlmService> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public OllamaLlmService(
        HttpClient http,
        IConfiguration config,
        ILogger<OllamaLlmService> logger)
    {
        _http   = http;
        _model  = config["Llm:Ollama:Model"] ?? "llama3.1:8b";
        _logger = logger;
    }

    public async Task<LlmResult> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        double temperature = 0.2,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        var body = new OllamaRequest
        {
            Model   = _model,
            Stream  = false,
            Format  = "json",
            Options = new OllamaOptions { Temperature = temperature, NumPredict = 2048, NumCtx = 4096 },
            Messages = new List<OllamaMsg>
            {
                new() { Role = "system", Content = systemPrompt },
                new() { Role = "user",   Content = userPrompt   }
            }
        };

        try
        {
            _logger.LogInformation("Ollama → model:{Model} temp:{Temp}", _model, temperature);

            var httpResponse = await _http.PostAsJsonAsync("/api/chat", body, ct);

            if (!httpResponse.IsSuccessStatusCode)
            {
                var err = await httpResponse.Content.ReadAsStringAsync(ct);
                _logger.LogError("Ollama HTTP {Status}: {Body}", (int)httpResponse.StatusCode, err);
                return Fail($"Ollama returned {(int)httpResponse.StatusCode}: {err}", sw);
            }

            var response = await httpResponse.Content.ReadFromJsonAsync<OllamaResponse>(JsonOpts, ct);

            sw.Stop();

            var content = response?.Message?.Content ?? string.Empty;

            _logger.LogInformation("Ollama ← {Ms}ms, {Chars} chars", sw.ElapsedMilliseconds, content.Length);

            return new LlmResult
            {
                Success    = !string.IsNullOrWhiteSpace(content),
                Content    = StripFences(content),
                DurationMs = (int)sw.ElapsedMilliseconds
            };
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogError(ex, "Ollama call failed after {Ms}ms", sw.ElapsedMilliseconds);
            return Fail(ex.Message, sw);
        }
    }

    // ── Health check ──────────────────────────────────────────────────────

    public async Task<bool> IsReachableAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync("/api/tags", ct);
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static LlmResult Fail(string error, Stopwatch sw) =>
        new() { Success = false, Content = string.Empty, DurationMs = (int)sw.ElapsedMilliseconds, Error = error };

    private static string StripFences(string raw)
    {
        raw = raw.Trim();
        if (raw.StartsWith("```json", StringComparison.OrdinalIgnoreCase)) raw = raw[7..];
        else if (raw.StartsWith("```")) raw = raw[3..];
        if (raw.EndsWith("```")) raw = raw[..^3];
        return raw.Trim();
    }
}
