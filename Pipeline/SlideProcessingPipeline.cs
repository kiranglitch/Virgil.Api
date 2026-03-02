using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Virgil.Api.Data;
using Virgil.Api.Models;
using Virgil.Api.Services;

namespace Virgil.Api.Pipeline;

// ── Internal LLM response shapes ──────────────────────────────────────────
// Each one maps to exactly what we ask a single LLM call to return.

internal sealed class Llm1Result
{
    public string        Summary   { get; init; } = string.Empty;
    public string        Intent    { get; init; } = string.Empty;
    public List<string>  KeyPoints { get; init; } = new();
    public string        Tone      { get; init; } = string.Empty;
}

internal sealed class Llm2Suggestion
{
    public string TemplateId { get; init; } = string.Empty;
    public double Confidence  { get; init; }
    public string Reason      { get; init; } = string.Empty;
}

internal sealed class Llm2Result
{
    public List<Llm2Suggestion> Suggestions { get; init; } = new();
}

internal sealed class Llm3Mapping
{
    public string SlotId  { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
}

internal sealed class Llm3Result
{
    public List<Llm3Mapping> Mappings { get; init; } = new();
}

// ── Interface ─────────────────────────────────────────────────────────────

public interface ISlideProcessingPipeline
{
    Task<ProcessingResponse> ProcessAsync(ProcessingRequest request, CancellationToken ct = default);

    Task<ProcessingResponse> ProcessWithEventsAsync(
        ProcessingRequest request,
        Func<PipelineEvent, Task> onEvent,
        CancellationToken ct = default);
}

// ── Pipeline ──────────────────────────────────────────────────────────────

public sealed class SlideProcessingPipeline : ISlideProcessingPipeline
{
    private readonly ILlmService            _llm;
    private readonly ITemplateRepository    _repo;
    private readonly ILogger<SlideProcessingPipeline> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy       = JsonNamingPolicy.CamelCase,
        WriteIndented              = false,
        DefaultIgnoreCondition     = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    public SlideProcessingPipeline(
        ILlmService llm,
        ITemplateRepository repo,
        ILogger<SlideProcessingPipeline> logger)
    {
        _llm    = llm;
        _repo   = repo;
        _logger = logger;
    }

    // ── Public entry points ───────────────────────────────────────────────

    public Task<ProcessingResponse> ProcessAsync(ProcessingRequest request, CancellationToken ct = default)
        => RunAsync(request, _ => Task.CompletedTask, ct);

    public Task<ProcessingResponse> ProcessWithEventsAsync(
        ProcessingRequest request,
        Func<PipelineEvent, Task> onEvent,
        CancellationToken ct = default)
        => RunAsync(request, onEvent, ct);

    // ── Core pipeline — strictly sequential ───────────────────────────────

