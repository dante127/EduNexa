using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SchoolOS.Api.ErrorHandling;

/// <summary>
/// Verifies the antiforgery token on cookie-authenticated endpoints
/// (docs/security-plan.md §2: "the refresh endpoint accepts the cookie — protected by
/// SameSite=Lax + an antiforgery token bound to the session").
///
/// Access tokens travel in the Authorization header, so classic CSRF does not apply to the
/// rest of the API; this filter is only for the endpoints that read the refresh cookie.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ValidateAntiforgeryTokenAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        var logger = context.HttpContext.RequestServices
            .GetRequiredService<ILogger<ValidateAntiforgeryTokenAttribute>>();

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            // Same error shape as the rest of the API so clients handle one contract.
            logger.LogWarning("Antiforgery validation failed for {Path}.", context.HttpContext.Request.Path);

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The antiforgery token is missing or invalid.",
                Type = "https://schoolos.local/errors/invalid_antiforgery_token"
            };
            problem.Extensions["code"] = "invalid_antiforgery_token";

            context.Result = new ObjectResult(problem)
            {
                StatusCode = StatusCodes.Status400BadRequest,
                ContentTypes = { "application/problem+json" }
            };
        }
    }
}
