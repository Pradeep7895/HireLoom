using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Agents;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Documents;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Application.Abstractions.Storage;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Recruitment.Application.Services;

/// <summary>
/// Resume Processing Workflow — implements the Document Ingestion pipeline:
/// Upload -> Extract content -> Parse candidate info -> Update or create candidate ->
/// Version resume history -> Generate embeddings -> Store in vector DB.
/// </summary>
public class ResumeProcessingService
{
    private readonly IBlobStorage _blobStorage;
    private readonly IDocumentExtractor _extractor;
    private readonly IResumeParserAgent _parserAgent;
    private readonly IEmbeddingGenerator _embeddings;
    private readonly IVectorStore _vectorStore;
    private readonly ITalentRepository _repository;
    private readonly IAuditLogger _audit;
    private readonly ILogger<ResumeProcessingService> _logger;

    public ResumeProcessingService(
        IBlobStorage blobStorage,
        IDocumentExtractor extractor,
        IResumeParserAgent parserAgent,
        IEmbeddingGenerator embeddings,
        IVectorStore vectorStore,
        ITalentRepository repository,
        IAuditLogger audit,
        ILogger<ResumeProcessingService> logger)
    {
        _blobStorage = blobStorage;
        _extractor = extractor;
        _parserAgent = parserAgent;
        _embeddings = embeddings;
        _vectorStore = vectorStore;
        _repository = repository;
        _audit = audit;
        _logger = logger;
    }

