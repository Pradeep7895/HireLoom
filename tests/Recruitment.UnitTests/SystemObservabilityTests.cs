using Microsoft.EntityFrameworkCore;
using Recruitment.Application.DTOs;
using Recruitment.Infrastructure.AI;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Xunit;

namespace Recruitment.UnitTests;

public class SystemObservabilityTests : IDisposable
{
    private readonly string _dbPath;
    private readonly TestDbFactory _factory;

    public SystemObservabilityTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"ira_sys_{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<RecruitmentDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=False")
            .Options;
        _factory = new TestDbFactory(options);
    }

    [Fact]
    public void AiFeatureClassifier_InfersExpectedFeatures()
    {
        Assert.Equal("ConnectionTest", AiFeatureClassifier.InferFeature("You are a health check assistant.", "Reply with OK only."));
        Assert.Equal("ResumeParser", AiFeatureClassifier.InferFeature("You are a resume parser.", "cv"));
        Assert.Equal("JdGenerator", AiFeatureClassifier.InferFeature("Generate a structured job description.", "dev"));
        Assert.Equal("CareerCoach", AiFeatureClassifier.InferFeature("You are an AI career coach.", "tips"));
        Assert.Equal("InterviewKit", AiFeatureClassifier.InferFeature("Generate interview questions.", "role"));
        Assert.Equal("Ranking", AiFeatureClassifier.InferFeature("Perform candidate ranking.", "list"));
        Assert.Equal("JobMatching", AiFeatureClassifier.InferFeature("Evaluate fit score.", "cand"));
        Assert.Equal("LlmCompletion", AiFeatureClassifier.InferFeature("General assistant", "hi"));
    }

    [Fact]
    public async Task InMemoryAiUsageLogger_StoresAndOrdersDescending()
    {
        var logger = new InMemoryAiUsageLogger();
        var t1 = DateTimeOffset.UtcNow.AddMinutes(-2);
        var t2 = DateTimeOffset.UtcNow;

        await logger.LogAsync(new AiUsageEntryDto(Guid.NewGuid(), t1, "ResumeParser", "model-a", 450, true, false, null));
        await logger.LogAsync(new AiUsageEntryDto(Guid.NewGuid(), t2, "JdGenerator", "model-a", 1200, false, true, "timeout"));

        var recent = await logger.GetRecentAsync(10);
        Assert.Equal(2, recent.Count);
        Assert.Equal("JdGenerator", recent[0].Feature);
        Assert.True(recent[0].UsedFallback);
        Assert.Equal(2, (await logger.GetAllAsync()).Count);
    }

    [Fact]
    public async Task SqliteAiUsageLogger_PersistsAcrossInstancesAndTruncatesError()
    {
        await using (var db = _factory.CreateDbContext())
        {
            await RecruitmentDbContext.EnsureSchemaUpgradedAsync(db);
            // Verify idempotency
            await RecruitmentDbContext.EnsureSchemaUpgradedAsync(db);
        }

        var writer = new SqliteAiUsageLogger(_factory);
        var longErr = new string('E', 400);
        await writer.LogAsync(new AiUsageEntryDto(Guid.NewGuid(), DateTimeOffset.UtcNow, "ConnectionTest", "gpt-oss-120b", 320, true, false, null));
        await writer.LogAsync(new AiUsageEntryDto(Guid.NewGuid(), DateTimeOffset.UtcNow.AddSeconds(1), "JobMatching", "gpt-oss-120b", 980, false, true, longErr));

        var reader = new SqliteAiUsageLogger(_factory);
        var items = await reader.GetRecentAsync(10);
        Assert.Equal(2, items.Count);
        Assert.Equal("JobMatching", items[0].Feature);
        Assert.Equal(240, items[0].ErrorSnippet!.Length);
        Assert.Equal("ConnectionTest", items[1].Feature);
        Assert.True(items[1].Success);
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