    private async Task<ProcessingResponse> RunAsync(
        ProcessingRequest request,
        Func<PipelineEvent, Task> emit,
        CancellationToken ct)
    {
        var totalSw = Stopwatch.StartNew();
        var schema  = request.Schema;
        var metrics = new PipelineMetrics { TotalTemplates = _repo.Count };

        // ── Step 1: Filter templates by schema ────────────────────────────
        await Emit(emit, "stage_start", "schema_filter", "Filtering compatible templates…");

        var candidates = _repo.FilterBySchema(
            schema.TextboxCount,
            hasImage: schema.ImageCount > 0,
            hasTable: schema.TableCount > 0);

        metrics.FilteredTemplates = candidates.Count;

        await Emit(emit, "stage_complete", "schema_filter",
            $"{candidates.Count} templates matched from {_repo.Count} total.");

        // ── Step 2: LLM #1 — Understand slide content ─────────────────────
        await Emit(emit, "stage_start", "llm1", "Analyzing slide content…");

        var llm1Sw  = Stopwatch.StartNew();
        var llm1    = await RunLlm1Async(schema, ct);
        metrics.Llm1Ms = (int)llm1Sw.Elapsed.TotalMilliseconds;

        // Graceful fallback if LLM1 fails or returns empty
        var summary   = Coalesce(llm1?.Summary,   string.Join(". ", schema.RawContentArray.Take(3)));
        var intent    = Coalesce(llm1?.Intent,    "inform");
        var tone      = Coalesce(llm1?.Tone,      "professional");
        var keyPoints = llm1?.KeyPoints ?? new List<string>();

        await Emit(emit, "stage_complete", "llm1", "Slide content understood.",
            new { summary, intent, keyPoints, durationMs = metrics.Llm1Ms });

        // ── Step 3: LLM #2 — Select best templates ────────────────────────
        await Emit(emit, "stage_start", "llm2", "Selecting best layout templates…");

        var llm2Sw   = Stopwatch.StartNew();
        var llm2     = await RunLlm2Async(summary, intent, candidates, ct);
        metrics.Llm2Ms = (int)llm2Sw.Elapsed.TotalMilliseconds;

        var picked   = BuildTopSuggestions(llm2?.Suggestions ?? new(), candidates);

        await Emit(emit, "stage_complete", "llm2",
            $"Selected {picked.Count} templates.",
            new { templates = picked.Select(p => p.TemplateId), durationMs = metrics.Llm2Ms });

        // ── Step 4: LLM #3 — Map content to each template (sequential) ────
        await Emit(emit, "stage_start", "llm3",
            $"Mapping your content to {picked.Count} layouts…");

        var llm3Sw        = Stopwatch.StartNew();
        var layoutResults = new List<LayoutSuggestion>();

        foreach (var suggestion in picked)
        {
            var template = _repo.GetById(suggestion.TemplateId) ?? candidates.FirstOrDefault();
            if (template is null) continue;

            var mappings = await RunLlm3Async(schema.RawContentArray, template, summary, ct);
            var final    = ApplyFallbacks(mappings, template, summary);

            layoutResults.Add(new LayoutSuggestion
            {
                TemplateId      = template.Id,
                TemplateName    = template.Name,
                Description     = template.Description,
                ThumbnailColor  = template.ThumbnailColor,
                Category        = template.Category,
                Confidence      = Math.Clamp(suggestion.Confidence, 0.0, 1.0),
                Reason          = suggestion.Reason,
                Slots           = template.Slots,
                ContentMappings = final
            });

            _logger.LogInformation("LLM3 mapped template {Id} — {Count} slots filled",
                template.Id, final.Count);
        }

        metrics.Llm3Ms = (int)llm3Sw.Elapsed.TotalMilliseconds;

        await Emit(emit, "stage_complete", "llm3",
            $"Content mapped to {layoutResults.Count} layouts.",
            new { count = layoutResults.Count, durationMs = metrics.Llm3Ms });

        totalSw.Stop();
        metrics.TotalMs = (int)totalSw.Elapsed.TotalMilliseconds;

        var response = new ProcessingResponse
        {
            RequestId    = request.RequestId,
            SlideSummary = summary,
            SlideIntent  = intent,
            KeyPoints    = keyPoints,
            Suggestions  = layoutResults.OrderByDescending(s => s.Confidence).ToList(),
            Success      = true,
            Metrics      = metrics
        };

        await Emit(emit, "complete", "done",
            $"Pipeline complete in {metrics.TotalMs}ms.", response);

        return response;
    }

    // ── LLM #1: Content Understanding ─────────────────────────────────────
    // One job: read the slide, return a structured summary.
    // Short prompt, low temperature.

