using System.Net;
using System.Text.Json;
using Virgil.Api.Models;

namespace Virgil.Api.Middleware;

public sealed class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;
    private readonly IWebHostEnvironment _env;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public GlobalExceptionMiddleware(
        RequestDelegate next,
        ILogger<GlobalExceptionMiddleware> logger,
        IWebHostEnvironment env)
    {
        _next   = next;
        _logger = logger;
        _env    = env;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await _next(ctx);
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            _logger.LogInformation("Request cancelled: {Path}", ctx.Request.Path);
            ctx.Response.StatusCode = 499;
        }
        catch (TimeoutException ex)
        {
            _logger.LogError(ex, "Request timed out");
            await WriteError(ctx, HttpStatusCode.GatewayTimeout,
                "The AI model took too long to respond. Try again.", null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Upstream error (Ollama?)");
            await WriteError(ctx, HttpStatusCode.BadGateway,
                "Could not reach the AI service. Ensure Ollama is running on localhost:11434.",
                _env.IsDevelopment() ? ex.Message : null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception on {Method} {Path}",
                ctx.Request.Method, ctx.Request.Path);

            await WriteError(ctx, HttpStatusCode.InternalServerError,
                "An unexpected error occurred.",
                _env.IsDevelopment() ? ex.ToString() : null);
        }
    }

    private static async Task WriteError(
        HttpContext ctx,
        HttpStatusCode code,
        string message,
        string? details)
    {
        if (ctx.Response.HasStarted) return;

        ctx.Response.StatusCode  = (int)code;
        ctx.Response.ContentType = "application/json";

        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new ApiError
        {
            StatusCode = (int)code,
            Message    = message,
            Details    = details,
            RequestId  = ctx.TraceIdentifier
        }, JsonOpts));
    }
}
