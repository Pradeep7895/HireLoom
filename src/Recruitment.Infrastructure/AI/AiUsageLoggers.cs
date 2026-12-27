using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.DTOs;
using Recruitment.Infrastructure.Persistence.Sqlite;

namespace Recruitment.Infrastructure.AI;

/// <summary>Infers a friendly feature tag from the LLM system prompt so telemetry groups cleanly without changing callers.</summary>
public static class AiFeatureClassifier
{
    public static string InferFeature(string? systemPrompt, string? userPrompt)
    {
        var s = systemPrompt ?? string.Empty;
        if (s.Contains("health check", StringComparison.OrdinalIgnoreCase)
            || string.Equals(userPrompt?.Trim(), "Reply with OK only.", StringComparison.OrdinalIgnoreCase))
            return "ConnectionTest";
        if (s.Contains("resume parser", StringComparison.OrdinalIgnoreCase)
            || s.Contains("extract structured candidate", StringComparison.OrdinalIgnoreCase))
            return "ResumeParser";
        if (s.Contains("job description", StringComparison.OrdinalIgnoreCase)
            || s.Contains("structured job description", StringComparison.OrdinalIgnoreCase))
            return "JdGenerator";
        if (s.Contains("career coach", StringComparison.OrdinalIgnoreCase)
            || s.Contains("ATS", StringComparison.OrdinalIgnoreCase)
            || s.Contains("mock interview", StringComparison.OrdinalIgnoreCase))
            return "CareerCoach";
        if (s.Contains("interview question", StringComparison.OrdinalIgnoreCase))
            return "InterviewKit";
        if (s.Contains("ranking", StringComparison.OrdinalIgnoreCase))
            return "Ranking";
        if (s.Contains("match", StringComparison.OrdinalIgnoreCase)
            || s.Contains("fit score", StringComparison.OrdinalIgnoreCase)
            || s.Contains("evaluate", StringComparison.OrdinalIgnoreCase))
            return "JobMatching";
        return "LlmCompletion";
    }
}

public class InMemoryAiUsageLogger : IAiUsageLogger
{
    private readonly ConcurrentQueue<AiUsageEntryDto> _entries = new();

    public Task LogAsync(AiUsageEntryDto entry, CancellationToken cancellationToken = default)
    {
        _entries.Enqueue(entry);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AiUsageEntryDto>> GetRecentAsync(int count = 50, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AiUsageEntryDto> items = _entries
            .OrderByDescending(e => e.TimestampUtc)
            .Take(Math.Max(1, count))
            .ToList();
        return Task.FromResult(items);
    }

    public Task<IReadOnlyList<AiUsageEntryDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AiUsageEntryDto> items = _entries
            .OrderByDescending(e => e.TimestampUtc)
            .ToList();
        return Task.FromResult(items);
    }
}

public class SqliteAiUsageLogger : IAiUsageLogger
{
    private readonly IDbContextFactory<RecruitmentDbContext> _dbFactory;

    public SqliteAiUsageLogger(IDbContextFactory<RecruitmentDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task LogAsync(AiUsageEntryDto entry, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        db.AiUsageLogs.Add(new AiUsageLogRow
        {
            Id = entry.Id == Guid.Empty ? Guid.NewGuid() : entry.Id,
            TimestampUtc = entry.TimestampUtc.ToUnixTimeMilliseconds(),
            Feature = entry.Feature,
            Model = entry.Model,
            DurationMs = entry.DurationMs,
            Success = entry.Success,
            UsedFallback = entry.UsedFallback,
            ErrorSnippet = entry.ErrorSnippet is { Length: > 240 } ? entry.ErrorSnippet[..240] : entry.ErrorSnippet
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiUsageEntryDto>> GetRecentAsync(int count = 50, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.AiUsageLogs.AsNoTracking()
            .OrderByDescending(x => x.TimestampUtc)
            .Take(Math.Max(1, count))
            .ToListAsync(cancellationToken);

        return rows.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<AiUsageEntryDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.AiUsageLogs.AsNoTracking()
            .OrderByDescending(x => x.TimestampUtc)
            .ToListAsync(cancellationToken);

        return rows.Select(ToDto).ToList();
    }

    private static AiUsageEntryDto ToDto(AiUsageLogRow r) => new(
        r.Id,
        DateTimeOffset.FromUnixTimeMilliseconds(r.TimestampUtc),
        r.Feature,
        r.Model,
        r.DurationMs,
        r.Success,
        r.UsedFallback,
        r.ErrorSnippet);
}
