using System.Text.Json;
using Virgil.Api.Models;

namespace Virgil.Api.Data;

public interface ITemplateRepository
{
    int Count { get; }
    IReadOnlyList<Template> GetAll();
    IReadOnlyList<Template> FilterBySchema(int textboxCount, bool hasImage, bool hasTable);
    Template? GetById(string id);
}

public sealed class TemplateRepository : ITemplateRepository
{
    private readonly IReadOnlyList<Template> _templates;
    private readonly ILogger<TemplateRepository> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public int Count => _templates.Count;

    public TemplateRepository(IWebHostEnvironment env, ILogger<TemplateRepository> logger)
    {
        _logger    = logger;
        _templates = Load(env.ContentRootPath);
    }

    private IReadOnlyList<Template> Load(string root)
    {
        var path = Path.Combine(root, "Data", "templates.json");

        if (!File.Exists(path))
        {
            _logger.LogCritical("templates.json not found at {Path}", path);
            return Array.Empty<Template>();
        }

        try
        {
            var json      = File.ReadAllText(path);
            var templates = JsonSerializer.Deserialize<List<Template>>(json, JsonOpts) ?? new();
            _logger.LogInformation("Loaded {Count} templates", templates.Count);
            return templates.AsReadOnly();
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to load templates.json");
            return Array.Empty<Template>();
        }
    }

    public IReadOnlyList<Template> GetAll() => _templates;

    /// <summary>
    /// Filters by textbox count with ±1 tolerance.
    /// Always returns at least 3 candidates — falls back to nearest-match if filter is too tight.
    /// </summary>
    public IReadOnlyList<Template> FilterBySchema(int textboxCount, bool hasImage, bool hasTable)
    {
        const int Tolerance = 1;

        var filtered = _templates.Where(t =>
        {
            var textboxMatch = textboxCount >= (t.MinTextboxes - Tolerance)
                            && textboxCount <= (t.MaxTextboxes + Tolerance);

            // Don't exclude templates just because the slide has an image —
            // unless the template requires an image slot we can't fill
            var imageOk = !hasImage || t.SupportsImage
                       || !t.Slots.Any(s => s.Type == "image" && s.Required);

            var tableOk = !hasTable || t.SupportsTable
                       || !t.Slots.Any(s => s.Type == "table" && s.Required);

            return textboxMatch && imageOk && tableOk;
        }).ToList();

        _logger.LogInformation(
            "Template filter: {Total} → {Filtered} (textboxes={Count}±{Tol})",
            _templates.Count, filtered.Count, textboxCount, Tolerance);

        // Safety net — always give LLM2 at least 3 options to choose from
        if (filtered.Count < 3)
        {
            _logger.LogWarning("Too few templates after filter, relaxing to nearest-match");
            filtered = _templates
                .OrderBy(t => Math.Abs((t.MinTextboxes + t.MaxTextboxes) / 2.0 - textboxCount))
                .Take(6)
                .ToList();
        }

        return filtered.AsReadOnly();
    }

    public Template? GetById(string id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : _templates.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
}
