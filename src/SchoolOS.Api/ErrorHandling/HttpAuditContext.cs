using System.Security.Claims;
using SchoolOS.Application.Common;

namespace SchoolOS.Api.ErrorHandling;

/// <summary>
/// Supplies the actor/IP/correlation id for audit entries written by the persistence layer
/// (docs/security-plan.md §9). Read from the current request; falls back to nulls for
/// non-HTTP flows so background work still records an entry.
/// </summary>
public sealed class HttpAuditContext(IHttpContextAccessor accessor) : IAuditContext
{
    public Guid? ActorUserId
    {
        get
        {
            var value = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.FindFirstValue("sub");
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public string? ActorDisplay
    {
        get
        {
            var email = User?.FindFirstValue(ClaimTypes.Email) ?? User?.FindFirstValue("email");
            var name = User?.FindFirstValue(ClaimTypes.Name) ?? User?.FindFirstValue("name");
            return string.IsNullOrWhiteSpace(name) ? email : name;
        }
    }

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? CorrelationId
    {
        get
        {
            var context = accessor.HttpContext;
            if (context is null)
            {
                return null;
            }

            // Serilog request logging already tags the trace; reuse it so audit rows can be
            // joined to application logs.
            return context.TraceIdentifier;
        }
    }

    private ClaimsPrincipal? User => accessor.HttpContext?.User;
}
