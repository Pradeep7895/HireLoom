using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Documents;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Application.Abstractions.Storage;
using Recruitment.Application.Services;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Infrastructure.Agents;
using Recruitment.Infrastructure.AI;
using Recruitment.Infrastructure.Audit;
using Recruitment.Infrastructure.Persistence;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Recruitment.Infrastructure.Search;
using Xunit;

namespace Recruitment.UnitTests;

public class ModernInteractiveFeaturesTests
{
    private sealed class StubLlm : ITextGenerationService
    {
        public bool IsLive { get; }
        private readonly Func<string, string> _fn;
        public StubLlm(bool isLive, Func<string, string> fn) { IsLive = isLive; _fn = fn; }
        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
            => Task.FromResult(_fn(systemPrompt));
    }

    private sealed class StubBlob : IBlobStorage
    {
        public Task<string> UploadAsync(Stream content, string fileName, string container, CancellationToken ct = default)
            => Task.FromResult($"{container}/{Guid.NewGuid():N}_{fileName}");
        public Task<Stream> DownloadAsync(string path, CancellationToken ct = default)
            => Task.FromResult<Stream>(new MemoryStream());
    }

    private sealed class StubExtractor : IDocumentExtractor
    {
        public async Task<string> ExtractTextAsync(Stream document, string fileName, CancellationToken ct = default)
        {
            using var r = new StreamReader(document, Encoding.UTF8, leaveOpen: true);
            return await r.ReadToEndAsync(ct);
        }
    }

    [Fact]
    public void Candidate_InlineEditing_ReplacesProfileAndProficiencies()
    {
        var c = new Candidate("Old Name");
        c.UpdateProfile("Priya Nair", "priya@x.com", "+91-999", "Mumbai", "Senior .NET Engineer", 7);
        c.ReplaceSkills(new[]
        {
            new Skill("C#", SkillCategory.Technical, 6, SkillProficiency.Expert),
            new Skill("React", SkillCategory.Technical, 1, SkillProficiency.Beginner)
        });
        c.ReplaceExperiences(new[] { new Experience { Company = "Acme", Role = "Lead", Years = 4, Description = "APIs" } });
        c.ReplaceEducation(new[] { new Education { Institution = "IIT", Degree = "B.Tech", GraduationYear = 2019 } });
        c.ReplaceCertifications(new[] { new Certification { Name = "AZ-204", Issuer = "Microsoft", Year = 2023 } });

        Assert.Equal("Priya Nair", c.FullName);
        Assert.Equal("Senior .NET Engineer", c.Headline);
        Assert.Equal(SkillProficiency.Expert, c.Skills.First(s => s.Name == "C#").Proficiency);
        Assert.Equal(SkillProficiency.Beginner, c.Skills.First(s => s.Name == "React").Proficiency);
        Assert.Single(c.Experiences);
        Assert.Single(c.Education);
        Assert.Single(c.Certifications);
    }

    [Fact]
    public void JobApplication_TracksStatusHistory()
    {
        var app = new JobApplication(Guid.NewGuid(), "Alice", Guid.NewGuid(), "Backend Dev", 82.5, "Alice");
        Assert.Equal(ApplicationStatus.Applied, app.Status);
        Assert.Single(app.StatusHistory);

        app.UpdateStatus(ApplicationStatus.Shortlisted, "Recruiter", "Strong C# match");
        app.UpdateStatus(ApplicationStatus.Interview, "Recruiter", "Panel scheduled");

        Assert.Equal(ApplicationStatus.Interview, app.Status);
        Assert.Equal(3, app.StatusHistory.Count);
        Assert.Equal("Panel scheduled", app.RecruiterNotes);
    }

    [Fact]
    public async Task CareerCoach_LiveAndFallback_WorkCleanly()
    {
        var c = new Candidate("Alice");
        c.AddSkill(new Skill("C#"));
        var job = new JobDescription("Backend Engineer", "Build APIs with C# and Docker.");
        job.AddRequiredSkill(new Skill("C#"));
        job.AddRequiredSkill(new Skill("Docker"));

        var liveLlm = new StubLlm(true, sys => sys.Contains("ATS resume optimizer")
            ? """{"atsReadinessScore":78,"summary":"Good base.","missingKeywords":["Docker"],"bulletRewrites":[{"original":"Did APIs","improved":"Built 10k RPS APIs","reason":"Quantified"}],"skillGapRoadmap":[{"skill":"Docker","priority":"High","actionSteps":["Containerize an API"],"estimatedHours":8}]}"""
            : """{"score":8,"strengths":["Clear"],"improvements":["Add metrics"],"modelAnswerHint":"Use STAR"}""");

        var tracker = new AiFallbackTracker();
        var interviewAgent = new InterviewAgent(liveLlm, tracker, NullLogger<InterviewAgent>.Instance);
        var coach = new CareerCoachService(liveLlm, interviewAgent, NullLogger<CareerCoachService>.Instance);

        var tips = await coach.AnalyzeResumeForRoleAsync(c, job);
        Assert.False(tips.UsedAiFallback);
        Assert.Equal(78, tips.AtsReadinessScore);
        Assert.Contains("Docker", tips.MissingKeywords);
        Assert.Single(tips.BulletRewrites);

        var fb = await coach.EvaluateAnswerAsync(job, "How do you scale APIs?", "I use caching and horizontal scaling.");
        Assert.False(fb.UsedAiFallback);
        Assert.Equal(8, fb.Score);

        // Fallback mode
        var offlineLlm = new StubLlm(false, _ => "");
        var offlineCoach = new CareerCoachService(offlineLlm, new InterviewAgent(offlineLlm, tracker, NullLogger<InterviewAgent>.Instance), NullLogger<CareerCoachService>.Instance);
        var offTips = await offlineCoach.AnalyzeResumeForRoleAsync(c, job);
        Assert.True(offTips.UsedAiFallback);
        Assert.NotEmpty(offTips.SkillGapRoadmap);
        var offFb = await offlineCoach.EvaluateAnswerAsync(job, "Q", "Short answer.");
        Assert.True(offFb.UsedAiFallback);
        Assert.InRange(offFb.Score, 1, 10);
    }

