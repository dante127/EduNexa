using System.Globalization;
using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Audit;

namespace SchoolOS.Application.Reports;

public sealed record AuditEntryDto(
    Guid Id,
    Guid? ActorUserId,
    string? ActorDisplay,
    string Action,
    string Module,
    string EntityType,
    string EntityId,
    string Changes,
    string? IpAddress,
    string? CorrelationId,
    DateTimeOffset CreatedAt);

public sealed record ListAuditEntriesQuery(
    string? Actor,
    string? Module,
    string? EntityType,
    string? EntityId,
    string? Action,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<AuditEntryDto>>;

/// <summary>
/// Audit explorer (M9): filter the append-only trail by actor, module, entity, action and
/// time window. Read-only by construction — there is no update or delete path for audit rows
/// anywhere in the codebase (docs/security-plan.md §9).
/// </summary>
public sealed class ListAuditEntriesHandler(IAppDbContext db)
    : IRequestHandler<ListAuditEntriesQuery, PagedResult<AuditEntryDto>>
{
    public async Task<PagedResult<AuditEntryDto>> Handle(
        ListAuditEntriesQuery request,
        CancellationToken cancellationToken)
    {
        var query = db.AuditLogs.AsNoTracking().AsQueryable();

        var actor = request.Actor?.Trim();
        if (!string.IsNullOrEmpty(actor))
        {
            query = query.Where(entry =>
                (entry.ActorDisplay != null && entry.ActorDisplay.ToLower().Contains(actor.ToLower()))
                || (entry.ActorUserId != null && entry.ActorUserId.ToString() == actor));
        }

        if (!string.IsNullOrWhiteSpace(request.Module))
        {
            var module = request.Module.Trim();
            query = query.Where(entry => entry.Module == module);
        }

        if (!string.IsNullOrWhiteSpace(request.EntityType))
        {
            var entityType = request.EntityType.Trim();
            query = query.Where(entry => entry.EntityType == entityType);
        }

        if (!string.IsNullOrWhiteSpace(request.EntityId))
        {
            var entityId = request.EntityId.Trim();
            query = query.Where(entry => entry.EntityId == entityId);
        }

        if (!string.IsNullOrWhiteSpace(request.Action))
        {
            var action = request.Action.Trim();
            query = query.Where(entry => entry.Action == action);
        }

        if (request.From is DateTimeOffset from)
        {
            query = query.Where(entry => entry.CreatedAt >= from);
        }

        if (request.To is DateTimeOffset to)
        {
            query = query.Where(entry => entry.CreatedAt <= to);
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 200 ? 50 : request.PageSize;

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(entry => new AuditEntryDto(
                entry.Id,
                entry.ActorUserId,
                entry.ActorDisplay,
                entry.Action,
                entry.Module,
                entry.EntityType,
                entry.EntityId,
                entry.Changes,
                entry.IpAddress,
                entry.CorrelationId,
                entry.CreatedAt))
            .ToListAsync(cancellationToken);

        return new PagedResult<AuditEntryDto>(items, page, pageSize, total);
    }
}

public sealed record AuditFilterOptionsDto(
    List<string> Actions,
    List<string> Modules,
    List<string> EntityTypes);

public sealed record GetAuditFilterOptionsQuery : IRequest<AuditFilterOptionsDto>;

public sealed class GetAuditFilterOptionsHandler(IAppDbContext db)
    : IRequestHandler<GetAuditFilterOptionsQuery, AuditFilterOptionsDto>
{
    public async Task<AuditFilterOptionsDto> Handle(
        GetAuditFilterOptionsQuery request,
        CancellationToken cancellationToken)
    {
        var actions = await db.AuditLogs.AsNoTracking()
            .Select(entry => entry.Action)
            .Distinct()
            .OrderBy(action => action)
            .ToListAsync(cancellationToken);

        var modules = await db.AuditLogs.AsNoTracking()
            .Select(entry => entry.Module)
            .Distinct()
            .OrderBy(module => module)
            .ToListAsync(cancellationToken);

        var entityTypes = await db.AuditLogs.AsNoTracking()
            .Select(entry => entry.EntityType)
            .Distinct()
            .OrderBy(type => type)
            .ToListAsync(cancellationToken);

        return new AuditFilterOptionsDto(actions, modules, entityTypes);
    }
}

public sealed record AuditEntryExportQuery(string Locale, ListAuditEntriesQuery Filter)
    : IRequest<ReportExportFile>;

/// <summary>
/// Audit trail export. Uses the same row cap and audit-of-the-export rule as the report
/// exports, but renders the audit shape rather than a <see cref="ReportTableDto"/>.
/// </summary>
public sealed class ExportAuditEntriesHandler(
    IMediator mediator,
    IReportExporter exporter,
    IAuditEventWriter auditEvents)
    : IRequestHandler<AuditEntryExportQuery, ReportExportFile>
{
    public const int MaxRows = 10_000;

    public async Task<ReportExportFile> Handle(
        AuditEntryExportQuery request,
        CancellationToken cancellationToken)
    {
        var filter = request.Filter;
        var first = await mediator.Send(filter with { Page = 1, PageSize = 200 }, cancellationToken);

        if (first.Total > MaxRows)
        {
            throw new ConflictException(
                "export_too_large",
                $"This filter matches {first.Total} audit entries; narrow it to {MaxRows} or fewer to export.");
        }

        var rows = first.Items.ToList();
        var page = 1;
        while (rows.Count < first.Total)
        {
            page++;
            var next = await mediator.Send(filter with { Page = page, PageSize = 200 }, cancellationToken);
            if (next.Items.Count == 0)
            {
                break;
            }

            rows.AddRange(next.Items);
        }

        var arabic = string.Equals(request.Locale, "ar", StringComparison.OrdinalIgnoreCase);
        var table = new ReportTableDto(
            "audit-trail",
            "Audit trail",
            "سجل التدقيق",
            null,
            null,
            [
                new ReportColumn("createdAt", "When", "الوقت"),
                new ReportColumn("actor", "Actor", "المستخدم"),
                new ReportColumn("action", "Action", "الإجراء"),
                new ReportColumn("module", "Module", "الوحدة"),
                new ReportColumn("entityType", "Entity", "الكيان"),
                new ReportColumn("entityId", "Entity id", "معرف الكيان"),
                new ReportColumn("ipAddress", "IP", "عنوان IP"),
                new ReportColumn("correlationId", "Correlation", "الارتباط"),
                new ReportColumn("changes", "Changes", "التغييرات")
            ],
            new PagedResult<Dictionary<string, string?>>(
                rows.Select(entry => new Dictionary<string, string?>
                {
                    ["createdAt"] = entry.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    ["actor"] = entry.ActorDisplay ?? entry.ActorUserId?.ToString() ?? "system",
                    ["action"] = entry.Action,
                    ["module"] = entry.Module,
                    ["entityType"] = entry.EntityType,
                    ["entityId"] = entry.EntityId,
                    ["ipAddress"] = entry.IpAddress,
                    ["correlationId"] = entry.CorrelationId,
                    ["changes"] = Compact(entry.Changes)
                }).ToList(),
                1,
                rows.Count,
                rows.Count));

        var context = new ReportExportContext(arabic ? "ar" : "en", "SchoolOS", DateTimeOffset.UtcNow);
        var stamp = context.GeneratedAt.ToString("yyyyMMdd");

        await auditEvents.WriteEventAsync(
            "Export",
            "AuditLog",
            "audit-trail",
            JsonSerializer.Serialize(new { locale = context.Locale, rows = rows.Count }),
            cancellationToken);

        return new ReportExportFile(
            $"audit-trail-{stamp}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            exporter.ToXlsx(table, context),
            null);
    }

    private static string Compact(string changes)
    {
        if (string.IsNullOrWhiteSpace(changes) || changes == "{}")
        {
            return string.Empty;
        }

        // The column is JSON; flatten one level so a spreadsheet cell stays readable.
        try
        {
            using var document = JsonDocument.Parse(changes);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return changes;
            }

            var parts = document.RootElement.EnumerateObject()
                .Select(property => $"{property.Name}={property.Value.ToString()}");
            return string.Join("; ", parts);
        }
        catch (JsonException)
        {
            return changes;
        }
    }
}
