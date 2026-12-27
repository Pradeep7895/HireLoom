using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;
using Recruitment.Infrastructure.Audit;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Xunit;

namespace Recruitment.UnitTests;

public class AuditExplorerTests : IDisposable
{
    private readonly string _dbPath;
    private readonly TestDbFactory _factory;

    public AuditExplorerTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"ira_audit_{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<RecruitmentDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=False")
            .Options;
        _factory = new TestDbFactory(options);
        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
    }

    [Fact]
    public void AuditActionClassifier_IdentifiesFailuresAndBadges()
    {
        Assert.True(AuditActionClassifier.IsFailure("ResumeUploadFailed"));
        Assert.True(AuditActionClassifier.IsFailure("ResumeReprocessFailed"));
        Assert.True(AuditActionClassifier.IsFailure("LoginFailed"));
        Assert.True(AuditActionClassifier.IsFailure("ProcessingError"));
        Assert.False(AuditActionClassifier.IsFailure("ResumeUploaded"));
        Assert.False(AuditActionClassifier.IsFailure("EvaluationCompleted"));

        Assert.Equal("bg-danger", AuditActionClassifier.BadgeClass("LoginFailed"));
        Assert.Equal("bg-danger", AuditActionClassifier.BadgeClass("JobDescriptionDeleted"));
        Assert.Equal("bg-success", AuditActionClassifier.BadgeClass("EvaluationCompleted"));
        Assert.Equal("bg-warning text-dark", AuditActionClassifier.BadgeClass("JobDescriptionClosed"));
        Assert.Equal("bg-primary", AuditActionClassifier.BadgeClass("CandidateProfileUpdated"));
    }

    [Fact]
    public async Task InMemoryAuditLogger_FiltersPaginatesFacetsAndTraces()
    {
        var logger = new InMemoryAuditLogger(NullLogger<InMemoryAuditLogger>.Instance);
        var cid = Guid.NewGuid().ToString();

        await logger.LogAsync(new AuditEntry("alice", "CandidateRegistered", "AppUser", "alice", "Sign up"));
        await Task.Delay(5);
        await logger.LogAsync(new AuditEntry("alice", "ResumeUploaded", "Resume", "r1", "cv.pdf"));
        await Task.Delay(5);
        await logger.LogAsync(new AuditEntry("admin", "ResumeUploadFailed", "Resume", "r2", "corrupt pdf"));
        await Task.Delay(5);
        await logger.LogAsync(new AuditEntry("admin", "RecruiterNoteAdded", "Candidate", cid, "Strong SQL"));
        await Task.Delay(5);
        await logger.LogAsync(new AuditEntry("bob", "LoginFailed", "AppUser", "bob", "Invalid password."));

        var (failures, failTotal, overallFail) = await logger.QueryAsync(new AuditQueryDto { FailuresOnly = true, Page = 1, PageSize = 10 });
        Assert.Equal(2, failTotal);
        Assert.Equal(2, overallFail);
        Assert.Equal(2, failures.Count);

        var (page1, total, _) = await logger.QueryAsync(new AuditQueryDto { Page = 1, PageSize = 2 });
        Assert.Equal(5, total);
        Assert.Equal(2, page1.Count);

        var (searchHits, searchTotal, _) = await logger.QueryAsync(new AuditQueryDto { Search = "Strong SQL" });
        Assert.Equal(1, searchTotal);
        Assert.Equal(cid, searchHits[0].EntityId);

        var facets = await logger.GetFacetsAsync();
        Assert.Contains("LoginFailed", facets.Actions);
        Assert.Contains("Candidate", facets.EntityTypes);
        Assert.NotEmpty(facets.RecentEntities);

        var actorTrace = await logger.GetTraceAsync(null, null, "alice");
        Assert.Equal(2, actorTrace.Count);
        Assert.Equal("CandidateRegistered", actorTrace[0].Action); // chronological oldest -> newest
        Assert.Equal("ResumeUploaded", actorTrace[1].Action);
    }

    [Fact]
    public async Task SqliteAuditLogger_FiltersPaginatesFacetsAndTraces()
    {
        var logger = new SqliteAuditLogger(_factory, NullLogger<SqliteAuditLogger>.Instance);
        var jid = Guid.NewGuid().ToString();

        await logger.LogAsync(new AuditEntry("admin", "JobDescriptionCreated", "JobDescription", jid, "Backend Role"));
        await Task.Delay(15);
        await logger.LogAsync(new AuditEntry("admin", "JobDescriptionUpdated", "JobDescription", jid, "Updated skills"));
        await Task.Delay(15);
        await logger.LogAsync(new AuditEntry("admin", "JobDescriptionClosed", "JobDescription", jid, "Filled"));
        await Task.Delay(15);
        await logger.LogAsync(new AuditEntry("hacker", "LoginFailed", "AppUser", "hacker", "Unknown username."));

        var reader = new SqliteAuditLogger(_factory, NullLogger<SqliteAuditLogger>.Instance);

        var (onlyClosed, closedTotal, allFailures) = await reader.QueryAsync(new AuditQueryDto { Action = "JobDescriptionClosed" });
        Assert.Equal(1, closedTotal);
        Assert.Equal(1, allFailures);
        Assert.Equal("Filled", onlyClosed[0].Details);

        var (errRows, errTotal, _) = await reader.QueryAsync(new AuditQueryDto { FailuresOnly = true });
        Assert.Equal(1, errTotal);
        Assert.Equal("LoginFailed", errRows[0].Action);

        var (paged, totalAll, _) = await reader.QueryAsync(new AuditQueryDto { Page = 2, PageSize = 2 });
        Assert.Equal(4, totalAll);
        Assert.Equal(2, paged.Count);

        var facets = await reader.GetFacetsAsync();
        Assert.Equal(4, facets.Actions.Count);
        Assert.Contains("JobDescription", facets.EntityTypes);

        var trace = await reader.GetTraceAsync("JobDescription", jid, null);
        Assert.Equal(3, trace.Count);
        Assert.Equal("JobDescriptionCreated", trace[0].Action);
        Assert.Equal("JobDescriptionUpdated", trace[1].Action);
        Assert.Equal("JobDescriptionClosed", trace[2].Action);
    }

    public void Dispose()
    {
        try { if (File.Exists(_dbPath)) File.Delete(_dbPath); } catch { }
    }

    private sealed class TestDbFactory : IDbContextFactory<RecruitmentDbContext>
    {
        private readonly DbContextOptions<RecruitmentDbContext> _options;
        public TestDbFactory(DbContextOptions<RecruitmentDbContext> options) => _options = options;
        public RecruitmentDbContext CreateDbContext() => new(_options);
    }
}
