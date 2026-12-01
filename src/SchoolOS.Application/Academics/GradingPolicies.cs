using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Academics;

namespace SchoolOS.Application.Academics;

public sealed record GradingPolicyDto(
    Guid Id,
    Guid? GradeLevelId,
    string NameEn,
    string NameAr,
    decimal PassMark,
    string RoundingMode,
    int DisplayDecimals);

internal static class GradingPolicyMapping
{
    public static GradingPolicyDto ToDto(this GradingPolicy policy) =>
        new(
            policy.Id,
            policy.GradeLevelId,
            policy.NameEn,
            policy.NameAr,
            policy.PassMark,
            policy.RoundingMode.ToString(),
            policy.DisplayDecimals);
}

public sealed record ListGradingPoliciesQuery : IRequest<List<GradingPolicyDto>>;

public sealed class ListGradingPoliciesHandler(IAppDbContext db)
    : IRequestHandler<ListGradingPoliciesQuery, List<GradingPolicyDto>>
{
    public async Task<List<GradingPolicyDto>> Handle(
        ListGradingPoliciesQuery request,
        CancellationToken cancellationToken) =>
        (await db.GradingPolicies.AsNoTracking()
            .OrderBy(policy => policy.GradeLevelId.HasValue ? 1 : 0)
            .ThenBy(policy => policy.NameEn)
            .ToListAsync(cancellationToken))
        .Select(policy => policy.ToDto())
        .ToList();
}

public sealed record GetGradingPolicyQuery(Guid Id) : IRequest<GradingPolicyDto>;

public sealed class GetGradingPolicyHandler(IAppDbContext db)
    : IRequestHandler<GetGradingPolicyQuery, GradingPolicyDto>
{
    public async Task<GradingPolicyDto> Handle(GetGradingPolicyQuery request, CancellationToken cancellationToken)
    {
        var policy = await db.GradingPolicies.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("GradingPolicy", request.Id);
        return policy.ToDto();
    }
}

public sealed record CreateGradingPolicyCommand(
    Guid? GradeLevelId,
    string NameEn,
    string NameAr,
    decimal PassMark,
    string RoundingMode,
    int DisplayDecimals) : IRequest<GradingPolicyDto>;

public sealed class CreateGradingPolicyValidator : AbstractValidator<CreateGradingPolicyCommand>
{
    public CreateGradingPolicyValidator()
    {
        RuleFor(x => x.NameEn).NotEmpty().MaximumLength(100);
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PassMark).InclusiveBetween(0, 100);
        RuleFor(x => x.RoundingMode).Must(m => m is "HalfUp" or "HalfEven" or "Floor")
            .WithMessage("RoundingMode must be 'HalfUp', 'HalfEven', or 'Floor'.");
        RuleFor(x => x.DisplayDecimals).InclusiveBetween(0, 2);
    }
}

public sealed class CreateGradingPolicyHandler(IAppDbContext db)
    : IRequestHandler<CreateGradingPolicyCommand, GradingPolicyDto>
{
    public async Task<GradingPolicyDto> Handle(CreateGradingPolicyCommand request, CancellationToken cancellationToken)
    {
        if (request.GradeLevelId is Guid gradeLevelId)
        {
            var levelExists = await db.GradeLevels.AnyAsync(g => g.Id == gradeLevelId, cancellationToken);
            if (!levelExists)
                throw new NotFoundException("GradeLevel", gradeLevelId);
        }

        var duplicate = await db.GradingPolicies.AnyAsync(
            policy => policy.GradeLevelId == request.GradeLevelId, cancellationToken);
        if (duplicate)
        {
            throw new ConflictException(
                "duplicate_grading_policy",
                request.GradeLevelId is null
                    ? "A default grading policy already exists."
                    : "A grading policy for this grade level already exists.");
        }

        var entity = new GradingPolicy
        {
            Id = Guid.NewGuid(),
            GradeLevelId = request.GradeLevelId,
            NameEn = request.NameEn.Trim(),
            NameAr = request.NameAr.Trim(),
            PassMark = request.PassMark,
            RoundingMode = Enum.Parse<RoundingMode>(request.RoundingMode),
            DisplayDecimals = request.DisplayDecimals
        };

        db.GradingPolicies.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return entity.ToDto();
    }
}

public sealed record UpdateGradingPolicyCommand(
    Guid Id,
    Guid? GradeLevelId,
    string NameEn,
    string NameAr,
    decimal PassMark,
    string RoundingMode,
    int DisplayDecimals) : IRequest<GradingPolicyDto>;

public sealed class UpdateGradingPolicyValidator : AbstractValidator<UpdateGradingPolicyCommand>
{
    public UpdateGradingPolicyValidator()
    {
        RuleFor(x => x.NameEn).NotEmpty().MaximumLength(100);
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PassMark).InclusiveBetween(0, 100);
        RuleFor(x => x.RoundingMode).Must(m => m is "HalfUp" or "HalfEven" or "Floor")
            .WithMessage("RoundingMode must be 'HalfUp', 'HalfEven', or 'Floor'.");
        RuleFor(x => x.DisplayDecimals).InclusiveBetween(0, 2);
    }
}

public sealed class UpdateGradingPolicyHandler(IAppDbContext db)
    : IRequestHandler<UpdateGradingPolicyCommand, GradingPolicyDto>
{
    public async Task<GradingPolicyDto> Handle(UpdateGradingPolicyCommand request, CancellationToken cancellationToken)
    {
        var policy = await db.GradingPolicies.SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("GradingPolicy", request.Id);

        if (request.GradeLevelId is Guid gradeLevelId)
        {
            var levelExists = await db.GradeLevels.AnyAsync(g => g.Id == gradeLevelId, cancellationToken);
            if (!levelExists)
                throw new NotFoundException("GradeLevel", gradeLevelId);
        }

        var duplicate = await db.GradingPolicies.AnyAsync(
            p => p.Id != request.Id && p.GradeLevelId == request.GradeLevelId, cancellationToken);
        if (duplicate)
        {
            throw new ConflictException(
                "duplicate_grading_policy",
                request.GradeLevelId is null
                    ? "A default grading policy already exists."
                    : "A grading policy for this grade level already exists.");
        }

        policy.GradeLevelId = request.GradeLevelId;
        policy.NameEn = request.NameEn.Trim();
        policy.NameAr = request.NameAr.Trim();
        policy.PassMark = request.PassMark;
        policy.RoundingMode = Enum.Parse<RoundingMode>(request.RoundingMode);
        policy.DisplayDecimals = request.DisplayDecimals;

        await db.SaveChangesAsync(cancellationToken);
        return policy.ToDto();
    }
}

public sealed record DeleteGradingPolicyCommand(Guid Id) : IRequest;

public sealed class DeleteGradingPolicyHandler(IAppDbContext db)
    : IRequestHandler<DeleteGradingPolicyCommand>
{
    public async Task Handle(DeleteGradingPolicyCommand request, CancellationToken cancellationToken)
    {
        var policy = await db.GradingPolicies.SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("GradingPolicy", request.Id);
        db.GradingPolicies.Remove(policy);
        await db.SaveChangesAsync(cancellationToken);
    }
}
