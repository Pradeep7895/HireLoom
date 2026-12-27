using System.Collections.Concurrent;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Domain.Entities;

namespace Recruitment.Infrastructure.Persistence;

/// <summary>
/// Centralised talent repository implemented with thread-safe in-memory stores.
/// This keeps the case-study solution self-contained; swap for an EF Core / Cosmos DB
/// implementation of <see cref="ITalentRepository"/> without touching any other layer.
/// </summary>
public class InMemoryTalentRepository : ITalentRepository
{
    private readonly ConcurrentDictionary<Guid, Candidate> _candidates = new();
    private readonly ConcurrentDictionary<Guid, Resume> _resumes = new();
    private readonly ConcurrentDictionary<Guid, JobDescription> _jobs = new();
    private readonly ConcurrentDictionary<Guid, JobApplication> _applications = new();
    private readonly ConcurrentDictionary<string, SavedJobEntry> _savedJobs = new();
    private readonly ConcurrentDictionary<Guid, RecruiterCandidateReview> _reviews = new();
    private readonly ConcurrentDictionary<Guid, CandidateEvaluation> _evaluations = new();
    private readonly ConcurrentDictionary<Guid, InterviewKit> _interviewKits = new();
    private readonly ConcurrentDictionary<Guid, CandidateRanking> _rankings = new();

    public Task AddCandidateAsync(Candidate candidate, CancellationToken ct = default)
    {
        _candidates[candidate.Id] = candidate;
        return Task.CompletedTask;
    }

    public Task UpdateCandidateAsync(Candidate candidate, CancellationToken ct = default)
    {
        _candidates[candidate.Id] = candidate;
        return Task.CompletedTask;
    }

    public Task<Candidate?> GetCandidateAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(_candidates.GetValueOrDefault(id));

    public Task<IReadOnlyList<Candidate>> ListCandidatesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Candidate>>(_candidates.Values.ToList());

    public Task AddResumeAsync(Resume resume, CancellationToken ct = default)
    {
        _resumes[resume.Id] = resume;
        return Task.CompletedTask;
    }

    public Task UpdateResumeAsync(Resume resume, CancellationToken ct = default)
    {
        _resumes[resume.Id] = resume;
        return Task.CompletedTask;
    }

    public Task<Resume?> GetResumeAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(_resumes.GetValueOrDefault(id));

    public Task<Resume?> GetLatestResumeForCandidateAsync(Guid candidateId, CancellationToken ct = default) =>
        Task.FromResult(_resumes.Values
            .Where(r => r.CandidateId == candidateId)
            .OrderByDescending(r => r.IsActive)
            .ThenByDescending(r => r.CreatedAtUtc)
            .FirstOrDefault());

    public Task<IReadOnlyList<Resume>> ListResumesForCandidateAsync(Guid candidateId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Resume>>(_resumes.Values
            .Where(r => r.CandidateId == candidateId)
            .OrderByDescending(r => r.IsActive)
            .ThenByDescending(r => r.CreatedAtUtc)
            .ToList());

    public Task<IReadOnlyList<Resume>> ListAllResumesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Resume>>(_resumes.Values
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToList());

    public Task SetActiveResumeAsync(Guid candidateId, Guid resumeId, CancellationToken ct = default)
    {
        foreach (var resume in _resumes.Values.Where(r => r.CandidateId == candidateId))
        {
            resume.SetActive(resume.Id == resumeId);
        }

        return Task.CompletedTask;
    }

    public Task AddApplicationAsync(JobApplication application, CancellationToken ct = default)
    {
        _applications[application.Id] = application;
        return Task.CompletedTask;
    }

    public Task UpdateApplicationAsync(JobApplication application, CancellationToken ct = default)
    {
        _applications[application.Id] = application;
        return Task.CompletedTask;
    }

    public Task<JobApplication?> GetApplicationAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(_applications.GetValueOrDefault(id));

    public Task<JobApplication?> GetApplicationByCandidateAndJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default) =>
        Task.FromResult(_applications.Values.FirstOrDefault(a => a.CandidateId == candidateId && a.JobDescriptionId == jobDescriptionId));

