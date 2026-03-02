using System.Text.Json.Serialization;

namespace Virgil.Api.Models;

// ── Slide Extraction ──────────────────────────────────────────────────────

public sealed class SlideElement
{
    [JsonPropertyName("type")]     public string Type     { get; init; } = string.Empty; // textbox | image | table
    [JsonPropertyName("position")] public string Position { get; init; } = string.Empty; // top-center | body | body-left | body-right | bottom
    [JsonPropertyName("text")]     public string Text     { get; init; } = string.Empty;
    [JsonPropertyName("left")]     public double Left     { get; init; }
    [JsonPropertyName("top")]      public double Top      { get; init; }
    [JsonPropertyName("width")]    public double Width    { get; init; }
    [JsonPropertyName("height")]   public double Height   { get; init; }
}

public sealed class SlideSchema
{
    [JsonPropertyName("textboxCount")]    public int TextboxCount  { get; init; }
    [JsonPropertyName("imageCount")]      public int ImageCount    { get; init; }
    [JsonPropertyName("tableCount")]      public int TableCount    { get; init; }
    [JsonPropertyName("totalElements")]   public int TotalElements { get; init; }
    [JsonPropertyName("slideTitle")]      public string SlideTitle { get; init; } = string.Empty;
    [JsonPropertyName("elements")]        public IReadOnlyList<SlideElement> Elements         { get; init; } = Array.Empty<SlideElement>();
    [JsonPropertyName("rawContentArray")] public IReadOnlyList<string>      RawContentArray   { get; init; } = Array.Empty<string>();
}

// ── Templates ─────────────────────────────────────────────────────────────

public sealed class TemplateSlot
{
    [JsonPropertyName("id")]       public string Id       { get; init; } = string.Empty;
    [JsonPropertyName("name")]     public string Name     { get; init; } = string.Empty;
    [JsonPropertyName("type")]     public string Type     { get; init; } = string.Empty; // text | image | table
    [JsonPropertyName("required")] public bool   Required { get; init; }
    [JsonPropertyName("maxChars")] public int    MaxChars { get; init; }
}

public sealed class Template
{
    [JsonPropertyName("id")]             public string Id             { get; init; } = string.Empty;
    [JsonPropertyName("name")]           public string Name           { get; init; } = string.Empty;
    [JsonPropertyName("description")]    public string Description    { get; init; } = string.Empty;
    [JsonPropertyName("tone")]           public string Tone           { get; init; } = string.Empty;
    [JsonPropertyName("minTextboxes")]   public int    MinTextboxes   { get; init; }
    [JsonPropertyName("maxTextboxes")]   public int    MaxTextboxes   { get; init; }
    [JsonPropertyName("supportsImage")]  public bool   SupportsImage  { get; init; }
    [JsonPropertyName("supportsTable")]  public bool   SupportsTable  { get; init; }
    [JsonPropertyName("category")]       public string Category       { get; init; } = string.Empty;
    [JsonPropertyName("thumbnailColor")] public string ThumbnailColor { get; init; } = string.Empty;
    [JsonPropertyName("slots")]          public IReadOnlyList<TemplateSlot> Slots { get; init; } = Array.Empty<TemplateSlot>();
}

// ── Processing Request / Response ─────────────────────────────────────────

public sealed class ProcessingRequest
{
    [JsonPropertyName("requestId")] public string      RequestId { get; init; } = Guid.NewGuid().ToString();
    [JsonPropertyName("schema")]    public SlideSchema Schema    { get; init; } = new();
}

public sealed class ContentMapping
{
    [JsonPropertyName("slotId")]   public string SlotId   { get; set; } = string.Empty;
    [JsonPropertyName("slotName")] public string SlotName { get; set; } = string.Empty;
    [JsonPropertyName("content")]  public string Content  { get; set; } = string.Empty;
}

public sealed class LayoutSuggestion
{
    [JsonPropertyName("templateId")]       public string TemplateId   { get; init; } = string.Empty;
    [JsonPropertyName("templateName")]     public string TemplateName { get; init; } = string.Empty;
    [JsonPropertyName("description")]      public string Description  { get; init; } = string.Empty;
    [JsonPropertyName("thumbnailColor")]   public string ThumbnailColor { get; init; } = string.Empty;
    [JsonPropertyName("category")]         public string Category     { get; init; } = string.Empty;
    [JsonPropertyName("confidence")]       public double Confidence   { get; init; }
    [JsonPropertyName("reason")]           public string Reason       { get; init; } = string.Empty;
    [JsonPropertyName("slots")]            public IReadOnlyList<TemplateSlot> Slots { get; init; } = Array.Empty<TemplateSlot>();
    [JsonPropertyName("contentMappings")]  public List<ContentMapping> ContentMappings { get; init; } = new();
}

public sealed class PipelineMetrics
{
    [JsonPropertyName("totalTemplates")]    public int TotalTemplates    { get; set; }
    [JsonPropertyName("filteredTemplates")] public int FilteredTemplates { get; set; }
    [JsonPropertyName("llm1Ms")]            public int Llm1Ms            { get; set; }
    [JsonPropertyName("llm2Ms")]            public int Llm2Ms            { get; set; }
    [JsonPropertyName("llm3Ms")]            public int Llm3Ms            { get; set; }
    [JsonPropertyName("totalMs")]           public int TotalMs           { get; set; }
}

public sealed class ProcessingResponse
{
    [JsonPropertyName("requestId")]    public string            RequestId    { get; init; } = string.Empty;
    [JsonPropertyName("slideSummary")] public string            SlideSummary { get; init; } = string.Empty;
    [JsonPropertyName("slideIntent")]  public string            SlideIntent  { get; init; } = string.Empty;
    [JsonPropertyName("keyPoints")]    public List<string>      KeyPoints    { get; init; } = new();
    [JsonPropertyName("suggestions")]  public List<LayoutSuggestion> Suggestions { get; init; } = new();
    [JsonPropertyName("success")]      public bool              Success      { get; init; }
    [JsonPropertyName("error")]        public string?           Error        { get; init; }
    [JsonPropertyName("metrics")]      public PipelineMetrics   Metrics      { get; init; } = new();
}

// ── SSE Pipeline Event ────────────────────────────────────────────────────

public sealed class PipelineEvent
{
    [JsonPropertyName("event")]   public string  Event   { get; init; } = string.Empty;
    [JsonPropertyName("stage")]   public string  Stage   { get; init; } = string.Empty;
    [JsonPropertyName("message")] public string  Message { get; init; } = string.Empty;
    [JsonPropertyName("data")]    public object? Data    { get; init; }
}

// ── API Error ─────────────────────────────────────────────────────────────

public sealed class ApiError
{
    [JsonPropertyName("statusCode")] public int     StatusCode { get; init; }
    [JsonPropertyName("message")]    public string  Message    { get; init; } = string.Empty;
    [JsonPropertyName("details")]    public string? Details    { get; init; }
    [JsonPropertyName("requestId")]  public string  RequestId  { get; init; } = string.Empty;
}
