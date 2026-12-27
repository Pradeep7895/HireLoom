using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Recruitment.Application.Abstractions.Agents;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Documents;
using Recruitment.Application.Abstractions.Storage;
using Recruitment.Application.DTOs;
using Recruitment.Application.Services;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Infrastructure.AI;
using Recruitment.Infrastructure.Persistence;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Recruitment.Infrastructure.Search;
using Xunit;

namespace Recruitment.UnitTests;

public class RecruiterFeaturesTests : IDisposable
{
    private readonly string _dbPath;
    private readonly TestDbFactory _factory;

    public RecruiterFeaturesTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"ira_recruiter_{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<RecruitmentDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=False")
            .Options;
        _factory = new TestDbFactory(options);
        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
    }

    [Fact]
    public void RecruiterCandidateReview_ClampsRatingDedupesTagsAndManagesNotes()
    {
        var review = new RecruiterCandidateReview(Guid.NewGuid());

        review.SetRating(9);
        Assert.Equal(5, review.StarRating);
        review.SetRating(-2);
        Assert.Equal(0, review.StarRating);
        review.SetRating(4);
        Assert.Equal(4, review.StarRating);

        review.ReplaceTags(new[] { "  Strong SQL ", "strong sql", "Tier 1", "", "   " });
        Assert.Equal(2, review.Tags.Count);
        Assert.Contains("Strong SQL", review.Tags);
        Assert.Contains("Tier 1", review.Tags);

        var note1 = review.AddNote("admin", "Great system design round");
        var note2 = review.AddNote("admin", "Follow up on notice period");
        Assert.Equal(2, review.Notes.Count);
        Assert.Equal(note2.Id, review.Notes[0].Id); // newest first

        Assert.Throws<ArgumentException>(() => review.AddNote("admin", "   "));
        Assert.True(review.RemoveNote(note1.Id));
        Assert.False(review.RemoveNote(Guid.NewGuid()));
        Assert.Single(review.Notes);
    }

    [Fact]
    public async Task InMemoryRepository_StoresListsAndDeletesReviewsAndResumes()
    {
        var repo = new InMemoryTalentRepository();
        var cand = new Candidate("Rohan Mehta", "rohan@test.local");
        await repo.AddCandidateAsync(cand);

        var r1 = new Resume("rohan_v1.pdf", "resumes/1.pdf");
        r1.MarkParsed(cand.Id);
        r1.MarkEmbedded();
        var r2 = new Resume("broken.pdf", "resumes/2.pdf");
        r2.MarkFailed("Unreadable PDF");
        await repo.AddResumeAsync(r1);
        await repo.AddResumeAsync(r2);

        var allResumes = await repo.ListAllResumesAsync();
        Assert.Equal(2, allResumes.Count);

        var review = new RecruiterCandidateReview(cand.Id);
        review.SetRating(5);
        review.ReplaceTags(new[] { "Fast-track" });
        review.AddNote("recruiter", "Immediate joiner");
        await repo.SaveRecruiterReviewAsync(review);

        var loaded = await repo.GetRecruiterReviewAsync(cand.Id);
        Assert.NotNull(loaded);
        Assert.Equal(5, loaded!.StarRating);
        Assert.Single(loaded.Notes);
        Assert.Single(await repo.ListAllRecruiterReviewsAsync());

        // Deleting candidate data removes recruiter review too
        await repo.DeleteCandidateDataAsync(cand.Id);
        Assert.Null(await repo.GetRecruiterReviewAsync(cand.Id));
        Assert.Empty(await repo.ListAllRecruiterReviewsAsync());
    }

    [Fact]
    public async Task SqliteRepository_RoundTripsReviewsAndCleansUpOnDelete()
    {
        var repo = new SqliteTalentRepository(_factory);
        var cand = new Candidate("Meera Iyer", "meera@test.local");
        await repo.AddCandidateAsync(cand);

        var review = new RecruiterCandidateReview(cand.Id);
        review.SetRating(4);
        review.ReplaceTags(new[] { "Backend", "Azure" });
        review.AddNote("admin", "Strong coding exercise");
        await repo.SaveRecruiterReviewAsync(review);

        var r1 = new Resume("meera_cv.pdf", "resumes/meera.pdf");
        r1.MarkExtracted("Meera Iyer C# Azure");
        r1.MarkParsed(cand.Id);
        r1.MarkEmbedded();
        await repo.AddResumeAsync(r1);

        var reader = new SqliteTalentRepository(_factory);
        var loaded = await reader.GetRecruiterReviewAsync(cand.Id);
        Assert.NotNull(loaded);
        Assert.Equal(4, loaded!.StarRating);
        Assert.Equal(2, loaded.Tags.Count);
        Assert.Single(loaded.Notes);
        Assert.Equal("Strong coding exercise", loaded.Notes[0].Content);
        Assert.Single(await reader.ListAllResumesAsync());
        Assert.Single(await reader.ListAllRecruiterReviewsAsync());

        await reader.DeleteCandidateDataAsync(cand.Id);
        Assert.Null(await reader.GetRecruiterReviewAsync(cand.Id));
        Assert.Empty(await reader.ListAllResumesAsync());
    }

    [Fact]
    public async Task ResumeProcessingService_ReprocessAsync_DownloadsReparsesAndEmbeds()
    {
        var repo = new InMemoryTalentRepository();
        var blob = new FakeBlobStorage();
        var extractor = new FakeDocumentExtractor("Kiran Rao Senior C# SQL Engineer");
        var parser = new FakeResumeParserAgent();
        var embeddings = new DeterministicEmbeddingGenerator();
        var vectors = new InMemoryVectorStore();
        var audit = new FakeAuditLogger();

        var service = new ResumeProcessingService(
            blob, extractor, parser, embeddings, vectors, repo, audit,
            NullLogger<ResumeProcessingService>.Instance);

        // Seed a failed resume with stored blob
        var blobPath = await blob.UploadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("raw")), "kiran_cv.txt", "resumes");
        var failed = new Resume("kiran_cv.txt", blobPath);
        failed.MarkFailed("Temporary LLM timeout");
        await repo.AddResumeAsync(failed);

        var result = await service.ReprocessAsync(failed.Id, "admin");

        Assert.Equal(failed.Id, result.ResumeId);
        Assert.Equal("Kiran Rao", result.CandidateName);
        Assert.Equal(ResumeStatus.Embedded, result.Status);

        var refreshed = await repo.GetResumeAsync(failed.Id);
        Assert.Equal(ResumeStatus.Embedded, refreshed!.Status);
        Assert.Null(refreshed.FailureReason);
        Assert.Equal(result.CandidateId, refreshed.CandidateId);

        var candidate = await repo.GetCandidateAsync(result.CandidateId);
        Assert.NotNull(candidate);
        Assert.Equal(2, candidate!.Skills.Count);
        Assert.Contains(audit.Entries, e => e.Action == "ResumeReprocessed");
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

    private sealed class FakeBlobStorage : IBlobStorage
    {
        private readonly Dictionary<string, byte[]> _blobs = new();
        public Task<string> UploadAsync(Stream content, string fileName, string container, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            var key = $"{container}/{Guid.NewGuid():N}_{fileName}";
            _blobs[key] = ms.ToArray();
            return Task.FromResult(key);
        }

        public Task<Stream> DownloadAsync(string blobPath, CancellationToken ct = default) =>
            Task.FromResult<Stream>(new MemoryStream(_blobs[blobPath]));
    }

    private sealed class FakeDocumentExtractor : IDocumentExtractor
    {
        private readonly string _text;
        public FakeDocumentExtractor(string text) => _text = text;
        public Task<string> ExtractTextAsync(Stream content, string fileName, CancellationToken ct = default) =>
            Task.FromResult(_text);
    }

    private sealed class FakeResumeParserAgent : IResumeParserAgent
    {
        public Task<ParsedResumeDto> ParseAsync(string resumeText, CancellationToken ct = default) =>
            Task.FromResult(new ParsedResumeDto
            {
                FullName = "Kiran Rao",
                Email = "kiran@test.local",
                TotalYearsExperience = 6,
                Skills = new() { new ParsedSkillDto("C#"), new ParsedSkillDto("SQL") }
            });
    }

    private sealed class FakeAuditLogger : IAuditLogger
    {
        public List<AuditEntry> Entries { get; } = new();
        public Task LogAsync(AuditEntry entry, CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(Entries.TakeLast(count).ToList());

        public Task<(IReadOnlyList<AuditEntry> Items, int TotalCount, int FailureCount)> QueryAsync(AuditQueryDto query, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<AuditEntry>, int, int)>((Entries, Entries.Count, 0));

        public Task<AuditFacetsDto> GetFacetsAsync(CancellationToken ct = default) =>
            Task.FromResult(new AuditFacetsDto(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<AuditEntityChipDto>()));

        public Task<IReadOnlyList<AuditEntry>> GetTraceAsync(string? entityType, string? entityId, string? actor, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(Entries);
    }
}