    private async Task<Llm1Result?> RunLlm1Async(SlideSchema schema, CancellationToken ct)
    {
        const string system =
            "You are a slide content analyst. Return only valid JSON, no other text.";

        // Send only position + text — strip raw coords from prompt to keep it tight
        var elements = schema.Elements
            .Where(e => e.Type == "textbox" && !string.IsNullOrWhiteSpace(e.Text))
            .Select(e => new { position = e.Position, text = e.Text });

        var user = new StringBuilder();
        user.AppendLine("Analyze this slide.");
        user.AppendLine();
        user.AppendLine($"Elements: {Serialize(elements)}");
        user.AppendLine($"All text: {Serialize(schema.RawContentArray)}");
        user.AppendLine();
        user.AppendLine("Return this JSON:");
        user.AppendLine("{\"summary\":\"one sentence\",\"intent\":\"inform\",\"keyPoints\":[\"point\"],\"tone\":\"professional\"}");
        user.AppendLine();
        user.AppendLine("intent options: inform, compare, persuade, show-data, introduce, list, quote");
        user.AppendLine("tone options: professional, casual, technical, executive");

        var result = await _llm.CompleteAsync(system, user.ToString(), temperature: 0.2, ct);

        return result.Success ? Parse<Llm1Result>(result.Content) : null;
    }

    // ── LLM #2: Template Selection ─────────────────────────────────────────
    // One job: given the summary and candidate templates, pick the best 3.

    private async Task<Llm2Result?> RunLlm2Async(
        string summary,
        string intent,
        IReadOnlyList<Template> candidates,
        CancellationToken ct)
    {
        const string system =
            "You are a presentation designer. Return only valid JSON, no other text.";

        // Send only what LLM2 needs — not the full template object
        var templateList = candidates.Select(t => new
        {
            id          = t.Id,
            name        = t.Name,
            description = t.Description,
            category    = t.Category,
            tone        = t.Tone
        });

        var user = new StringBuilder();
        user.AppendLine("Pick the 3 best templates for this slide.");
        user.AppendLine();
        user.AppendLine($"Slide summary: {summary}");
        user.AppendLine($"Intent: {intent}");
        user.AppendLine();
        user.AppendLine($"Templates: {Serialize(templateList)}");
        user.AppendLine();
        user.AppendLine("Return this JSON with exactly 3 suggestions:");
        user.AppendLine("{\"suggestions\":[{\"templateId\":\"TPL_001\",\"confidence\":0.9,\"reason\":\"one sentence\"},{\"templateId\":\"TPL_002\",\"confidence\":0.75,\"reason\":\"one sentence\"},{\"templateId\":\"TPL_003\",\"confidence\":0.6,\"reason\":\"one sentence\"}]}");

        var result = await _llm.CompleteAsync(system, user.ToString(), temperature: 0.3, ct);

        return result.Success ? Parse<Llm2Result>(result.Content) : null;
    }

    // ── LLM #3: Content Mapping ────────────────────────────────────────────
    // One job: map slide text to the slots of ONE specific template.
    // Called once per template (3 times total, sequentially).

