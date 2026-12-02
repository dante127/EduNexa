using System.Security.Claims;
using SchoolOS.Application.Finance;
using SchoolOS.Infrastructure.Identity;

namespace SchoolOS.Api.ErrorHandling;

/// <summary>Resolves the finance actor from the authenticated principal (claims-based).</summary>
public sealed class HttpFinanceActor(IHttpContextAccessor accessor) : IFinanceActor
{
    private static readonly string[] ApprovalRoles =
    [
        SchoolOsRoles.SuperAdmin,
        SchoolOsRoles.SchoolAdmin
    ];

    public Guid? UserId
    {
        get
        {
            var value = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? accessor.HttpContext?.User.FindFirstValue("sub");
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public bool CanApproveDiscounts => IsInRole(ApprovalRoles);

    public bool CanApproveRefunds => IsInRole(ApprovalRoles);

    private bool IsInRole(string[] roles) =>
        accessor.HttpContext?.User.Identity?.IsAuthenticated == true
        && roles.Any(role => accessor.HttpContext.User.IsInRole(role));
}
