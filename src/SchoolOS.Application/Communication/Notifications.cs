using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Application.Portals;
using SchoolOS.Domain.Communication;

namespace SchoolOS.Application.Communication;

public sealed record NotificationDto(
    Guid Id,
    string Kind,
    string TitleEn,
    string TitleAr,
    string BodyEn,
    string BodyAr,
    string? LinkPath,
    DateTimeOffset CreatedAt,
    bool IsRead);

/// <summary>The signed-in user's own notification center (all roles).</summary>
public sealed record ListMyNotificationsQuery(int Page = 1, int PageSize = 25, bool UnreadOnly = false)
    : IRequest<PagedResult<NotificationDto>>;

public sealed class ListMyNotificationsHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<ListMyNotificationsQuery, PagedResult<NotificationDto>>
{
    public async Task<PagedResult<NotificationDto>> Handle(ListMyNotificationsQuery request, CancellationToken cancellationToken)
    {
        if (actor.UserId is not Guid userId)
        {
            return new PagedResult<NotificationDto>([], 1, request.PageSize, 0);
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 100 ? 25 : request.PageSize;

        var query = db.Notifications.AsNoTracking().Where(notification => notification.UserId == userId);
        if (request.UnreadOnly)
        {
            query = query.Where(notification => notification.ReadAt == null);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(notification => notification.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<NotificationDto>(
            rows.Select(notification => new NotificationDto(
                notification.Id,
                notification.Kind.ToString(),
                notification.TitleEn,
                notification.TitleAr,
                notification.BodyEn,
                notification.BodyAr,
                notification.LinkPath,
                notification.CreatedAt,
                notification.ReadAt is not null)).ToList(),
            page,
            pageSize,
            total);
    }
}

public sealed record MarkNotificationReadCommand(Guid Id) : IRequest<bool>;

public sealed class MarkNotificationReadHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<MarkNotificationReadCommand, bool>
{
    public async Task<bool> Handle(MarkNotificationReadCommand request, CancellationToken cancellationToken)
    {
        if (actor.UserId is not Guid userId)
        {
            throw new NotFoundException("Notification", request.Id);
        }

        // Ownership is part of the filter: another user's id is indistinguishable from a missing one.
        var notification = await db.Notifications
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id && candidate.UserId == userId, cancellationToken)
            ?? throw new NotFoundException("Notification", request.Id);

        if (notification.ReadAt is null)
        {
            notification.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }
}

public sealed record MarkAllNotificationsReadCommand : IRequest<int>;

public sealed class MarkAllNotificationsReadHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<MarkAllNotificationsReadCommand, int>
{
    public async Task<int> Handle(MarkAllNotificationsReadCommand request, CancellationToken cancellationToken)
    {
        if (actor.UserId is not Guid userId)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        var unread = await db.Notifications
            .Where(notification => notification.UserId == userId && notification.ReadAt == null)
            .ToListAsync(cancellationToken);

        foreach (var notification in unread)
        {
            notification.ReadAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        return unread.Count;
    }
}

public sealed record NotificationPreferencesDto(
    string PreferredLocale,
    bool EmailEnabled,
    bool InAppEnabled,
    bool AbsenceAlerts,
    bool GradeAlerts,
    bool FinanceAlerts,
    bool AnnouncementAlerts);

public sealed record GetNotificationPreferencesQuery : IRequest<NotificationPreferencesDto>;

public sealed class GetNotificationPreferencesHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<GetNotificationPreferencesQuery, NotificationPreferencesDto>
{
    public async Task<NotificationPreferencesDto> Handle(GetNotificationPreferencesQuery request, CancellationToken cancellationToken)
    {
        if (actor.UserId is not Guid userId)
        {
            return new NotificationPreferencesDto("en", true, true, true, true, true, true);
        }

        var preferences = await db.NotificationPreferences.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

        return preferences is null
            ? new NotificationPreferencesDto("en", true, true, true, true, true, true)
            : new NotificationPreferencesDto(
                preferences.PreferredLocale,
                preferences.EmailEnabled,
                preferences.InAppEnabled,
                preferences.AbsenceAlerts,
                preferences.GradeAlerts,
                preferences.FinanceAlerts,
                preferences.AnnouncementAlerts);
    }
}

public sealed record UpdateNotificationPreferencesCommand(
    string? PreferredLocale,
    bool EmailEnabled,
    bool InAppEnabled,
    bool AbsenceAlerts,
    bool GradeAlerts,
    bool FinanceAlerts,
    bool AnnouncementAlerts) : IRequest<NotificationPreferencesDto>;

public sealed class UpdateNotificationPreferencesValidator : AbstractValidator<UpdateNotificationPreferencesCommand>
{
    public UpdateNotificationPreferencesValidator()
    {
        RuleFor(x => x.PreferredLocale)
            .Must(locale => locale is null or "en" or "ar")
            .WithMessage("PreferredLocale must be 'en' or 'ar'.");
    }
}

public sealed class UpdateNotificationPreferencesHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<UpdateNotificationPreferencesCommand, NotificationPreferencesDto>
{
    public async Task<NotificationPreferencesDto> Handle(
        UpdateNotificationPreferencesCommand request,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not Guid userId)
        {
            throw new NotFoundException("PortalUser", "anonymous");
        }

        var preferences = await db.NotificationPreferences
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

        if (preferences is null)
        {
            preferences = new NotificationPreference { Id = Guid.NewGuid(), UserId = userId };
            db.NotificationPreferences.Add(preferences);
        }

        preferences.PreferredLocale = request.PreferredLocale ?? preferences.PreferredLocale;
        preferences.EmailEnabled = request.EmailEnabled;
        preferences.InAppEnabled = request.InAppEnabled;
        preferences.AbsenceAlerts = request.AbsenceAlerts;
        preferences.GradeAlerts = request.GradeAlerts;
        preferences.FinanceAlerts = request.FinanceAlerts;
        preferences.AnnouncementAlerts = request.AnnouncementAlerts;

        await db.SaveChangesAsync(cancellationToken);

        return new NotificationPreferencesDto(
            preferences.PreferredLocale,
            preferences.EmailEnabled,
            preferences.InAppEnabled,
            preferences.AbsenceAlerts,
            preferences.GradeAlerts,
            preferences.FinanceAlerts,
            preferences.AnnouncementAlerts);
    }
}
