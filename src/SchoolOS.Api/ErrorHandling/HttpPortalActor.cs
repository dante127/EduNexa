using System.Security.Claims;
using SchoolOS.Application.Portals;
using SchoolOS.Infrastructure.Identity;

namespace SchoolOS.Api.ErrorHandling;

/// <summary>
/// Resolves the portal actor from the authenticated principal. Parent vs student is decided by
/// role only — the actual parent-child relationship is always re-checked in the database by
/// <see cref="PortalScopeResolver"/>, so a stale role can never widen access.
/// </summary>
public sealed class HttpPortalActor(IHttpContextAccessor accessor) : IPortalActor
{
    public Guid? UserId
    {
        get
        {
            var value = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? accessor.HttpContext?.User.FindFirstValue("sub");
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public bool IsParent => IsInRole(SchoolOsRoles.Parent);

    public bool IsStudent => IsInRole(SchoolOsRoles.Student);

    private bool IsInRole(string role) =>
        accessor.HttpContext?.User.Identity?.IsAuthenticated == true
        && accessor.HttpContext.User.IsInRole(role);
}
