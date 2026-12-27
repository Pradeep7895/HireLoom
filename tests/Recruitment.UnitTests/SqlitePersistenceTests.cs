using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.ValueObjects;
using Recruitment.Infrastructure.AI;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Xunit;

namespace Recruitment.UnitTests;

public class SqlitePersistenceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly TestDbFactory _factory;

    public SqlitePersistenceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"ira_unit_{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<RecruitmentDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=False")
            .Options;
        _factory = new TestDbFactory(options);
        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
    }

    [Fact]
    public async Task TalentRepository_RoundTripsAllEntities()
    {
        var repo = new SqliteTalentRepository(_factory);

        var candidate = new Candidate("Priya Nair", "priya@x.com", "+91-999", "Mumbai");
        candidate.AddSkill(new Skill("C#", SkillCategory.Technical, 6));
        candidate.AddExperience(new Experience { Company = "Acme", Role = "Lead", Years = 4 });
        candidate.AddEducation(new Education { Institution = "IIT", Degree = "B.Tech", GraduationYear = 2019 });
        candidate.AddCertification(new Certification { Name = "AZ-204", Issuer = "Microsoft", Year = 2023 });
        await repo.AddCandidateAsync(candidate);

        var resume = new Resume("priya.pdf", "resumes/priya.pdf");
        resume.MarkExtracted("raw text");
        resume.MarkParsed(candidate.Id);
        resume.MarkEmbedded();
        await repo.AddResumeAsync(resume);

        var job = new JobDescription("Senior .NET Dev", "Microservices", "Platform", 4);
        job.AddRequiredSkill(new Skill("C#"));
        job.AddPreferredSkill(new Skill("Docker"));
        await repo.AddJobDescriptionAsync(job);

        var eval = new CandidateEvaluation(candidate.Id, candidate.FullName, job.Id, new FitScore(90));
        eval.AddMatchedSkill("C#");
        eval.AddSkillGap(SkillGap.Missing("Docker", false));
        eval.AddCitation(new Citation("src1", "JD", "Microservices", 0.88));
        eval.SetNarrative("Strong fit.", "Matches C#.");
        eval.ApplyReview(true, "Approved");
        await repo.SaveEvaluationAsync(eval);

        var kit = new InterviewKit(candidate.Id, job.Id);
        kit.Add(new InterviewQuestion { Text = "Explain async/await.", Type = QuestionType.Technical, Difficulty = DifficultyLevel.Medium, EvaluationCriteria = "Clarity" });
        await repo.SaveInterviewKitAsync(kit);

        var ranking = new CandidateRanking(job.Id, job.Title);
        ranking.SetCandidates(new[] { new RankedCandidate { CandidateId = candidate.Id, CandidateName = candidate.FullName, Score = new FitScore(90), Recommendation = RecommendationLevel.StrongShortlist, Justification = "Top" } });
        ranking.MarkReviewed(true);
        await repo.SaveRankingAsync(ranking);

        // Read back through a fresh repository instance
        var reader = new SqliteTalentRepository(_factory);
        var loadedCand = await reader.GetCandidateAsync(candidate.Id);
        Assert.NotNull(loadedCand);
        Assert.Equal("Mumbai", loadedCand!.Location);
        Assert.Single(loadedCand.Skills);
        Assert.Single(loadedCand.Experiences);
        Assert.Single(loadedCand.Education);
        Assert.Single(loadedCand.Certifications);

        var loadedResume = await reader.GetResumeAsync(resume.Id);
        Assert.Equal(ResumeStatus.Embedded, loadedResume!.Status);

        var loadedJob = await reader.GetJobDescriptionAsync(job.Id);
        Assert.Equal("Senior .NET Dev", loadedJob!.Title);
        Assert.Single(loadedJob.RequiredSkills);

        var loadedEvals = await reader.GetEvaluationsForJobAsync(job.Id);
        Assert.Single(loadedEvals);
        Assert.Single(loadedEvals[0].Citations);
        Assert.True(loadedEvals[0].ReviewerApproved);

        var loadedKits = await reader.GetInterviewKitsForJobAsync(job.Id);
        Assert.Single(loadedKits);
        Assert.Single(loadedKits[0].Questions);

        var loadedRanking = await reader.GetRankingForJobAsync(job.Id);
        Assert.NotNull(loadedRanking);
        Assert.True(loadedRanking!.ReviewerApproved);
        Assert.Equal(RecommendationLevel.StrongShortlist, loadedRanking.Candidates[0].Recommendation);
    }

    [Fact]
    public async Task VectorStore_SearchAndCategoryFilter_WorkAcrossInstances()
    {
        var embedder = new DeterministicEmbeddingGenerator();
        var store = new SqliteVectorStore(_factory);

        await store.UpsertAsync(new VectorRecord
        {
            Id = "j1",
            Content = "C# ASP.NET Core Azure microservices",
            SourceName = "Job: Backend",
            Category = DocumentCategory.JobDescription,
            Embedding = await embedder.GenerateAsync("C# ASP.NET Core Azure microservices")
        });
        await store.UpsertAsync(new VectorRecord
        {
            Id = "r1",
            Content = "React TypeScript frontend developer",
            SourceName = "Resume: UI",
            Category = DocumentCategory.CandidateResume,
            Embedding = await embedder.GenerateAsync("React TypeScript frontend developer")
        });

        var reader = new SqliteVectorStore(_factory);
        var hits = await reader.SearchAsync(await embedder.GenerateAsync("C# Azure"), topK: 5, DocumentCategory.JobDescription);

        Assert.Single(hits);
        Assert.Equal("j1", hits[0].Id);
        Assert.True(hits[0].Score > 0);
    }

    [Fact]
    public async Task AuditLogger_PersistsEntries()
    {
        var logger = new SqliteAuditLogger(_factory, NullLogger<SqliteAuditLogger>.Instance);
        await logger.LogAsync(new AuditEntry("admin", "CreatedJob", "JobDescription", "1", "Backend"));
        await logger.LogAsync(new AuditEntry("recruiter", "UploadedResume", "Resume", "2", "cv.pdf"));

        var reader = new SqliteAuditLogger(_factory, NullLogger<SqliteAuditLogger>.Instance);
        var recent = await reader.GetRecentAsync(10);
        Assert.Equal(2, recent.Count);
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
