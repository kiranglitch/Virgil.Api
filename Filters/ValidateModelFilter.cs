using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Virgil.Api.Models;

namespace Virgil.Api.Filters;

/// <summary>
/// Returns 400 with validation details automatically when ModelState is invalid.
/// Applied globally in Startup.cs — no boilerplate needed in controllers.
/// </summary>
public sealed class ValidateModelFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.ModelState.IsValid) return;

        var errors = context.ModelState
            .Where(x => x.Value?.Errors.Count > 0)
            .SelectMany(x => x.Value!.Errors.Select(e => $"{x.Key}: {e.ErrorMessage}"))
            .ToList();

        context.Result = new BadRequestObjectResult(new ApiError
        {
            StatusCode = 400,
            Message    = "Validation failed",
            Details    = string.Join("; ", errors),
            RequestId  = context.HttpContext.TraceIdentifier
        });
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}
