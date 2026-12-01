using System.Security.Claims;
using SchoolOS.Application.Academics;
using SchoolOS.Infrastructure.Identity;

namespace SchoolOS.Api.ErrorHandling;

public sealed class HttpAcademicsActor(IHttpContextAccessor accessor) : IAcademicsActor
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    public Guid? UserId
    {
        get
        {
            var raw = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public bool IsPrivileged
    {
        get
        {
            var roles = User?.FindAll(ClaimTypes.Role).Select(c => c.Value).ToHashSet() ?? [];
            return roles.Contains(SchoolOsRoles.SchoolAdmin) || roles.Contains(SchoolOsRoles.SuperAdmin);
        }
    }

    public bool CanApprove
    {
        get
        {
            var roles = User?.FindAll(ClaimTypes.Role).Select(c => c.Value).ToHashSet() ?? [];
            return IsPrivileged
                || roles.Contains(SchoolOsRoles.Principal);
        }
    }

    public bool CanPublish
    {
        get
        {
            var roles = User?.FindAll(ClaimTypes.Role).Select(c => c.Value).ToHashSet() ?? [];
            return IsPrivileged
                || roles.Contains(SchoolOsRoles.Principal);
        }
    }
}
