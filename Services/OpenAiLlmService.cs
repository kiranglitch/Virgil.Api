using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Virgil.Api.Services;

// ── OpenAI wire types ─────────────────────────────────────────────────────

internal sealed class OpenAiRequest
{
    [JsonPropertyName("model")]           public string            Model          { get; init; } = string.Empty;
    [JsonPropertyName("messages")]        public List<OpenAiMsg>   Messages       { get; init; } = new();
    [JsonPropertyName("temperature")]     public double            Temperature    { get; init; }
    [JsonPropertyName("response_format")] public OpenAiFormat      ResponseFormat { get; init; } = new();
    [JsonPropertyName("max_tokens")]      public int               MaxTokens      { get; init; } = 2048;
}

internal sealed class OpenAiMsg
{
    [JsonPropertyName("role")]    public string Role    { get; init; } = string.Empty;
    [JsonPropertyName("content")] public string Content { get; init; } = string.Empty;
}

internal sealed class OpenAiFormat
{
    [JsonPropertyName("type")] public string Type { get; init; } = "json_object";
}

internal sealed class OpenAiResponse
{
    [JsonPropertyName("choices")] public List<OpenAiChoice> Choices { get; init; } = new();
}

internal sealed class OpenAiChoice
{
    [JsonPropertyName("message")] public OpenAiMsg? Message { get; init; }
}

// ── Service ───────────────────────────────────────────────────────────────

public sealed class OpenAiLlmService : ILlmService
{
    private readonly HttpClient _http;
    private readonly string     _model;
    private readonly ILogger<OpenAiLlmService> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public OpenAiLlmService(
        HttpClient http,
        IConfiguration config,
        ILogger<OpenAiLlmService> logger)
    {
        _http   = http;
        _model  = config["Llm:OpenAi:Model"] ?? "gpt-4o-mini";
        _logger = logger;

        var apiKey = config["Llm:OpenAi:ApiKey"] ?? string.Empty;
        _http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey);
    }

    public async Task<LlmResult> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        double temperature = 0.2,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        var body = new OpenAiRequest
        {
            Model       = _model,
            Temperature = temperature,
            MaxTokens   = 2048,
            ResponseFormat = new OpenAiFormat { Type = "json_object" },
            Messages = new List<OpenAiMsg>
            {
                new() { Role = "system", Content = systemPrompt },
                new() { Role = "user",   Content = userPrompt   }
            }
        };

        try
        {
            _logger.LogInformation("OpenAI → model:{Model} temp:{Temp}", _model, temperature);

            var httpResponse = await _http.PostAsJsonAsync("/v1/chat/completions", body, ct);

            if (!httpResponse.IsSuccessStatusCode)
            {
                var err = await httpResponse.Content.ReadAsStringAsync(ct);
                _logger.LogError("OpenAI HTTP {Status}: {Body}", (int)httpResponse.StatusCode, err);
                return Fail($"OpenAI returned {(int)httpResponse.StatusCode}: {err}", sw);
            }

            var response = await httpResponse.Content.ReadFromJsonAsync<OpenAiResponse>(JsonOpts, ct);

            sw.Stop();

            var content = response?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;

            _logger.LogInformation("OpenAI ← {Ms}ms, {Chars} chars", sw.ElapsedMilliseconds, content.Length);

            return new LlmResult
            {
                Success    = !string.IsNullOrWhiteSpace(content),
                Content    = content.Trim(),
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
            _logger.LogError(ex, "OpenAI call failed after {Ms}ms", sw.ElapsedMilliseconds);
            return Fail(ex.Message, sw);
        }
    }

    private static LlmResult Fail(string error, Stopwatch sw) =>
        new() { Success = false, Content = string.Empty, DurationMs = (int)sw.ElapsedMilliseconds, Error = error };
}
