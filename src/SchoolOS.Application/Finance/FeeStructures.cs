using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Finance;

namespace SchoolOS.Application.Finance;

public sealed record FeeStructureDto(
    Guid Id,
    Guid AcademicYearId,
    Guid GradeLevelId,
    string FeeType,
    string Name,
    decimal Amount,
    bool IsActive);

internal static class FinanceMapping
{
    public static FeeStructureDto ToDto(this FeeStructure fee) =>
        new(fee.Id, fee.AcademicYearId, fee.GradeLevelId, fee.FeeType, fee.Name, fee.Amount, fee.IsActive);
}

public sealed record ListFeeStructuresQuery(Guid? AcademicYearId, Guid? GradeLevelId)
    : IRequest<List<FeeStructureDto>>;

public sealed class ListFeeStructuresHandler(IAppDbContext db)
    : IRequestHandler<ListFeeStructuresQuery, List<FeeStructureDto>>
{
    public async Task<List<FeeStructureDto>> Handle(ListFeeStructuresQuery request, CancellationToken cancellationToken)
    {
        var query = db.FeeStructures.AsNoTracking().AsQueryable();
        if (request.AcademicYearId is Guid yearId)
        {
            query = query.Where(fee => fee.AcademicYearId == yearId);
        }
        if (request.GradeLevelId is Guid gradeId)
        {
            query = query.Where(fee => fee.GradeLevelId == gradeId);
        }

        var fees = await query
            .OrderBy(fee => fee.GradeLevelId)
            .ThenBy(fee => fee.FeeType)
            .ThenBy(fee => fee.Name)
            .ToListAsync(cancellationToken);
        return fees.Select(FinanceMapping.ToDto).ToList();
    }
}

public sealed record CreateFeeStructureCommand(
    Guid AcademicYearId,
    Guid GradeLevelId,
    string FeeType,
    string Name,
    decimal Amount) : IRequest<FeeStructureDto>;

public sealed class CreateFeeStructureValidator : AbstractValidator<CreateFeeStructureCommand>
{
    public CreateFeeStructureValidator()
    {
        RuleFor(x => x.FeeType).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Amount).GreaterThan(0);
    }
}

public sealed class CreateFeeStructureHandler(IAppDbContext db)
    : IRequestHandler<CreateFeeStructureCommand, FeeStructureDto>
{
    public async Task<FeeStructureDto> Handle(CreateFeeStructureCommand request, CancellationToken cancellationToken)
    {
        _ = await db.AcademicYears.SingleOrDefaultAsync(year => year.Id == request.AcademicYearId, cancellationToken)
            ?? throw new NotFoundException("AcademicYear", request.AcademicYearId);
        _ = await db.GradeLevels.SingleOrDefaultAsync(level => level.Id == request.GradeLevelId, cancellationToken)
            ?? throw new NotFoundException("GradeLevel", request.GradeLevelId);

        var duplicate = await db.FeeStructures.AnyAsync(
            fee => fee.AcademicYearId == request.AcademicYearId
                && fee.GradeLevelId == request.GradeLevelId
                && fee.Name == request.Name,
            cancellationToken);
        if (duplicate)
        {
            throw new ConflictException("duplicate_fee_structure", "A fee with this name already exists for the year and grade.");
        }

        var entity = new FeeStructure
        {
            Id = Guid.NewGuid(),
            AcademicYearId = request.AcademicYearId,
            GradeLevelId = request.GradeLevelId,
            FeeType = request.FeeType,
            Name = request.Name,
            Amount = request.Amount,
            IsActive = true
        };

        db.FeeStructures.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return entity.ToDto();
    }
}

public sealed record UpdateFeeStructureCommand(Guid Id, string FeeType, string Name, decimal Amount, bool IsActive)
    : IRequest<FeeStructureDto>;

public sealed class UpdateFeeStructureValidator : AbstractValidator<UpdateFeeStructureCommand>
{
    public UpdateFeeStructureValidator()
    {
        RuleFor(x => x.FeeType).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Amount).GreaterThan(0);
    }
}

public sealed class UpdateFeeStructureHandler(IAppDbContext db)
    : IRequestHandler<UpdateFeeStructureCommand, FeeStructureDto>
{
    public async Task<FeeStructureDto> Handle(UpdateFeeStructureCommand request, CancellationToken cancellationToken)
    {
        var fee = await db.FeeStructures.SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("FeeStructure", request.Id);

        fee.FeeType = request.FeeType;
        fee.Name = request.Name;
        fee.Amount = request.Amount;
        fee.IsActive = request.IsActive;

        await db.SaveChangesAsync(cancellationToken);
        return fee.ToDto();
    }
}

public sealed record DeleteFeeStructureCommand(Guid Id) : IRequest<Unit>;

public sealed class DeleteFeeStructureHandler(IAppDbContext db)
    : IRequestHandler<DeleteFeeStructureCommand, Unit>
{
    public async Task<Unit> Handle(DeleteFeeStructureCommand request, CancellationToken cancellationToken)
    {
        var fee = await db.FeeStructures.SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("FeeStructure", request.Id);

        var used = await db.InvoiceLines.AnyAsync(line => line.SourceFeeStructureId == fee.Id, cancellationToken);
        if (used)
        {
            throw new ConflictException("fee_structure_in_use", "This fee has already been invoiced; deactivate it instead.");
        }

        db.FeeStructures.Remove(fee);
        await db.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
