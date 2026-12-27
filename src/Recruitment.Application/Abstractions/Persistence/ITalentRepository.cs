using Recruitment.Domain.Entities;

namespace Recruitment.Application.Abstractions.Persistence;

/// <summary>
/// The centralised talent repository — persistence for candidates, resumes,
/// job descriptions, applications, evaluations, interview kits and rankings.
/// </summary>
public interface ITalentRepository
{
    // Candidates
    Task AddCandidateAsync(Candidate candidate, CancellationToken ct = default);
    Task UpdateCandidateAsync(Candidate candidate, CancellationToken ct = default);
    Task<Candidate?> GetCandidateAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Candidate>> ListCandidatesAsync(CancellationToken ct = default);
    Task DeleteCandidateDataAsync(Guid candidateId, CancellationToken ct = default);

    // Resumes
    Task AddResumeAsync(Resume resume, CancellationToken ct = default);
    Task UpdateResumeAsync(Resume resume, CancellationToken ct = default);
    Task<Resume?> GetResumeAsync(Guid id, CancellationToken ct = default);
    Task<Resume?> GetLatestResumeForCandidateAsync(Guid candidateId, CancellationToken ct = default);
    Task<IReadOnlyList<Resume>> ListResumesForCandidateAsync(Guid candidateId, CancellationToken ct = default);
    Task<IReadOnlyList<Resume>> ListAllResumesAsync(CancellationToken ct = default);
    Task SetActiveResumeAsync(Guid candidateId, Guid resumeId, CancellationToken ct = default);

    // Job descriptions
    Task AddJobDescriptionAsync(JobDescription jobDescription, CancellationToken ct = default);
    Task UpdateJobDescriptionAsync(JobDescription jobDescription, CancellationToken ct = default);
    Task DeleteJobDescriptionAsync(Guid id, CancellationToken ct = default);
    Task<JobDescription?> GetJobDescriptionAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<JobDescription>> ListJobDescriptionsAsync(CancellationToken ct = default);

    // Applications
    Task AddApplicationAsync(JobApplication application, CancellationToken ct = default);
    Task UpdateApplicationAsync(JobApplication application, CancellationToken ct = default);
    Task<JobApplication?> GetApplicationAsync(Guid id, CancellationToken ct = default);
    Task<JobApplication?> GetApplicationByCandidateAndJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default);
    Task<IReadOnlyList<JobApplication>> ListApplicationsForCandidateAsync(Guid candidateId, CancellationToken ct = default);
    Task<IReadOnlyList<JobApplication>> ListApplicationsAsync(Guid? jobDescriptionId = null, CancellationToken ct = default);

    // Saved / bookmarked jobs (keyed by candidateId)
    Task SaveJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default);
    Task UnsaveJobAsync(Guid candidateId, Guid jobDescriptionId, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> ListSavedJobIdsAsync(Guid candidateId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, int>> GetAllSavedJobCountsAsync(CancellationToken ct = default);

    // Recruiter-only private candidate reviews (star ratings, tags, notes)
    Task<RecruiterCandidateReview?> GetRecruiterReviewAsync(Guid candidateId, CancellationToken ct = default);
    Task SaveRecruiterReviewAsync(RecruiterCandidateReview review, CancellationToken ct = default);
    Task<IReadOnlyList<RecruiterCandidateReview>> ListAllRecruiterReviewsAsync(CancellationToken ct = default);

    // Evaluations
    Task SaveEvaluationAsync(CandidateEvaluation evaluation, CancellationToken ct = default);
    Task<IReadOnlyList<CandidateEvaluation>> GetEvaluationsForJobAsync(Guid jobDescriptionId, CancellationToken ct = default);
    Task<IReadOnlyList<CandidateEvaluation>> ListAllEvaluationsAsync(CancellationToken ct = default);

    // Interview kits
    Task SaveInterviewKitAsync(InterviewKit kit, CancellationToken ct = default);
    Task<IReadOnlyList<InterviewKit>> GetInterviewKitsForJobAsync(Guid jobDescriptionId, CancellationToken ct = default);

    // Rankings
    Task SaveRankingAsync(CandidateRanking ranking, CancellationToken ct = default);
    Task<CandidateRanking?> GetRankingForJobAsync(Guid jobDescriptionId, CancellationToken ct = default);
    Task<IReadOnlyList<CandidateRanking>> ListAllRankingsAsync(CancellationToken ct = default);
}