    private async Task<List<ContentMapping>> RunLlm3Async(
        IReadOnlyList<string> rawContent,
        Template template,
        string summary,
        CancellationToken ct)
    {
        const string system =
            "You are a content mapper. Map slide text to template slots. Return only valid JSON.";

        // Only show text slots — we can't fill image/table slots from text
        var textSlots = template.Slots
            .Where(s => s.Type == "text")
            .Select(s => new
            {
                id       = s.Id,
                name     = s.Name,
                required = s.Required,
                maxChars = s.MaxChars > 0 ? s.MaxChars.ToString() : "no limit"
            });

        var user = new StringBuilder();
        user.AppendLine($"Template: {template.Name}");
        user.AppendLine($"Slots: {Serialize(textSlots)}");
        user.AppendLine();
        user.AppendLine($"Slide text: {Serialize(rawContent)}");
        user.AppendLine();
        user.AppendLine("Map each slot to the best matching text. Use only text from the slide.");
        user.AppendLine("Return this JSON:");
        user.AppendLine("{\"mappings\":[{\"slotId\":\"header\",\"content\":\"...\"},{\"slotId\":\"body\",\"content\":\"...\"}]}");

        var result = await _llm.CompleteAsync(system, user.ToString(), temperature: 0.1, ct);

        if (!result.Success) return new List<ContentMapping>();

        var parsed = Parse<Llm3Result>(result.Content);
        if (parsed?.Mappings is null) return new List<ContentMapping>();

        return parsed.Mappings
            .Where(m => !string.IsNullOrWhiteSpace(m.SlotId) && !string.IsNullOrWhiteSpace(m.Content))
            .Select(m => new ContentMapping
            {
                SlotId   = m.SlotId,
                SlotName = template.Slots.FirstOrDefault(s =>
                    s.Id.Equals(m.SlotId, StringComparison.OrdinalIgnoreCase))?.Name ?? m.SlotId,
                Content  = m.Content
            })
            .ToList();
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// <summary>
    /// Validates LLM2 suggestions: only keep IDs that exist in candidates,
    /// and pad with schema-matched fallbacks if fewer than 3 returned.
    /// </summary>
    private static List<Llm2Suggestion> BuildTopSuggestions(
        List<Llm2Suggestion> suggestions,
        IReadOnlyList<Template> candidates)
    {
        var knownIds = candidates.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var valid = suggestions
            .Where(s => !string.IsNullOrWhiteSpace(s.TemplateId) && knownIds.Contains(s.TemplateId))
            .DistinctBy(s => s.TemplateId, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(s => s.Confidence)
            .Take(3)
            .ToList();

        // Pad to 3 with remaining candidates if LLM2 returned fewer
        if (valid.Count < 3)
        {
            var used = valid.Select(s => s.TemplateId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fallbacks = candidates
                .Where(c => !used.Contains(c.Id))
                .Take(3 - valid.Count)
                .Select((t, i) => new Llm2Suggestion
                {
                    TemplateId = t.Id,
                    Confidence = Math.Max(0.4 - i * 0.05, 0.1),
                    Reason     = "Schema-compatible template."
                });

            valid.AddRange(fallbacks);
        }

        return valid;
    }

    /// <summary>
    /// Fills missing required slots with a truncated fallback,
    /// removes unknown slots, and trims content to maxChars.
    /// No LLM call needed — handles the common failure modes.
    /// </summary>
    private static List<ContentMapping> ApplyFallbacks(
        List<ContentMapping> mappings,
        Template template,
        string fallback)
    {
        // Remove mappings referencing unknown slots
        var valid = mappings
            .Where(m => template.Slots.Any(s => s.Id.Equals(m.SlotId, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(m => m.SlotId.ToLowerInvariant())
            .Select(g => g.First())
            .ToList();

        // Trim content that exceeds maxChars
        foreach (var mapping in valid)
        {
            var slot = template.Slots.FirstOrDefault(s =>
                s.Id.Equals(mapping.SlotId, StringComparison.OrdinalIgnoreCase));

            if (slot is { Type: "text", MaxChars: > 0 } && mapping.Content.Length > slot.MaxChars)
                mapping.Content = Truncate(mapping.Content, slot.MaxChars);
        }

        // Fill missing required text slots with fallback content
        foreach (var slot in template.Slots.Where(s => s.Required && s.Type == "text"))
        {
            bool filled = valid.Any(m =>
                m.SlotId.Equals(slot.Id, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(m.Content));

            if (!filled)
            {
                var cap = slot.MaxChars > 0 ? slot.MaxChars : 300;
                valid.Add(new ContentMapping
                {
                    SlotId   = slot.Id,
                    SlotName = slot.Name,
                    Content  = Truncate(fallback, cap)
                });
            }
        }

        return valid;
    }

    private static string Truncate(string text, int max)
    {
        if (text.Length <= max) return text;
        var cut = text[..max];
        var sp  = cut.LastIndexOf(' ');
        return sp > max * 0.7 ? cut[..sp] + "…" : cut + "…";
    }

    private static T? Parse<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try   { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
        catch { return null; }
    }

    private static string Serialize(object obj) =>
        JsonSerializer.Serialize(obj, JsonOpts);

    private static string Coalesce(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static Task Emit(
        Func<PipelineEvent, Task> emit,
        string type, string stage, string message,
        object? data = null) =>
        emit(new PipelineEvent { Event = type, Stage = stage, Message = message, Data = data });
}
