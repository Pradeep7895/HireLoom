using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Infrastructure.Configuration;
using Recruitment.Infrastructure.Persistence.Sqlite;

namespace Recruitment.Api.Controllers;

/// <summary>Administrator-only AI Observability, System Health, Vector Index Maintenance &amp; DB Backup API.</summary>
[ApiController]
[Route("api/admin/system")]
[Authorize(Policy = RecruitmentPolicies.Administrators)]
public class AdminSystemController : ControllerBase
{
    private readonly LlmOptions _llmOptions;
    private readonly SqliteOptions _sqliteOptions;
    private readonly BlobStorageOptions _blobOptions;
    private readonly ITextGenerationService _llm;
    private readonly IAiUsageLogger _aiUsage;
    private readonly IAuditLogger _audit;
    private readonly ITalentRepository _repository;
    private readonly IEmbeddingGenerator _embeddings;
    private readonly IVectorStore _vectorStore;
    private readonly IUserStore _users;
    private readonly ICurrentUser _currentUser;
    private readonly IDbContextFactory<RecruitmentDbContext>? _dbFactory;

    public AdminSystemController(
        LlmOptions llmOptions,
        SqliteOptions sqliteOptions,
        BlobStorageOptions blobOptions,
        ITextGenerationService llm,
        IAiUsageLogger aiUsage,
        IAuditLogger audit,
        ITalentRepository repository,
        IEmbeddingGenerator embeddings,
        IVectorStore vectorStore,
        IUserStore users,
        ICurrentUser currentUser,
        IServiceProvider serviceProvider)
    {
        _llmOptions = llmOptions;
        _sqliteOptions = sqliteOptions;
        _blobOptions = blobOptions;
        _llm = llm;
        _aiUsage = aiUsage;
        _audit = audit;
        _repository = repository;
        _embeddings = embeddings;
        _vectorStore = vectorStore;
        _users = users;
        _currentUser = currentUser;
        _dbFactory = serviceProvider.GetService<IDbContextFactory<RecruitmentDbContext>>();
    }

