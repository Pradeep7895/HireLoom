using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Common;
using Recruitment.Domain.Entities;

namespace Recruitment.Infrastructure.Persistence.Sqlite;

/// <summary>Durable SQLite implementation of <see cref="IAuditLogger"/> with filtering, facets, and entity tracing.</summary>
public class SqliteAuditLogger : IAuditLogger
{
    private static readonly PropertyInfo EntityIdProp =
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Instance | BindingFlags.Public)!;

    private static readonly PropertyInfo EntityCreatedProp =
        typeof(Entity).GetProperty(nameof(Entity.CreatedAtUtc), BindingFlags.Instance | BindingFlags.Public)!;

    private readonly IDbContextFactory<RecruitmentDbContext> _dbFactory;
    private readonly ILogger<SqliteAuditLogger> _logger;

    public SqliteAuditLogger(IDbContextFactory<RecruitmentDbContext> dbFactory, ILogger<SqliteAuditLogger> logger)
    {
        _dbFactory = dbFactory;
        _logger = logger;
    }

    public async Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        db.AuditEntries.Add(new AuditEntryRow
        {
            Id = entry.Id,
            TimestampUtc = entry.CreatedAtUtc.ToUnixTimeMilliseconds(),
            Actor = entry.Actor,
            Action = entry.Action,
            EntityType = entry.EntityType,
            EntityId = entry.EntityId,
            Details = entry.Details
        });
        await db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("AUDIT {Actor} {Action} {EntityType}#{EntityId} {Details}",
            entry.Actor, entry.Action, entry.EntityType, entry.EntityId, entry.Details);
    }

    public async Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count = 100, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.AuditEntries.AsNoTracking()
            .OrderByDescending(x => x.TimestampUtc)
            .Take(Math.Max(1, count))
            .ToListAsync(cancellationToken);

        return rows.Select(ToEntity).ToList();
    }

    public async Task<(IReadOnlyList<AuditEntry> Items, int TotalCount, int FailureCount)> QueryAsync(
        AuditQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        IQueryable<AuditEntryRow> baseQ = db.AuditEntries.AsNoTracking();
        if (query.FromUtc is { } from)
        {
            var fromMs = from.ToUnixTimeMilliseconds();
            baseQ = baseQ.Where(x => x.TimestampUtc >= fromMs);
        }

        if (query.ToUtc is { } to)
        {
            var toMs = to.ToUnixTimeMilliseconds();
            baseQ = baseQ.Where(x => x.TimestampUtc <= toMs);
        }

        var rows = await baseQ.OrderByDescending(x => x.TimestampUtc).ToListAsync(cancellationToken);
        var failureCount = rows.Count(r => AuditActionClassifier.IsFailure(r.Action));

        IEnumerable<AuditEntryRow> filtered = rows;
        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var a = query.Action.Trim();
            filtered = filtered.Where(r => string.Equals(r.Action, a, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            var et = query.EntityType.Trim();
            filtered = filtered.Where(r => string.Equals(r.EntityType, et, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.EntityId))
        {
            var eid = query.EntityId.Trim();
            filtered = filtered.Where(r => string.Equals(r.EntityId, eid, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.Actor))
        {
            var actor = query.Actor.Trim();
            filtered = filtered.Where(r => r.Actor.Contains(actor, StringComparison.OrdinalIgnoreCase));
        }

        if (query.FailuresOnly)
        {
            filtered = filtered.Where(r => AuditActionClassifier.IsFailure(r.Action));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var s = query.Search.Trim();
            filtered = filtered.Where(r =>
                r.Actor.Contains(s, StringComparison.OrdinalIgnoreCase)
                || r.Action.Contains(s, StringComparison.OrdinalIgnoreCase)
                || r.EntityType.Contains(s, StringComparison.OrdinalIgnoreCase)
                || (r.EntityId?.Contains(s, StringComparison.OrdinalIgnoreCase) == true)
                || (r.Details?.Contains(s, StringComparison.OrdinalIgnoreCase) == true));
        }

        var matched = filtered.ToList();
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 5000);
        var items = matched.Skip((page - 1) * pageSize).Take(pageSize).Select(ToEntity).ToList();

        return (items, matched.Count, failureCount);
    }

    public async Task<AuditFacetsDto> GetFacetsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.AuditEntries.AsNoTracking()
            .OrderByDescending(x => x.TimestampUtc)
            .ToListAsync(cancellationToken);

        var actions = rows.Select(r => r.Action).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var entityTypes = rows.Select(r => r.EntityType).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var chips = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.EntityId))
            .GroupBy(r => $"{r.EntityType}|{r.EntityId}", StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .Select(g =>
            {
                var first = g.First();
                var shortId = first.EntityId!.Length > 10 ? first.EntityId[..8] + "…" : first.EntityId;
                return new AuditEntityChipDto(first.EntityType, first.EntityId, $"{first.EntityType}: {shortId}");
            })
            .ToList();

        return new AuditFacetsDto(actions, entityTypes, chips);
    }

    public async Task<IReadOnlyList<AuditEntry>> GetTraceAsync(
        string? entityType,
        string? entityId,
        string? actor,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.AuditEntries.AsNoTracking()
            .OrderBy(x => x.TimestampUtc)
            .ToListAsync(cancellationToken);

        IEnumerable<AuditEntryRow> filtered = rows;
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var et = entityType.Trim();
            filtered = filtered.Where(r => string.Equals(r.EntityType, et, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            var eid = entityId.Trim();
            filtered = filtered.Where(r => string.Equals(r.EntityId, eid, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(actor))
        {
            var a = actor.Trim();
            filtered = filtered.Where(r => string.Equals(r.Actor, a, StringComparison.OrdinalIgnoreCase));
        }

        return filtered.Select(ToEntity).ToList();
    }

    private static AuditEntry ToEntity(AuditEntryRow r)
    {
        var entry = new AuditEntry(r.Actor, r.Action, r.EntityType, r.EntityId, r.Details);
        EntityIdProp.SetValue(entry, r.Id);
        EntityCreatedProp.SetValue(entry, DateTimeOffset.FromUnixTimeMilliseconds(r.TimestampUtc));
        return entry;
    }
}
