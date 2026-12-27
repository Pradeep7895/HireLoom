using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Services;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.ValueObjects;
using Recruitment.Infrastructure.Persistence;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Xunit;

namespace Recruitment.UnitTests;

public class RecruiterWorkflowTests : IDisposable
{
    private readonly string _dbPath;
    private readonly TestDbFactory _factory;

    public RecruiterWorkflowTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"ira_b3_{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<RecruitmentDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=False")
            .Options;
        _factory = new TestDbFactory(options);
        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
    }

    [Fact]
    public void JobDescription_Lifecycle_UpdatesAndTogglesOpen()
    {
        var jd = new JobDescription("Backend Dev", "Old text", "Core", 2);
        jd.AddRequiredSkill(new Skill("C#"));
        Assert.True(jd.IsOpen);

        jd.UpdateDetails("Senior Backend Engineer", "New structured text", "Platform", 5,
            new[] { "C#", "Azure", "c#" }, new[] { "Docker" });

        Assert.Equal("Senior Backend Engineer", jd.Title);
        Assert.Equal("Platform", jd.Department);
        Assert.Equal(5, jd.MinYearsExperience);
        Assert.Equal(2, jd.RequiredSkills.Count);
        Assert.Single(jd.PreferredSkills);

        jd.SetOpen(false);
        Assert.False(jd.IsOpen);
        jd.SetOpen(true);
        Assert.True(jd.IsOpen);
    }

    [Fact]
    public async Task JobDescriptionGenerator_ParsesLiveJsonAndFallsBackCleanly()
    {
        // Live response wrapped in markdown code fences
        var liveLlm = new FakeLlm(true, """
            ```json
            {
              "title": "Staff .NET Architect",
              "department": "Platform",
              "minYearsExperience": 8,
              "requiredSkills": ["C#", "ASP.NET Core", "Azure"],
              "preferredSkills": ["Kubernetes"],
              "rawText": "Full JD body"
            }
            ```
            """);
        var genLive = new JobDescriptionGenerator(liveLlm, NullLogger<JobDescriptionGenerator>.Instance);
        var draft = await genLive.GenerateAsync("Staff .NET architect, 8 yrs, Azure");
        Assert.False(draft.UsedAiFallback);
        Assert.Equal("Staff .NET Architect", draft.Title);
        Assert.Equal(8, draft.MinYearsExperience);
        Assert.Contains("Azure", draft.RequiredSkills);

        // Offline fallback
        var genOffline = new JobDescriptionGenerator(new FakeLlm(false, ""), NullLogger<JobDescriptionGenerator>.Instance);
        var fallback = await genOffline.GenerateAsync("Senior .NET dev, 5 yrs, Azure, Docker");
        Assert.True(fallback.UsedAiFallback);
        Assert.Equal(5, fallback.MinYearsExperience);
        Assert.Contains("Azure", fallback.RequiredSkills);
        Assert.Contains("Docker", fallback.RequiredSkills);
    }

    [Fact]
    public async Task SqliteRepository_RoundTripsJobIsOpenStatsAndDeletesCascade()
    {
        var repo = new SqliteTalentRepository(_factory);
        var cand = new Candidate("Asha", "asha@test.local");
        await repo.AddCandidateAsync(cand);

        var jd = new JobDescription("Cloud Engineer", "Azure + Docker", "Infra", 4);
        jd.AddRequiredSkill(new Skill("Azure"));
        jd.SetOpen(false);
        await repo.AddJobDescriptionAsync(jd);

        await repo.SaveJobAsync(cand.Id, jd.Id);
        await repo.AddApplicationAsync(new JobApplication(cand.Id, cand.FullName, jd.Id, jd.Title, 88, "asha"));

        var eval = new CandidateEvaluation(cand.Id, cand.FullName, jd.Id, new FitScore(88));
        await repo.SaveEvaluationAsync(eval);

        var ranking = new CandidateRanking(jd.Id, jd.Title);
        ranking.SetCandidates(new[]
        {
            new RankedCandidate { CandidateId = cand.Id, CandidateName = cand.FullName, Rank = 1, Score = new FitScore(88), Recommendation = RecommendationLevel.StrongShortlist, Justification = "Great" }
        });
        await repo.SaveRankingAsync(ranking);

        var reader = new SqliteTalentRepository(_factory);
        var loaded = await reader.GetJobDescriptionAsync(jd.Id);
        Assert.NotNull(loaded);
        Assert.False(loaded!.IsOpen);

        var savedCounts = await reader.GetAllSavedJobCountsAsync();
        Assert.Equal(1, savedCounts[jd.Id]);
        Assert.Single(await reader.ListAllEvaluationsAsync());
        Assert.Single(await reader.ListAllRankingsAsync());

        // Cascade delete
        await reader.DeleteJobDescriptionAsync(jd.Id);
        Assert.Null(await reader.GetJobDescriptionAsync(jd.Id));
        Assert.Null(await reader.GetRankingForJobAsync(jd.Id));
        Assert.Empty(await reader.ListApplicationsAsync(jd.Id));
        Assert.Empty(await reader.ListAllEvaluationsAsync());
        Assert.Empty(await reader.GetAllSavedJobCountsAsync());
    }

    [Fact]
    public async Task InMemoryRepository_DeleteJobDescriptionCascadesProperly()
    {
        var repo = new InMemoryTalentRepository();
        var cand = new Candidate("Vikram");
        await repo.AddCandidateAsync(cand);
        var jd = new JobDescription("SRE", "Linux");
        await repo.AddJobDescriptionAsync(jd);
        await repo.SaveJobAsync(cand.Id, jd.Id);
        await repo.AddApplicationAsync(new JobApplication(cand.Id, cand.FullName, jd.Id, jd.Title, 75, "vikram"));

        var counts = await repo.GetAllSavedJobCountsAsync();
        Assert.Equal(1, counts[jd.Id]);

        await repo.DeleteJobDescriptionAsync(jd.Id);
        Assert.Null(await repo.GetJobDescriptionAsync(jd.Id));
        Assert.Empty(await repo.ListApplicationsAsync(jd.Id));
        Assert.Empty(await repo.GetAllSavedJobCountsAsync());
    }

    public void Dispose()
    {
        try { if (File.Exists(_dbPath)) File.Delete(_dbPath); } catch { }
    }

    private sealed class FakeLlm : ITextGenerationService
    {
        public bool IsLive { get; }
        private readonly string _response;
        public FakeLlm(bool isLive, string response) { IsLive = isLive; _response = response; }
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
            Task.FromResult(_response);
    }

    private sealed class TestDbFactory : IDbContextFactory<RecruitmentDbContext>
    {
        private readonly DbContextOptions<RecruitmentDbContext> _options;
        public TestDbFactory(DbContextOptions<RecruitmentDbContext> options) => _options = options;
        public RecruitmentDbContext CreateDbContext() => new(_options);
    }
}
