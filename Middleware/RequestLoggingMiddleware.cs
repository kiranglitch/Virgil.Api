using System.Diagnostics;

namespace Virgil.Api.Middleware;

public sealed class RequestLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestLoggingMiddleware> _logger;

    public RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
    {
        _next   = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        var sw = Stopwatch.StartNew();
        try   { await _next(ctx); }
        finally
        {
            sw.Stop();
            var level = ctx.Response.StatusCode >= 500 ? LogLevel.Error
                      : ctx.Response.StatusCode >= 400 ? LogLevel.Warning
                      : LogLevel.Information;

            _logger.Log(level,
                "{Method} {Path} → {Status} ({Ms}ms)",
                ctx.Request.Method,
                ctx.Request.Path + ctx.Request.QueryString,
                ctx.Response.StatusCode,
                sw.ElapsedMilliseconds);
        }
    }
}
