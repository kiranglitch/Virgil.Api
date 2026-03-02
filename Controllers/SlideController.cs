using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Virgil.Api.Models;
using Virgil.Api.Pipeline;

namespace Virgil.Api.Controllers;

/// <summary>
/// Slide processing endpoints.
///
/// POST /api/slides/process        — standard REST (waits for full result)
/// POST /api/slides/process/stream — SSE (emits live progress events)
/// GET  /api/slides/health         — health check
/// </summary>
[ApiController]
[Route("api/slides")]
[Produces("application/json")]
public sealed class SlideController : ControllerBase
{
    private readonly ISlideProcessingPipeline _pipeline;
    private readonly ILogger<SlideController> _logger;

    private static readonly JsonSerializerOptions SseOpts = new()
    {
        PropertyNamingPolicy   = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public SlideController(
        ISlideProcessingPipeline pipeline,
        ILogger<SlideController> logger)
    {
        _pipeline = pipeline;
        _logger   = logger;
    }

    // ── POST /api/slides/process ──────────────────────────────────────────

    /// <summary>
    /// Standard synchronous endpoint. Blocks until the full pipeline completes.
    /// Good for: testing, Swagger, automated pipelines.
    /// Note: with local Ollama expect 60–120 seconds.
    /// </summary>
    [HttpPost("process")]
    [ProducesResponseType(typeof(ProcessingResponse), 200)]
    [ProducesResponseType(typeof(ApiError), 400)]
    [ProducesResponseType(typeof(ApiError), 500)]
    public async Task<IActionResult> Process(
        [FromBody] ProcessingRequest request,
        CancellationToken ct)
    {
        if (!TryValidate(request, out var err)) return BadRequest(err);

        _logger.LogInformation("[{ReqId}] Process — {Count} elements", request.RequestId, request.Schema.TotalElements);

        var response = await _pipeline.ProcessAsync(request, ct);

        return response.Success ? Ok(response) : StatusCode(500, new ApiError
        {
            StatusCode = 500,
            Message    = response.Error ?? "Pipeline failed",
            RequestId  = request.RequestId
        });
    }

    // ── POST /api/slides/process/stream ───────────────────────────────────

    /// <summary>
    /// Streaming endpoint using Server-Sent Events.
    /// Emits a JSON event after each pipeline stage so the UI shows live progress.
    ///
    /// Wire format:  data: {json}\n\n
    ///
    /// Event types:
    ///   stage_start    → { event, stage, message }
    ///   stage_complete → { event, stage, message, data }
    ///   complete       → { event, stage, message, data: ProcessingResponse }
    ///   error          → { event, stage, message }
    ///
    /// IMPORTANT: client must use fetch() + ReadableStream.
    ///            EventSource only supports GET — this is a POST endpoint.
    /// </summary>
    [HttpPost("process/stream")]
    public async Task ProcessStream(
        [FromBody] ProcessingRequest request,
        CancellationToken ct)
    {
        if (!TryValidate(request, out var err))
        {
            Response.StatusCode  = 400;
            Response.ContentType = "application/json";
            await Response.WriteAsync(JsonSerializer.Serialize(err, SseOpts), ct);
            return;
        }

        // SSE headers — must be set before writing any body bytes
        Response.StatusCode = 200;
        Response.Headers.Append("Content-Type",      "text/event-stream; charset=utf-8");
        Response.Headers.Append("Cache-Control",     "no-cache, no-store");
        Response.Headers.Append("X-Accel-Buffering", "no"); // disables Nginx proxy buffering
        Response.Headers.Append("Connection",        "keep-alive");

        _logger.LogInformation("[{ReqId}] SSE stream opened", request.RequestId);

        try
        {
            await _pipeline.ProcessWithEventsAsync(request, evt => WriteSse(evt, ct), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogInformation("[{ReqId}] SSE cancelled by client", request.RequestId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[{ReqId}] SSE error", request.RequestId);

            try
            {
                await WriteSse(new PipelineEvent
                {
                    Event   = "error",
                    Stage   = string.Empty,
                    Message = ex.Message
                }, CancellationToken.None);
            }
            catch { /* stream may already be closed */ }
        }
    }

    // ── GET /api/slides/health ────────────────────────────────────────────

    [HttpGet("health")]
    [ProducesResponseType(200)]
    public IActionResult Health() => Ok(new
    {
        status    = "ok",
        timestamp = DateTime.UtcNow,
        version   = "1.0.0"
    });

    // ── Private helpers ───────────────────────────────────────────────────

    private async Task WriteSse(PipelineEvent evt, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || !Response.Body.CanWrite) return;

        var json  = JsonSerializer.Serialize(evt, SseOpts);
        var bytes = Encoding.UTF8.GetBytes($"data: {json}\n\n");

        await Response.Body.WriteAsync(bytes, ct);
        await Response.Body.FlushAsync(ct);
    }

    private static bool TryValidate(ProcessingRequest? req, out ApiError error)
    {
        if (req?.Schema is null)
        {
            error = new ApiError { StatusCode = 400, Message = "Request body or Schema is null." };
            return false;
        }

        if (req.Schema.TotalElements == 0 && req.Schema.RawContentArray.Count == 0)
        {
            error = new ApiError
            {
                StatusCode = 400,
                Message    = "Slide is empty. Add content to the slide before analyzing.",
                RequestId  = req.RequestId
            };
            return false;
        }

        error = null!;
        return true;
    }
}
