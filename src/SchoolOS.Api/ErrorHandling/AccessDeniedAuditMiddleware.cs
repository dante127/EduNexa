using Microsoft.Extensions.DependencyInjection;
using SchoolOS.Application.Common;

namespace SchoolOS.Api.ErrorHandling;

/// <summary>
/// Records forbidden requests as audit events. Authorization failures do not change any
/// entity, so they would otherwise leave no trail (docs/security-plan.md §9).
/// </summary>
public sealed class AccessDeniedAuditMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IServiceScopeFactory scopeFactory)
    {
        await next(context);

        if (context.Response.StatusCode != StatusCodes.Status403Forbidden)
        {
            return;
        }

        using var scope = scopeFactory.CreateScope();
        var auditEvents = scope.ServiceProvider.GetRequiredService<IAuditEventWriter>();

        await auditEvents.WriteEventAsync(
            "AccessDenied",
            "HttpRequest",
            $"{context.Request.Method} {context.Request.Path}",
            "{}",
            context.RequestAborted);
    }
}
