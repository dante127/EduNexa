using System.Security.Claims;
using SchoolOS.Application.Attendance;
using SchoolOS.Infrastructure.Identity;

namespace SchoolOS.Api.ErrorHandling;

/// <summary>
/// Maps the authenticated principal to the application-layer attendance actor. Privileged
/// roles bypass the teacher-only scope and correction-window rules; teachers do not.
/// </summary>
public sealed class HttpAttendanceActor(IHttpContextAccessor accessor) : IAttendanceActor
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

    public bool IsPrivileged
    {
        get
        {
            var roles = accessor.HttpContext?.User
                .FindAll(ClaimTypes.Role)
                .Select(claim => claim.Value)
                .Concat(accessor.HttpContext?.User.FindAll("role").Select(claim => claim.Value) ?? [])
                ?? [];
            return roles.Contains(SchoolOsRoles.SchoolAdmin)
                || roles.Contains(SchoolOsRoles.SuperAdmin)
                || roles.Contains(SchoolOsRoles.Principal);
        }
    }
}