    public async Task<ResumeUploadResultDto> ProcessAsync(
        Stream fileStream,
        string fileName,
        string actor,
        CancellationToken ct = default,
        Guid? existingCandidateId = null)
    {
        // 1. Persist the raw file (Azure Blob Storage / local disk).
        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        var blobPath = await _blobStorage.UploadAsync(buffer, fileName, "resumes", ct);

        var resume = new Resume(fileName, blobPath);
        await _repository.AddResumeAsync(resume, ct);

        try
        {
            // 2. Extract text (Azure Document Intelligence / PdfPig + OpenXml + UTF-8).
            buffer.Position = 0;
            var text = await _extractor.ExtractTextAsync(buffer, fileName, ct);
            resume.MarkExtracted(text);

            // 3. Parse candidate information (Resume Parser Agent).
            var parsed = await _parserAgent.ParseAsync(text, ct);

            // Re-uploading as an existing candidate updates their profile instead of duplicating it!
            Candidate candidate;
            var existing = existingCandidateId is { } eid
                ? await _repository.GetCandidateAsync(eid, ct)
                : null;

            if (existing is not null)
            {
                ApplyParsedToCandidate(existing, parsed);
                await _repository.UpdateCandidateAsync(existing, ct);
                candidate = existing;
            }
            else
            {
                candidate = BuildCandidate(parsed);
                await _repository.AddCandidateAsync(candidate, ct);
            }

            resume.MarkParsed(candidate.Id);

            // 4. Generate embeddings and 5. store in the vector database with metadata.
            var embedding = await _embeddings.GenerateAsync(text, ct);
            await _vectorStore.UpsertAsync(new VectorRecord
            {
                Id = candidate.Id.ToString("N"),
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
            resume.MarkEmbedded();

            await _repository.UpdateResumeAsync(resume, ct);
            await _repository.SetActiveResumeAsync(candidate.Id, resume.Id, ct);

            await _audit.LogAsync(new AuditEntry(actor, existing is not null ? "ResumeVersionUploaded" : "ResumeUploaded", nameof(Resume), resume.Id.ToString(),
                $"Parsed candidate '{candidate.FullName}' with {candidate.Skills.Count} skills."), ct);

            return new ResumeUploadResultDto(resume.Id, candidate.Id, candidate.FullName, resume.Status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resume processing failed for {FileName}", fileName);
            resume.MarkFailed(ex.Message);
            await _repository.UpdateResumeAsync(resume, ct);
            await _audit.LogAsync(new AuditEntry(actor, "ResumeUploadFailed", nameof(Resume), resume.Id.ToString(), ex.Message), ct);
            throw;
        }
    }

    /// <summary>
    /// Re-runs Extract -> Parse -> Embed on an already stored resume file, updating its
    /// linked candidate profile in place (or creating one if the initial parse failed).
    /// </summary>
    public async Task<ResumeUploadResultDto> ReprocessAsync(Guid resumeId, string actor, CancellationToken ct = default)
    {
        var resume = await _repository.GetResumeAsync(resumeId, ct)
                     ?? throw new KeyNotFoundException($"Resume {resumeId} was not found.");

        await using var source = await _blobStorage.DownloadAsync(resume.BlobPath, ct);
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, ct);

        try
        {
            buffer.Position = 0;
            var text = await _extractor.ExtractTextAsync(buffer, resume.FileName, ct);
            resume.MarkExtracted(text);

            var parsed = await _parserAgent.ParseAsync(text, ct);
            Candidate candidate;
            var existing = resume.CandidateId is { } eid
                ? await _repository.GetCandidateAsync(eid, ct)
                : null;

            if (existing is not null)
            {
                ApplyParsedToCandidate(existing, parsed);
                await _repository.UpdateCandidateAsync(existing, ct);
                candidate = existing;
            }
            else
            {
                candidate = BuildCandidate(parsed);
                await _repository.AddCandidateAsync(candidate, ct);
            }

            resume.MarkParsed(candidate.Id);
            var embedding = await _embeddings.GenerateAsync(text, ct);
            await _vectorStore.UpsertAsync(new VectorRecord
            {
                Id = candidate.Id.ToString("N"),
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
            resume.MarkEmbedded();

            await _repository.UpdateResumeAsync(resume, ct);
            if (existing is null)
            {
                await _repository.SetActiveResumeAsync(candidate.Id, resume.Id, ct);
            }
            await _audit.LogAsync(new AuditEntry(actor, "ResumeReprocessed", nameof(Resume), resume.Id.ToString(),
                $"Reprocessed '{resume.FileName}' for '{candidate.FullName}' ({candidate.Skills.Count} skills)."), ct);

            return new ResumeUploadResultDto(resume.Id, candidate.Id, candidate.FullName, resume.Status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resume reprocessing failed for {ResumeId} ({FileName})", resumeId, resume.FileName);
            resume.MarkFailed(ex.Message);
            await _repository.UpdateResumeAsync(resume, ct);
            await _audit.LogAsync(new AuditEntry(actor, "ResumeReprocessFailed", nameof(Resume), resume.Id.ToString(), ex.Message), ct);
            throw;
        }
    }

    private static Candidate BuildCandidate(ParsedResumeDto parsed)
    {
        var candidate = new Candidate(
            string.IsNullOrWhiteSpace(parsed.FullName) ? "Unknown Candidate" : parsed.FullName,
            parsed.Email,
            parsed.Phone,
            parsed.Location);

        ApplyParsedDetails(candidate, parsed);
        return candidate;
    }

    private static void ApplyParsedToCandidate(Candidate candidate, ParsedResumeDto parsed)
    {
        var name = string.IsNullOrWhiteSpace(parsed.FullName) ? candidate.FullName : parsed.FullName;
        candidate.UpdateProfile(
            name,
            parsed.Email ?? candidate.Email,
            parsed.Phone ?? candidate.Phone,
            parsed.Location ?? candidate.Location,
            candidate.Headline,
            parsed.TotalYearsExperience > 0 ? parsed.TotalYearsExperience : candidate.TotalYearsExperience);

        ApplyParsedDetails(candidate, parsed, replaceExisting: true);
    }

    private static void ApplyParsedDetails(Candidate candidate, ParsedResumeDto parsed, bool replaceExisting = false)
    {
        if (replaceExisting)
        {
            candidate.ReplaceSkills(parsed.Skills.Select(s => new Skill(s.Name, s.Category, s.YearsOfExperience)));
            candidate.ReplaceExperiences(parsed.Experiences.Select(e => new Experience
            {
                Company = e.Company,
                Role = e.Role,
                Years = e.Years,
                Description = e.Description
            }), recalcTotalYears: true);
            candidate.ReplaceEducation(parsed.Education.Select(ed => new Education
            {
                Institution = ed.Institution,
                Degree = ed.Degree,
                FieldOfStudy = ed.FieldOfStudy,
                GraduationYear = ed.GraduationYear
            }));
            candidate.ReplaceCertifications(parsed.Certifications.Select(c => new Certification
            {
                Name = c.Name,
                Issuer = c.Issuer,
                Year = c.Year
            }));
        }
        else
        {
            foreach (var skill in parsed.Skills)
            {
                candidate.AddSkill(new Skill(skill.Name, skill.Category, skill.YearsOfExperience));
            }

            foreach (var exp in parsed.Experiences)
            {
                candidate.AddExperience(new Experience
                {
                    Company = exp.Company,
                    Role = exp.Role,
                    Years = exp.Years,
                    Description = exp.Description
                });
            }

            foreach (var edu in parsed.Education)
            {
                candidate.AddEducation(new Education
                {
                    Institution = edu.Institution,
                    Degree = edu.Degree,
                    FieldOfStudy = edu.FieldOfStudy,
                    GraduationYear = edu.GraduationYear
                });
            }

            foreach (var cert in parsed.Certifications)
            {
                candidate.AddCertification(new Certification { Name = cert.Name, Issuer = cert.Issuer, Year = cert.Year });
            }
        }

        candidate.SetTotalYearsExperience(parsed.TotalYearsExperience);
    }
}