    [Fact]
    public async Task ResumeProcessing_ReuploadUpdatesSameCandidateAndVersionsResumes()
    {
        var repo = new InMemoryTalentRepository();
        var llm = new StubLlm(false, _ => "");
        var svc = new ResumeProcessingService(
            new StubBlob(),
            new StubExtractor(),
            new ResumeParserAgent(llm, new AiFallbackTracker(), NullLogger<ResumeParserAgent>.Instance),
            new DeterministicEmbeddingGenerator(),
            new InMemoryVectorStore(),
            repo,
            new InMemoryAuditLogger(NullLogger<InMemoryAuditLogger>.Instance),
            NullLogger<ResumeProcessingService>.Instance);

        using var s1 = new MemoryStream(Encoding.UTF8.GetBytes("Alice v1\nalice@x.com\nSkills: C#"));
        var r1 = await svc.ProcessAsync(s1, "v1.txt", "alice");

        await Task.Delay(15);

        using var s2 = new MemoryStream(Encoding.UTF8.GetBytes("Alice v2\nalice@x.com\nSkills: C#, Docker, Azure"));
        var r2 = await svc.ProcessAsync(s2, "v2.txt", "alice", existingCandidateId: r1.CandidateId);

        Assert.Equal(r1.CandidateId, r2.CandidateId); // NO duplicate candidate created!
        Assert.Single(await repo.ListCandidatesAsync());

        var versions = await repo.ListResumesForCandidateAsync(r1.CandidateId);
        Assert.Equal(2, versions.Count);
        Assert.Equal(r2.ResumeId, versions.First(v => v.IsActive).Id);
        Assert.False(versions.First(v => v.Id == r1.ResumeId).IsActive);
    }

    [Fact]
    public async Task Sqlite_PersistsApplicationsHeadlineProficiencyAndActiveResume()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"ira_mod_{Guid.NewGuid():N}.db");
        try
        {
            var opts = new DbContextOptionsBuilder<RecruitmentDbContext>().UseSqlite($"Data Source={dbPath};Pooling=False").Options;
            var factory = new TestDbFactory(opts);
            await using (var db = factory.CreateDbContext())
            {
                await RecruitmentDbContext.EnsureSchemaUpgradedAsync(db);
            }

            var repo = new SqliteTalentRepository(factory);
            var c = new Candidate("Maya", "maya@x.com", "+1-555", "Austin", "Staff Cloud Engineer");
            c.AddSkill(new Skill("Kubernetes", SkillCategory.Tool, 4, SkillProficiency.Expert));
            await repo.AddCandidateAsync(c);

            var r1 = new Resume("v1.pdf", "resumes/v1.pdf");
            r1.MarkParsed(c.Id);
            await repo.AddResumeAsync(r1);
            var r2 = new Resume("v2.pdf", "resumes/v2.pdf");
            r2.MarkParsed(c.Id);
            await repo.AddResumeAsync(r2);
            await repo.SetActiveResumeAsync(c.Id, r1.Id);

            var app = new JobApplication(c.Id, c.FullName, Guid.NewGuid(), "Principal Engineer", 92, c.FullName);
            app.UpdateStatus(ApplicationStatus.Shortlisted, "admin", "Great profile");
            await repo.AddApplicationAsync(app);

            // Re-read via fresh repo instance
            var reader = new SqliteTalentRepository(factory);
            var loadedC = await reader.GetCandidateAsync(c.Id);
            Assert.Equal("Staff Cloud Engineer", loadedC!.Headline);
            Assert.Equal(SkillProficiency.Expert, loadedC.Skills.First().Proficiency);

            var active = await reader.GetLatestResumeForCandidateAsync(c.Id);
            Assert.Equal(r1.Id, active!.Id);

            var loadedApp = await reader.GetApplicationAsync(app.Id);
            Assert.Equal(ApplicationStatus.Shortlisted, loadedApp!.Status);
            Assert.Equal(2, loadedApp.StatusHistory.Count);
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
