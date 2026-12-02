using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Finance;

namespace SchoolOS.Application.Finance;

public sealed record DiscountGrantDto(
    Guid Id,
    Guid StudentId,
    Guid AcademicYearId,
    string Kind,
    string ValueType,
    decimal Value,
    string Reason,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAt,
    DateOnly StartsOn,
    DateOnly? EndsOn);

internal static class DiscountMapping
{
    public static DiscountGrantDto ToDto(this DiscountGrant grant) =>
        new(
            grant.Id,
            grant.StudentId,
            grant.AcademicYearId,
            grant.Kind,
            grant.ValueType,
            grant.Value,
            grant.Reason,
            grant.ApprovedByUserId,
            grant.ApprovedAt,
            grant.StartsOn,
            grant.EndsOn);
}

public sealed record ListDiscountGrantsQuery(Guid? StudentId, Guid? AcademicYearId)
    : IRequest<List<DiscountGrantDto>>;

public sealed class ListDiscountGrantsHandler(IAppDbContext db)
    : IRequestHandler<ListDiscountGrantsQuery, List<DiscountGrantDto>>
{
    public async Task<List<DiscountGrantDto>> Handle(ListDiscountGrantsQuery request, CancellationToken cancellationToken)
    {
        var query = db.DiscountGrants.AsNoTracking().AsQueryable();
        if (request.StudentId is Guid studentId)
        {
            query = query.Where(grant => grant.StudentId == studentId);
        }
        if (request.AcademicYearId is Guid yearId)
        {
            query = query.Where(grant => grant.AcademicYearId == yearId);
        }

        var grants = await query.OrderByDescending(grant => grant.StartsOn).ToListAsync(cancellationToken);
        return grants.Select(DiscountMapping.ToDto).ToList();
    }
}

public sealed record CreateDiscountGrantCommand(
    Guid StudentId,
    Guid AcademicYearId,
    string Kind,
    string ValueType,
    decimal Value,
    string Reason,
    DateOnly StartsOn,
    DateOnly? EndsOn) : IRequest<DiscountGrantDto>;

public sealed class CreateDiscountGrantValidator : AbstractValidator<CreateDiscountGrantCommand>
{
    public CreateDiscountGrantValidator()
    {
        RuleFor(x => x.Kind).Must(kind => kind is "Scholarship" or "Sibling" or "StaffChild" or "Exemption" or "Other")
            .WithMessage("Kind must be Scholarship, Sibling, StaffChild, Exemption, or Other.");
        RuleFor(x => x.ValueType).Must(type => type is "Percent" or "Amount")
            .WithMessage("ValueType must be Percent or Amount.");
        RuleFor(x => x.Value).GreaterThan(0);
        RuleFor(x => x.Value)
            .LessThanOrEqualTo(100)
            .When(x => x.ValueType == "Percent")
            .WithMessage("A percentage discount cannot exceed 100.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.EndsOn)
            .Must((command, endsOn) => endsOn is null || endsOn >= command.StartsOn)
            .WithMessage("End date cannot be before the start date.");
    }
}

public sealed class CreateDiscountGrantHandler(IAppDbContext db, IFinanceActor actor)
    : IRequestHandler<CreateDiscountGrantCommand, DiscountGrantDto>
{
    public async Task<DiscountGrantDto> Handle(CreateDiscountGrantCommand request, CancellationToken cancellationToken)
    {
        _ = await db.Students.SingleOrDefaultAsync(student => student.Id == request.StudentId, cancellationToken)
            ?? throw new NotFoundException("Student", request.StudentId);
        _ = await db.AcademicYears.SingleOrDefaultAsync(year => year.Id == request.AcademicYearId, cancellationToken)
            ?? throw new NotFoundException("AcademicYear", request.AcademicYearId);

        // Q3: discounts require approval. Accountants record the request; admins approve.
        // Until approved the grant exists but is excluded from invoice generation.
        var entity = new DiscountGrant
        {
            Id = Guid.NewGuid(),
            StudentId = request.StudentId,
            AcademicYearId = request.AcademicYearId,
            Kind = request.Kind,
            ValueType = request.ValueType,
            Value = request.Value,
            Reason = request.Reason,
            StartsOn = request.StartsOn,
            EndsOn = request.EndsOn
        };

        if (actor.CanApproveDiscounts)
        {
            entity.ApprovedByUserId = actor.UserId;
            entity.ApprovedAt = DateTimeOffset.UtcNow;
        }

        db.DiscountGrants.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return entity.ToDto();
    }
}

public sealed record ApproveDiscountGrantCommand(Guid Id) : IRequest<DiscountGrantDto>;

public sealed class ApproveDiscountGrantHandler(IAppDbContext db, IFinanceActor actor)
    : IRequestHandler<ApproveDiscountGrantCommand, DiscountGrantDto>
{
    public async Task<DiscountGrantDto> Handle(ApproveDiscountGrantCommand request, CancellationToken cancellationToken)
    {
        if (!actor.CanApproveDiscounts || actor.UserId is not Guid actorId)
        {
            throw new ConflictException("discount_approval_not_allowed", "Only an administrator can approve discounts.");
        }

        var grant = await db.DiscountGrants.SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("DiscountGrant", request.Id);
        if (grant.ApprovedAt is not null)
        {
            throw new ConflictException("discount_already_approved", "This discount is already approved.");
        }

        grant.ApprovedByUserId = actorId;
        grant.ApprovedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return grant.ToDto();
    }
}