    /// <summary>Returns AI telemetry, storage &amp; vector health, 14-day activity, action breakdown, and recruiter leaderboard.</summary>
    [HttpGet("overview")]
    public async Task<ActionResult<SystemObservabilityOverviewDto>> Overview(CancellationToken ct)
    {
        // ----- 1. AI Observability (NEVER exposes ApiKey) -----
        var allAi = await _aiUsage.GetAllAsync(ct);
        var totalCalls = allAi.Count;
        var liveSuccess = allAi.Count(x => x.Success && !x.UsedFallback);
        var fallbackOrErr = totalCalls - liveSuccess;
        var liveRate = totalCalls > 0 ? Math.Round(liveSuccess * 100.0 / totalCalls, 1) : (_llm.IsLive ? 100.0 : 0.0);
        var avgLatency = totalCalls > 0 ? Math.Round(allAi.Average(x => x.DurationMs), 0) : 0;

        var byFeature = allAi
            .GroupBy(x => x.Feature, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => new AiFeatureStatsDto(
                g.Key,
                g.Count(),
                g.Count(x => x.Success && !x.UsedFallback),
                g.Count(x => !x.Success || x.UsedFallback),
                Math.Round(g.Average(x => x.DurationMs), 0)))
            .ToList();

        var endpointHost = "Not configured";
        if (!string.IsNullOrWhiteSpace(_llmOptions.Endpoint) && Uri.TryCreate(_llmOptions.Endpoint, UriKind.Absolute, out var uri))
        {
            endpointHost = uri.Host;
        }

        var aiStatus = new AiProviderStatusDto(
            _llmOptions.Provider,
            endpointHost,
            string.IsNullOrWhiteSpace(_llmOptions.Model) ? "None (fallback)" : _llmOptions.Model,
            _llm.IsLive,
            totalCalls,
            liveSuccess,
            fallbackOrErr,
            liveRate,
            avgLatency,
            byFeature,
            allAi.Take(25).ToList());

        // ----- 2. Storage, Table Counts & Vector Index Health -----
        var dbBytes = GetDatabaseFileSizeBytes();
        var (blobCount, blobBytes) = GetBlobFolderUsage();

        var candidates = await _repository.ListCandidatesAsync(ct);
        var candidateIds = candidates.Select(c => c.Id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var tableCounts = new List<TableCountDto>();
        var indexedCandidates = 0;

        if (_dbFactory is not null)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            tableCounts.Add(new("Users", await db.Users.CountAsync(ct)));
            tableCounts.Add(new("Candidates", await db.Candidates.CountAsync(ct)));
            tableCounts.Add(new("Resumes", await db.Resumes.CountAsync(ct)));
            tableCounts.Add(new("JobDescriptions", await db.JobDescriptions.CountAsync(ct)));
            tableCounts.Add(new("Applications", await db.Applications.CountAsync(ct)));
            tableCounts.Add(new("SavedJobs", await db.SavedJobs.CountAsync(ct)));
            tableCounts.Add(new("RecruiterReviews", await db.RecruiterReviews.CountAsync(ct)));
            tableCounts.Add(new("Evaluations", await db.Evaluations.CountAsync(ct)));
            tableCounts.Add(new("InterviewKits", await db.InterviewKits.CountAsync(ct)));
            tableCounts.Add(new("Rankings", await db.Rankings.CountAsync(ct)));
            tableCounts.Add(new("VectorRecords", await db.VectorRecords.CountAsync(ct)));
            tableCounts.Add(new("AuditEntries", await db.AuditEntries.CountAsync(ct)));
            tableCounts.Add(new("AiUsageLogs", await db.AiUsageLogs.CountAsync(ct)));

            var resumeVectorIds = await db.VectorRecords.AsNoTracking()
                .Where(v => v.Category == nameof(DocumentCategory.CandidateResume))
                .Select(v => v.Id)
                .ToListAsync(ct);
            indexedCandidates = resumeVectorIds.Count(id => candidateIds.Contains(id));
        }

        var missing = Math.Max(0, candidates.Count - indexedCandidates);
        var storage = new StorageHealthDto(
            FormatBytes(dbBytes),
            dbBytes,
            blobCount,
            blobBytes,
            FormatBytes(blobBytes),
            candidates.Count,
            indexedCandidates,
            missing,
            tableCounts);

        // ----- 3. Activity Over Time (14 days), Action Breakdown & Recruiter Leaderboard -----
        var (auditEntries, _, _) = await _audit.QueryAsync(new AuditQueryDto { Page = 1, PageSize = 5000 }, ct);
        var today = DateTime.UtcNow.Date;
        var timeline = Enumerable.Range(0, 14)
            .Select(offset => today.AddDays(-(13 - offset)))
            .Select(day =>
            {
                var dayEntries = auditEntries.Where(e => e.CreatedAtUtc.UtcDateTime.Date == day).ToList();
                return new DailyActivityPointDto(
                    day.ToString("MMM d"),
                    dayEntries.Count(e => e.Action.Contains("Resume", StringComparison.OrdinalIgnoreCase) && !AuditActionClassifier.IsFailure(e.Action)),
                    dayEntries.Count(e => e.Action.Contains("Application", StringComparison.OrdinalIgnoreCase)),
                    dayEntries.Count(e => e.Action.Equals("EvaluationCompleted", StringComparison.OrdinalIgnoreCase)),
                    dayEntries.Count(e => e.Action.Equals("UserLoggedIn", StringComparison.OrdinalIgnoreCase)));
            })
            .ToList();

        var actionBreakdown = auditEntries
            .GroupBy(e => e.Action, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Take(8)
            .Select(g => new ActionCountDto(g.Key, g.Count()))
            .ToList();

        var staffUsers = (await _users.ListAllAsync(ct))
            .Where(u => u.Roles.Any(r =>
                string.Equals(r, RecruitmentRoles.Recruiter, StringComparison.OrdinalIgnoreCase)
                || string.Equals(r, RecruitmentRoles.Administrator, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(u => new[] { u.Username, u.DisplayName })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var leaderboard = auditEntries
            .Where(e => staffUsers.Contains(e.Actor))
            .GroupBy(e => e.Actor, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var resumes = g.Count(e => e.Action is "ResumeUploaded" or "ResumeReprocessed" or "ResumeVersionUploaded");
                var evals = g.Count(e => e.Action == "EvaluationCompleted");
                var reviews = g.Count(e => e.Action is "RecruiterReviewUpdated" or "RecruiterNoteAdded");
                var appsMoved = g.Count(e => e.Action is "ApplicationStatusUpdated" or "ApplicationsBulkUpdated" or "TopCandidatesShortlisted");
                var jobs = g.Count(e => e.Action == "JobDescriptionCreated");
                return new RecruiterLeaderboardRowDto(g.Key, resumes, evals, reviews, appsMoved, jobs, g.Count());
            })
            .OrderByDescending(r => r.TotalActions)
            .ToList();

        return Ok(new SystemObservabilityOverviewDto(aiStatus, storage, timeline, actionBreakdown, leaderboard));
    }

    /// <summary>Pings the configured LLM with a tiny prompt and returns live connectivity status &amp; latency.</summary>
    [HttpPost("test-ai")]
    public async Task<ActionResult<AiConnectionTestResultDto>> TestAiConnection(CancellationToken ct)
    {
        var model = string.IsNullOrWhiteSpace(_llmOptions.Model) ? "unconfigured" : _llmOptions.Model;
        if (!_llm.IsLive)
        {
            return Ok(new AiConnectionTestResultDto(false, false, model, 0,
                "No live LLM provider is configured. Set Llm:Endpoint, Llm:ApiKey, and Llm:Model."));
        }

        var sw = Stopwatch.StartNew();
        try
        {
            var reply = await _llm.CompleteAsync("You are a health check assistant.", "Reply with OK only.", ct);
            sw.Stop();
            var snippet = reply.Trim();
            if (snippet.Length > 60) snippet = snippet[..60] + "…";
            return Ok(new AiConnectionTestResultDto(true, true, model, sw.ElapsedMilliseconds,
                $"Connected in {sw.ElapsedMilliseconds} ms (reply: \"{snippet}\")."));
        }
        catch (Exception ex)
        {
            sw.Stop();
            return Ok(new AiConnectionTestResultDto(false, true, model, sw.ElapsedMilliseconds,
                $"Connection failed after {sw.ElapsedMilliseconds} ms: {ex.Message}"));
        }
    }

    /// <summary>Rebuilds missing candidate vector embeddings so semantic AI search stays complete.</summary>
    [HttpPost("rebuild-embeddings")]
    public async Task<ActionResult<RebuildEmbeddingsResultDto>> RebuildEmbeddings(CancellationToken ct)
    {
        var candidates = await _repository.ListCandidatesAsync(ct);
        var existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_dbFactory is not null)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            existingIds = (await db.VectorRecords.AsNoTracking()
                .Where(v => v.Category == nameof(DocumentCategory.CandidateResume))
                .Select(v => v.Id)
                .ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        var rebuilt = 0;
        var already = 0;
        foreach (var candidate in candidates)
        {
            var vecId = candidate.Id.ToString("N");
            if (existingIds.Contains(vecId))
            {
                already++;
                continue;
            }

            var resume = await _repository.GetLatestResumeForCandidateAsync(candidate.Id, ct);
            var text = !string.IsNullOrWhiteSpace(resume?.RawText)
                ? resume.RawText
                : $"{candidate.FullName}\n{candidate.Headline}\n{candidate.Location}\n" +
                  $"Skills: {string.Join(", ", candidate.Skills.Select(s => s.Name))}";

            var embedding = await _embeddings.GenerateAsync(text, ct);
            await _vectorStore.UpsertAsync(new VectorRecord
            {
                Id = vecId,
                Content = text,
                SourceName = $"Resume: {candidate.FullName}",
                Category = DocumentCategory.CandidateResume,
                Embedding = embedding,
                Metadata = new Dictionary<string, string>
                {
                    ["candidateId"] = candidate.Id.ToString(),
                    ["candidateName"] = candidate.FullName,
                    ["location"] = candidate.Location ?? string.Empty,
                    ["experience"] = candidate.TotalYearsExperience.ToString("0.#"),
                    ["skills"] = string.Join(", ", candidate.Skills.Select(s => s.Name))
                }
            }, ct);
            rebuilt++;
        }

        await _audit.LogAsync(new AuditEntry(_currentUser.Username, "VectorIndexRebuilt", nameof(Candidate), null,
            $"Rebuilt {rebuilt} missing candidate embedding(s) ({already} already indexed)."), ct);

        return Ok(new RebuildEmbeddingsResultDto(candidates.Count, rebuilt, already));
    }

    /// <summary>Creates a consistent SQLite backup snapshot via VACUUM INTO and streams it for download.</summary>
    [HttpGet("backup")]
    public async Task<IActionResult> DownloadBackup(CancellationToken ct)
    {
        if (!_sqliteOptions.IsConfigured || _dbFactory is null)
        {
            return BadRequest(new { message = "SQLite database backup is only available when SQLite persistence is configured." });
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"ira_backup_{Guid.NewGuid():N}.db");
        try
        {
            await using var conn = new SqliteConnection(_sqliteOptions.ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            var escapedPath = tempFile.Replace("'", "''");
            cmd.CommandText = $"VACUUM INTO '{escapedPath}';";
            await cmd.ExecuteNonQueryAsync(ct);

            var bytes = await System.IO.File.ReadAllBytesAsync(tempFile, ct);
            await _audit.LogAsync(new AuditEntry(_currentUser.Username, "DatabaseBackupDownloaded", "Database", null,
                $"Downloaded backup ({FormatBytes(bytes.Length)})."), ct);

            var fileName = $"recruitment-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db";
            return File(bytes, "application/octet-stream", fileName);
        }
        finally
        {
            try { if (System.IO.File.Exists(tempFile)) System.IO.File.Delete(tempFile); } catch { }
        }
    }

    private long GetDatabaseFileSizeBytes()
    {
        if (!_sqliteOptions.IsConfigured) return 0;
        var csb = new SqliteConnectionStringBuilder(_sqliteOptions.ConnectionString);
        if (string.IsNullOrWhiteSpace(csb.DataSource) || csb.DataSource == ":memory:") return 0;
        var full = Path.GetFullPath(csb.DataSource);
        return System.IO.File.Exists(full) ? new FileInfo(full).Length : 0;
    }

    private (int Count, long Bytes) GetBlobFolderUsage()
    {
        var root = Path.IsPathRooted(_blobOptions.LocalPath)
            ? _blobOptions.LocalPath
            : Path.Combine(AppContext.BaseDirectory, _blobOptions.LocalPath);
        if (!Directory.Exists(root)) return (0, 0);

        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        var bytes = files.Sum(f => new FileInfo(f).Length);
        return (files.Length, bytes);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes / (1024.0 * 1024.0):0.00} MB";
    }
}
