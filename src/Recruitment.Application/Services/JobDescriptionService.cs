using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;

namespace Recruitment.Application.Services;

/// <summary>
/// Registers job descriptions and ingests them into the vector store so they can
/// ground candidate matching via RAG.
/// </summary>
public class JobDescriptionService
{
    private readonly ITalentRepository _repository;
    private readonly IEmbeddingGenerator _embeddings;
    private readonly IVectorStore _vectorStore;
    private readonly IAuditLogger _audit;

    public JobDescriptionService(
        ITalentRepository repository,
        IEmbeddingGenerator embeddings,
        IVectorStore vectorStore,
        IAuditLogger audit)
    {
        _repository = repository;
        _embeddings = embeddings;
        _vectorStore = vectorStore;
        _audit = audit;
    }

    public async Task<JobDescriptionDto> CreateAsync(CreateJobDescriptionDto dto, string actor, CancellationToken ct = default)
    {
        var job = new JobDescription(dto.Title, dto.RawText, dto.Department, dto.MinYearsExperience);
        foreach (var s in dto.RequiredSkills)
        {
            job.AddRequiredSkill(new Skill(s));
        }

        foreach (var s in dto.PreferredSkills)
        {
            job.AddPreferredSkill(new Skill(s));
        }

        await _repository.AddJobDescriptionAsync(job, ct);

        // Ingest into the vector store for RAG grounding.
        var embedding = await _embeddings.GenerateAsync($"{job.Title}\n{job.RawText}", ct);
        await _vectorStore.UpsertAsync(new VectorRecord
        {
            Id = job.Id.ToString("N"),
            Content = job.RawText,
            SourceName = $"Job Description: {job.Title}",
            Category = DocumentCategory.JobDescription,
            Embedding = embedding,
            Metadata = new Dictionary<string, string>
            {
                ["jobId"] = job.Id.ToString(),
                ["title"] = job.Title,
                ["department"] = job.Department ?? string.Empty,
                ["requiredSkills"] = string.Join(", ", job.RequiredSkills.Select(s => s.Name))
            }
        }, ct);

        await _audit.LogAsync(new AuditEntry(actor, "JobDescriptionCreated", nameof(JobDescription), job.Id.ToString(), job.Title), ct);

        return job.ToDto();
    }

    public async Task<JobDescriptionDto> UpdateAsync(Guid id, UpdateJobDescriptionDto dto, string actor, CancellationToken ct = default)
    {
        var job = await _repository.GetJobDescriptionAsync(id, ct)
                  ?? throw new KeyNotFoundException($"Job description {id} was not found.");

        job.UpdateDetails(dto.Title, dto.RawText, dto.Department, dto.MinYearsExperience, dto.RequiredSkills, dto.PreferredSkills);
        await _repository.UpdateJobDescriptionAsync(job, ct);

        var embedding = await _embeddings.GenerateAsync($"{job.Title}\n{job.RawText}", ct);
        await _vectorStore.UpsertAsync(new VectorRecord
        {
            Id = job.Id.ToString("N"),
            Content = job.RawText,
            SourceName = $"Job Description: {job.Title}",
            Category = DocumentCategory.JobDescription,
            Embedding = embedding,
            Metadata = new Dictionary<string, string>
            {
                ["jobId"] = job.Id.ToString(),
                ["title"] = job.Title,
                ["department"] = job.Department ?? string.Empty,
                ["requiredSkills"] = string.Join(", ", job.RequiredSkills.Select(s => s.Name))
            }
        }, ct);

        await _audit.LogAsync(new AuditEntry(actor, "JobDescriptionUpdated", nameof(JobDescription), job.Id.ToString(), job.Title), ct);
        return job.ToDto();
    }

    public async Task<JobDescriptionDto> SetOpenAsync(Guid id, bool isOpen, string actor, CancellationToken ct = default)
    {
        var job = await _repository.GetJobDescriptionAsync(id, ct)
                  ?? throw new KeyNotFoundException($"Job description {id} was not found.");

        job.SetOpen(isOpen);
        await _repository.UpdateJobDescriptionAsync(job, ct);
        await _audit.LogAsync(new AuditEntry(actor, isOpen ? "JobDescriptionReopened" : "JobDescriptionClosed",
            nameof(JobDescription), job.Id.ToString(), job.Title), ct);

        return job.ToDto();
    }

    public async Task DeleteAsync(Guid id, string actor, CancellationToken ct = default)
    {
        var job = await _repository.GetJobDescriptionAsync(id, ct)
                  ?? throw new KeyNotFoundException($"Job description {id} was not found.");

        await _repository.DeleteJobDescriptionAsync(id, ct);
        await _vectorStore.DeleteAsync(id.ToString("N"), ct);
        await _audit.LogAsync(new AuditEntry(actor, "JobDescriptionDeleted", nameof(JobDescription), id.ToString(), job.Title), ct);
    }
}
