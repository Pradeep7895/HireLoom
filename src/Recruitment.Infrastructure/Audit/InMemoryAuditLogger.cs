using System.Collections.Concurrent;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Recruitment.Infrastructure.Audit;

/// <summary>
/// Captures the audit trail in memory and mirrors every entry to the logging pipeline
/// (which flows to Application Insights when configured). Provides auditability & monitoring.
/// </summary>
public class InMemoryAuditLogger : IAuditLogger
{
    private readonly ConcurrentQueue<AuditEntry> _entries = new();
    private readonly ILogger<InMemoryAuditLogger> _logger;

    public InMemoryAuditLogger(ILogger<InMemoryAuditLogger> logger) => _logger = logger;

    public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        _entries.Enqueue(entry);
        _logger.LogInformation("AUDIT {Actor} {Action} {EntityType}#{EntityId} {Details}",
            entry.Actor, entry.Action, entry.EntityType, entry.EntityId, entry.Details);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count = 100, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AuditEntry> recent = _entries
            .Reverse()
            .Take(Math.Max(1, count))
            .ToList();
        return Task.FromResult(recent);
    }

    public Task<(IReadOnlyList<AuditEntry> Items, int TotalCount, int FailureCount)> QueryAsync(
        AuditQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var all = _entries.ToList();
        var failureCount = all.Count(e => AuditActionClassifier.IsFailure(e.Action));

        IEnumerable<AuditEntry> filtered = all;
        if (!string.IsNullOrWhiteSpace(query.Action))
            filtered = filtered.Where(e => string.Equals(e.Action, query.Action.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(query.EntityType))
            filtered = filtered.Where(e => string.Equals(e.EntityType, query.EntityType.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(query.EntityId))
            filtered = filtered.Where(e => string.Equals(e.EntityId, query.EntityId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(query.Actor))
            filtered = filtered.Where(e => e.Actor.Contains(query.Actor.Trim(), StringComparison.OrdinalIgnoreCase));
        if (query.FromUtc is { } from)
            filtered = filtered.Where(e => e.CreatedAtUtc >= from);
        if (query.ToUtc is { } to)
            filtered = filtered.Where(e => e.CreatedAtUtc <= to);
        if (query.FailuresOnly)
            filtered = filtered.Where(e => AuditActionClassifier.IsFailure(e.Action));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var s = query.Search.Trim();
            filtered = filtered.Where(e =>
                e.Actor.Contains(s, StringComparison.OrdinalIgnoreCase)
                || e.Action.Contains(s, StringComparison.OrdinalIgnoreCase)
                || e.EntityType.Contains(s, StringComparison.OrdinalIgnoreCase)
                || (e.EntityId?.Contains(s, StringComparison.OrdinalIgnoreCase) == true)
                || (e.Details?.Contains(s, StringComparison.OrdinalIgnoreCase) == true));
        }

        var ordered = filtered.OrderByDescending(e => e.CreatedAtUtc).ToList();
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 5000);
        IReadOnlyList<AuditEntry> items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return Task.FromResult((items, ordered.Count, failureCount));
    }

    public Task<AuditFacetsDto> GetFacetsAsync(CancellationToken cancellationToken = default)
    {
        var all = _entries.OrderByDescending(e => e.CreatedAtUtc).ToList();
        var actions = all.Select(e => e.Action).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var entityTypes = all.Select(e => e.EntityType).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var chips = all
            .Where(e => !string.IsNullOrWhiteSpace(e.EntityId))
            .GroupBy(e => $"{e.EntityType}|{e.EntityId}", StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .Select(g =>
            {
                var first = g.First();
                var shortId = first.EntityId!.Length > 10 ? first.EntityId[..8] + "…" : first.EntityId;
                return new AuditEntityChipDto(first.EntityType, first.EntityId, $"{first.EntityType}: {shortId}");
            })
            .ToList();

        return Task.FromResult(new AuditFacetsDto(actions, entityTypes, chips));
    }

    public Task<IReadOnlyList<AuditEntry>> GetTraceAsync(
        string? entityType,
        string? entityId,
        string? actor,
        CancellationToken cancellationToken = default)
    {
        IEnumerable<AuditEntry> q = _entries;
        if (!string.IsNullOrWhiteSpace(entityType))
            q = q.Where(e => string.Equals(e.EntityType, entityType.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(entityId))
            q = q.Where(e => string.Equals(e.EntityId, entityId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(actor))
            q = q.Where(e => string.Equals(e.Actor, actor.Trim(), StringComparison.OrdinalIgnoreCase));

        IReadOnlyList<AuditEntry> trace = q.OrderBy(e => e.CreatedAtUtc).ToList();
        return Task.FromResult(trace);
    }
}