    public Task<IReadOnlyList<JobApplication>> ListApplicationsForCandidateAsync(Guid candidateId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<JobApplication>>(_applications.Values
            .Where(a => a.CandidateId == candidateId)
            .OrderByDescending(a => a.UpdatedAtUtc)
            .ToList());

    public Task<IReadOnlyList<JobApplication>> ListApplicationsAsync(Guid? jobDescriptionId = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<JobApplication>>(_applications.Values
            .Where(a => jobDescriptionId is null || a.JobDescriptionId == jobDescriptionId)
            .OrderByDescending(a => a.UpdatedAtUtc)
            .ToList());

    public Task SaveJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default)
    {
        _savedJobs[$"{candidateId:N}:{jobDescriptionId:N}"] = new SavedJobEntry(candidateId, jobDescriptionId, DateTimeOffset.UtcNow);
        return Task.CompletedTask;
    }

    public Task UnsaveJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default)
    {
        _savedJobs.TryRemove($"{candidateId:N}:{jobDescriptionId:N}", out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> ListSavedJobIdsAsync(Guid candidateId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(_savedJobs.Values
            .Where(s => s.CandidateId == candidateId)
            .OrderByDescending(s => s.SavedAtUtc)
            .Select(s => s.JobDescriptionId)
            .ToList());

    public Task<IReadOnlyDictionary<Guid, int>> GetAllSavedJobCountsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, int>>(_savedJobs.Values
            .GroupBy(s => s.JobDescriptionId)
            .ToDictionary(g => g.Key, g => g.Count()));

    public Task<RecruiterCandidateReview?> GetRecruiterReviewAsync(Guid candidateId, CancellationToken ct = default) =>
        Task.FromResult(_reviews.GetValueOrDefault(candidateId));

    public Task SaveRecruiterReviewAsync(RecruiterCandidateReview review, CancellationToken ct = default)
    {
        _reviews[review.CandidateId] = review;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RecruiterCandidateReview>> ListAllRecruiterReviewsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<RecruiterCandidateReview>>(_reviews.Values.ToList());

    public Task DeleteCandidateDataAsync(Guid candidateId, CancellationToken ct = default)
    {
        _candidates.TryRemove(candidateId, out _);
        _reviews.TryRemove(candidateId, out _);
        foreach (var rid in _resumes.Values.Where(r => r.CandidateId == candidateId).Select(r => r.Id).ToList())
            _resumes.TryRemove(rid, out _);
        foreach (var aid in _applications.Values.Where(a => a.CandidateId == candidateId).Select(a => a.Id).ToList())
            _applications.TryRemove(aid, out _);
        foreach (var key in _savedJobs.Values.Where(s => s.CandidateId == candidateId).Select(s => $"{s.CandidateId:N}:{s.JobDescriptionId:N}").ToList())
            _savedJobs.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    private sealed record SavedJobEntry(Guid CandidateId, Guid JobDescriptionId, DateTimeOffset SavedAtUtc);

    public Task AddJobDescriptionAsync(JobDescription jobDescription, CancellationToken ct = default)
    {
        _jobs[jobDescription.Id] = jobDescription;
        return Task.CompletedTask;
    }

    public Task UpdateJobDescriptionAsync(JobDescription jobDescription, CancellationToken ct = default)
    {
        _jobs[jobDescription.Id] = jobDescription;
        return Task.CompletedTask;
    }

    public Task DeleteJobDescriptionAsync(Guid id, CancellationToken ct = default)
    {
        _jobs.TryRemove(id, out _);
        _rankings.TryRemove(id, out _);
        foreach (var eid in _evaluations.Values.Where(e => e.JobDescriptionId == id).Select(e => e.Id).ToList())
            _evaluations.TryRemove(eid, out _);
        foreach (var kid in _interviewKits.Values.Where(k => k.JobDescriptionId == id).Select(k => k.Id).ToList())
            _interviewKits.TryRemove(kid, out _);
        foreach (var aid in _applications.Values.Where(a => a.JobDescriptionId == id).Select(a => a.Id).ToList())
            _applications.TryRemove(aid, out _);
        foreach (var key in _savedJobs.Values.Where(s => s.JobDescriptionId == id).Select(s => $"{s.CandidateId:N}:{s.JobDescriptionId:N}").ToList())
            _savedJobs.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<JobDescription?> GetJobDescriptionAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(_jobs.GetValueOrDefault(id));

    public Task<IReadOnlyList<JobDescription>> ListJobDescriptionsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<JobDescription>>(_jobs.Values.ToList());

    public Task SaveEvaluationAsync(CandidateEvaluation evaluation, CancellationToken ct = default)
    {
        _evaluations[evaluation.Id] = evaluation;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CandidateEvaluation>> GetEvaluationsForJobAsync(Guid jobDescriptionId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CandidateEvaluation>>(
            _evaluations.Values.Where(e => e.JobDescriptionId == jobDescriptionId).ToList());

    public Task<IReadOnlyList<CandidateEvaluation>> ListAllEvaluationsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CandidateEvaluation>>(_evaluations.Values.ToList());

    public Task SaveInterviewKitAsync(InterviewKit kit, CancellationToken ct = default)
    {
        _interviewKits[kit.Id] = kit;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<InterviewKit>> GetInterviewKitsForJobAsync(Guid jobDescriptionId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<InterviewKit>>(
            _interviewKits.Values.Where(k => k.JobDescriptionId == jobDescriptionId).ToList());

    public Task SaveRankingAsync(CandidateRanking ranking, CancellationToken ct = default)
    {
        _rankings[ranking.JobDescriptionId] = ranking;
        return Task.CompletedTask;
    }

    public Task<CandidateRanking?> GetRankingForJobAsync(Guid jobDescriptionId, CancellationToken ct = default) =>
        Task.FromResult(_rankings.GetValueOrDefault(jobDescriptionId));

    public Task<IReadOnlyList<CandidateRanking>> ListAllRankingsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CandidateRanking>>(_rankings.Values.ToList());
}
