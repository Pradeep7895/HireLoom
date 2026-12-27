using Microsoft.EntityFrameworkCore;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Domain.Common;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Infrastructure.Persistence;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Xunit;

namespace Recruitment.UnitTests;

public class ProfilePolishAndPreferencesTests
{
    [Fact]
    public void Candidate_SocialLinks_RejectsUnsafeSchemes()
    {
        var c = new Candidate("Alice");
        Assert.Throws<DomainException>(() => c.SetSocialLinks(new SocialLinks(GitHubUrl: "javascript:alert(1)")));

        c.SetSocialLinks(new SocialLinks(
            GitHubUrl: "https://github.com/alice",
            LinkedInUrl: "https://linkedin.com/in/alice",
            PortfolioUrl: "https://alice.dev"));

        Assert.Equal("https://github.com/alice", c.SocialLinks.GitHubUrl);
        Assert.Equal("https://linkedin.com/in/alice", c.SocialLinks.LinkedInUrl);
        Assert.Equal("https://alice.dev/", c.SocialLinks.PortfolioUrl);
    }

    [Fact]
    public async Task InMemoryRepo_SavedJobsAndDeleteCandidateData_WorkCleanly()
    {
        var repo = new InMemoryTalentRepository();
        var c = new Candidate("Bob");
        await repo.AddCandidateAsync(c);
        var jobId = Guid.NewGuid();

        await repo.SaveJobAsync(c.Id, jobId);
        Assert.Equal(new[] { jobId }, await repo.ListSavedJobIdsAsync(c.Id));

        await repo.UnsaveJobAsync(c.Id, jobId);
        Assert.Empty(await repo.ListSavedJobIdsAsync(c.Id));

        await repo.SaveJobAsync(c.Id, jobId);
        var resume = new Resume("bob.txt", "resumes/bob.txt");
        resume.MarkParsed(c.Id);
        await repo.AddResumeAsync(resume);

        await repo.DeleteCandidateDataAsync(c.Id);
        Assert.Null(await repo.GetCandidateAsync(c.Id));
        Assert.Empty(await repo.ListResumesForCandidateAsync(c.Id));
        Assert.Empty(await repo.ListSavedJobIdsAsync(c.Id));
    }

    [Fact]
    public async Task Sqlite_PersistsSocialLinksPreferencesBookmarksAndDeletesData()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"ira_pol_{Guid.NewGuid():N}.db");
        try
        {
            var opts = new DbContextOptionsBuilder<RecruitmentDbContext>().UseSqlite($"Data Source={dbPath};Pooling=False").Options;
            var factory = new TestDbFactory(opts);
            await using (var db = factory.CreateDbContext())
            {
                await RecruitmentDbContext.EnsureSchemaUpgradedAsync(db);
            }

            var repo = new SqliteTalentRepository(factory);
            var vecStore = new SqliteVectorStore(factory);

            var c = new Candidate("Maya", "maya@x.com");
            c.SetSocialLinks(new SocialLinks("https://github.com/maya", "https://linkedin.com/in/maya", "https://maya.dev"));
            c.SetJobPreferences(new JobPreferences(WorkMode.Remote, "Staff Engineer", "Remote, India", "30 days", "30-40 LPA", OpenToWork: true));
            await repo.AddCandidateAsync(c);

            var jobId = Guid.NewGuid();
            await repo.SaveJobAsync(c.Id, jobId);
            await vecStore.UpsertAsync(new VectorRecord
            {
                Id = c.Id.ToString("N"),
                Content = "Maya profile",
                SourceName = "Resume: Maya",
                Category = DocumentCategory.CandidateResume,
                Embedding = new float[] { 1f, 0f }
            });

            var reader = new SqliteTalentRepository(factory);
            var loaded = await reader.GetCandidateAsync(c.Id);
            Assert.Equal("https://github.com/maya", loaded!.SocialLinks.GitHubUrl);
            Assert.Equal(WorkMode.Remote, loaded.JobPreferences.PreferredWorkMode);
            Assert.True(loaded.JobPreferences.OpenToWork);
            Assert.Equal("30-40 LPA", loaded.JobPreferences.ExpectedSalaryRange);
            Assert.Equal(new[] { jobId }, await reader.ListSavedJobIdsAsync(c.Id));

            // Delete cascade + vector delete
            await reader.DeleteCandidateDataAsync(c.Id);
            await vecStore.DeleteAsync(c.Id.ToString("N"));
            Assert.Null(await reader.GetCandidateAsync(c.Id));
            Assert.Empty(await reader.ListSavedJobIdsAsync(c.Id));
            Assert.Empty(await vecStore.SearchAsync(new float[] { 1f, 0f }, 5));
        }
        finally
        {
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    private sealed class TestDbFactory : IDbContextFactory<RecruitmentDbContext>
    {
        private readonly DbContextOptions<RecruitmentDbContext> _options;
        public TestDbFactory(DbContextOptions<RecruitmentDbContext> options) => _options = options;
        public RecruitmentDbContext CreateDbContext() => new(_options);
    }
}
