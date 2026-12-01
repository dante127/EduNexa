namespace SchoolOS.Application.Academics;

public interface IAcademicsActor
{
    Guid? UserId { get; }

    bool IsPrivileged { get; }

    bool CanApprove { get; }

    bool CanPublish { get; }
}
