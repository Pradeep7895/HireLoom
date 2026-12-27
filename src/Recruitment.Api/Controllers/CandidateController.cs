using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Features.Candidates;
using Recruitment.Application.Mapping;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.Rules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Api.Controllers;

/// <summary>Candidate APIs — list/inspect profiles (recruiters), self-profile &amp; inline editing (candidate portal).</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class CandidateController : ControllerBase
{
    private readonly IQueryHandler<ListCandidatesQuery, IReadOnlyList<CandidateDto>> _list;
    private readonly ITalentRepository _repository;
    private readonly IUserStore _users;
    private readonly ICurrentUser _currentUser;
    private readonly IEmbeddingGenerator _embeddings;
    private readonly IVectorStore _vectorStore;
    private readonly IAuditLogger _audit;

    public CandidateController(
        IQueryHandler<ListCandidatesQuery, IReadOnlyList<CandidateDto>> list,
        ITalentRepository repository,
        IUserStore users,
        ICurrentUser currentUser,
        IEmbeddingGenerator embeddings,
        IVectorStore vectorStore,
        IAuditLogger audit)
    {
        _list = list;
        _repository = repository;
        _users = users;
        _currentUser = currentUser;
        _embeddings = embeddings;
        _vectorStore = vectorStore;
        _audit = audit;
    }

    /// <summary>List every parsed candidate profile (recruiter portal).</summary>
    [HttpGet]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<IReadOnlyList<CandidateDto>>> GetAll(CancellationToken ct)
        => Ok(await _list.HandleAsync(new ListCandidatesQuery(), ct));

    /// <summary>
    /// Natural-language semantic talent search over indexed candidate resume embeddings.
    /// Returns candidates ranked by cosine similarity with a short context snippet.
    /// </summary>
    [HttpGet("search")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<IReadOnlyList<CandidateSearchHitDto>>> Search(
        [FromQuery] string? q,
        [FromQuery] int topK = 10,
        CancellationToken ct = default)
    {
        var query = q?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            return Ok(Array.Empty<CandidateSearchHitDto>());
        }

        var clampedTopK = Math.Clamp(topK, 1, 50);
        var embedding = await _embeddings.GenerateAsync(query, ct);
        var hits = await _vectorStore.SearchAsync(embedding, clampedTopK, DocumentCategory.CandidateResume, ct);

        var candidates = (await _repository.ListCandidatesAsync(ct))
            .ToDictionary(c => c.Id);

        var results = new List<CandidateSearchHitDto>();
        var seen = new HashSet<Guid>();
        foreach (var hit in hits)
        {
            if (!Guid.TryParse(hit.Id, out var candidateId) || !seen.Add(candidateId))
            {
                continue;
            }

            if (!candidates.TryGetValue(candidateId, out var candidate))
            {
                continue;
            }

            var latestResume = await _repository.GetLatestResumeForCandidateAsync(candidateId, ct);
            var collapsed = string.Join(' ', (hit.Content ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var snippet = collapsed.Length > 180 ? collapsed[..180] + "…" : collapsed;
            var pctScore = Math.Round(Math.Clamp(hit.Score, 0, 1) * 100, 1);

            results.Add(new CandidateSearchHitDto(candidate.ToDto(latestResume), pctScore, snippet));
        }

        return Ok(results);
    }

    /// <summary>List all recruiter-only private reviews (ratings, tags, notes) for the recruiter portal.</summary>
    [HttpGet("reviews")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<IReadOnlyList<RecruiterCandidateReviewDto>>> ListReviews(CancellationToken ct)
    {
        var reviews = await _repository.ListAllRecruiterReviewsAsync(ct);
        return Ok(reviews.Select(r => r.ToDto()).ToList());
    }

    /// <summary>Fetch a single candidate's private recruiter review (empty defaults if none saved yet).</summary>
    [HttpGet("{id:guid}/review")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<RecruiterCandidateReviewDto>> GetReview(Guid id, CancellationToken ct)
    {
        var candidate = await _repository.GetCandidateAsync(id, ct);
        if (candidate is null)
        {
            return NotFound(new { message = $"Candidate {id} was not found." });
        }

        var review = await _repository.GetRecruiterReviewAsync(id, ct) ?? new RecruiterCandidateReview(id);
        return Ok(review.ToDto());
    }

    /// <summary>Update a candidate's recruiter-only star rating (0-5) and custom tags.</summary>
    [HttpPut("{id:guid}/review")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<RecruiterCandidateReviewDto>> UpdateReview(
        Guid id,
        [FromBody] UpdateRecruiterReviewRequestDto dto,
        CancellationToken ct)
    {
        var candidate = await _repository.GetCandidateAsync(id, ct);
        if (candidate is null)
        {
            return NotFound(new { message = $"Candidate {id} was not found." });
        }

        var review = await _repository.GetRecruiterReviewAsync(id, ct) ?? new RecruiterCandidateReview(id);
        review.SetRating(dto.StarRating);
        review.ReplaceTags(dto.Tags ?? Array.Empty<string>());
        await _repository.SaveRecruiterReviewAsync(review, ct);

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "RecruiterReviewUpdated", nameof(Candidate), id.ToString(),
            $"Updated rating to {review.StarRating}/5 with {review.Tags.Count} tag(s)."), ct);

        return Ok(review.ToDto());
    }

    /// <summary>Append a private timestamped recruiter note to a candidate's review thread.</summary>
    [HttpPost("{id:guid}/notes")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<RecruiterCandidateReviewDto>> AddNote(
        Guid id,
        [FromBody] AddRecruiterNoteRequestDto dto,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.Content))
        {
            return BadRequest(new { message = "Note content is required." });
        }

        var candidate = await _repository.GetCandidateAsync(id, ct);
        if (candidate is null)
        {
            return NotFound(new { message = $"Candidate {id} was not found." });
        }

        var review = await _repository.GetRecruiterReviewAsync(id, ct) ?? new RecruiterCandidateReview(id);
        review.AddNote(_currentUser.Name, dto.Content);
        await _repository.SaveRecruiterReviewAsync(review, ct);

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "RecruiterNoteAdded", nameof(Candidate), id.ToString(),
            "Added a private recruiter note."), ct);

        return Ok(review.ToDto());
    }

    /// <summary>Delete a private recruiter note from a candidate's review thread.</summary>
    [HttpDelete("{id:guid}/notes/{noteId:guid}")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<RecruiterCandidateReviewDto>> DeleteNote(Guid id, Guid noteId, CancellationToken ct)
    {
        var review = await _repository.GetRecruiterReviewAsync(id, ct);
        if (review is null)
        {
            return NotFound(new { message = $"Review for candidate {id} was not found." });
        }

        if (!review.RemoveNote(noteId))
        {
            return NotFound(new { message = $"Note {noteId} was not found." });
        }

        await _repository.SaveRecruiterReviewAsync(review, ct);
        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "RecruiterNoteDeleted", nameof(Candidate), id.ToString(),
            $"Deleted private recruiter note {noteId}."), ct);

        return Ok(review.ToDto());
    }

    /// <summary>Fetch a single candidate's full structured profile (recruiter detail drawer).</summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = RecruitmentPolicies.Recruiters)]
    public async Task<ActionResult<CandidateDto>> GetById(Guid id, CancellationToken ct)
    {
        var candidate = await _repository.GetCandidateAsync(id, ct);
        if (candidate is null)
        {
            return NotFound(new { message = $"Candidate {id} was not found." });
        }

        var latestResume = await _repository.GetLatestResumeForCandidateAsync(id, ct);
        return Ok(candidate.ToDto(latestResume));
    }

    /// <summary>The signed-in candidate's own parsed profile, or 204 if none uploaded yet.</summary>
    [HttpGet("me")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<CandidateDto>> Me(CancellationToken ct)
    {
        var candidateId = (await _users.FindAsync(_currentUser.Username, ct))?.CandidateId;
        if (candidateId is null)
        {
            return NoContent();
        }

        var candidate = await _repository.GetCandidateAsync(candidateId.Value, ct);
        if (candidate is null)
        {
            return NoContent();
        }

        var latestResume = await _repository.GetLatestResumeForCandidateAsync(candidate.Id, ct);
        return Ok(candidate.ToDto(latestResume));
    }

    /// <summary>
    /// Inline profile editing (CRUD) for the signed-in candidate. Creates a linked profile
    /// if the candidate hasn't uploaded a resume yet, or updates the existing profile in place
    /// and refreshes the vector store embedding for RAG matching.
    /// </summary>
    [HttpPut("me")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<CandidateDto>> UpdateMe([FromBody] UpdateCandidateProfileDto dto, CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        Candidate? candidate = user?.CandidateId is { } cid
            ? await _repository.GetCandidateAsync(cid, ct)
            : null;

        var isNew = candidate is null;
        if (candidate is null)
        {
            candidate = new Candidate(dto.FullName, dto.Email, dto.Phone, dto.Location, dto.Headline);
            candidate.UpdateProfile(dto.FullName, dto.Email, dto.Phone, dto.Location, dto.Headline, dto.TotalYearsExperience);
        }
        else
        {
            candidate.UpdateProfile(dto.FullName, dto.Email, dto.Phone, dto.Location, dto.Headline, dto.TotalYearsExperience);
        }

        candidate.ReplaceSkills(dto.Skills
            .Where(s => !string.IsNullOrWhiteSpace(s.Name))
            .Select(s => new Skill(s.Name, s.Category, s.YearsOfExperience, s.Proficiency)));

        candidate.ReplaceExperiences(dto.Experiences
            .Where(e => !string.IsNullOrWhiteSpace(e.Company) || !string.IsNullOrWhiteSpace(e.Role))
            .Select(e => new Experience
            {
                Company = e.Company?.Trim() ?? string.Empty,
                Role = e.Role?.Trim() ?? string.Empty,
                Years = Math.Max(0, e.Years),
                Description = string.IsNullOrWhiteSpace(e.Description) ? null : e.Description.Trim()
            }));

        candidate.ReplaceEducation(dto.Education
            .Where(ed => !string.IsNullOrWhiteSpace(ed.Institution) || !string.IsNullOrWhiteSpace(ed.Degree))
            .Select(ed => new Education
            {
                Institution = ed.Institution?.Trim() ?? string.Empty,
                Degree = ed.Degree?.Trim() ?? string.Empty,
                FieldOfStudy = string.IsNullOrWhiteSpace(ed.FieldOfStudy) ? null : ed.FieldOfStudy.Trim(),
                GraduationYear = ed.GraduationYear
            }));

        candidate.ReplaceCertifications(dto.Certifications
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new Certification
            {
                Name = c.Name.Trim(),
                Issuer = string.IsNullOrWhiteSpace(c.Issuer) ? null : c.Issuer.Trim(),
                Year = c.Year
            }));

        if (dto.SocialLinks is not null)
        {
            candidate.SetSocialLinks(new SocialLinks(
                dto.SocialLinks.GitHubUrl,
                dto.SocialLinks.LinkedInUrl,
                dto.SocialLinks.PortfolioUrl));
        }

        if (dto.JobPreferences is not null)
        {
            candidate.SetJobPreferences(new JobPreferences(
                dto.JobPreferences.PreferredWorkMode,
                dto.JobPreferences.TargetRoles,
                dto.JobPreferences.PreferredLocations,
                dto.JobPreferences.NoticePeriod,
                dto.JobPreferences.ExpectedSalaryRange,
                dto.JobPreferences.OpenToWork));
        }

        if (isNew)
        {
            await _repository.AddCandidateAsync(candidate, ct);
            await _users.LinkCandidateAsync(_currentUser.Username, candidate.Id, ct);
        }
        else
        {
            await _repository.UpdateCandidateAsync(candidate, ct);
        }

        // Refresh RAG vector embedding so recruiter matching stays current after edits.
        var summaryText = $"{candidate.FullName}\n{candidate.Headline}\n{candidate.Location}\n" +
                          $"Skills: {string.Join(", ", candidate.Skills.Select(s => s.Name))}\n" +
                          $"Experience: {string.Join("; ", candidate.Experiences.Select(e => $"{e.Role} at {e.Company}: {e.Description}"))}";
        var embedding = await _embeddings.GenerateAsync(summaryText, ct);
        await _vectorStore.UpsertAsync(new VectorRecord
        {
            Id = candidate.Id.ToString("N"),
            Content = summaryText,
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

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "CandidateProfileUpdated", nameof(Candidate), candidate.Id.ToString(),
            $"Updated profile ({candidate.Skills.Count} skills, {candidate.Experiences.Count} roles)."), ct);

        var latestResume = await _repository.GetLatestResumeForCandidateAsync(candidate.Id, ct);
        return Ok(candidate.ToDto(latestResume));
    }

    /// <summary>Real-time activity and notification feed for the signed-in candidate.</summary>
    [HttpGet("me/notifications")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<ActionResult<IReadOnlyList<NotificationItemDto>>> MyNotifications(CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user?.CandidateId is not { } candidateId)
        {
            return Ok(Array.Empty<NotificationItemDto>());
        }

        var candidate = await _repository.GetCandidateAsync(candidateId, ct);
        if (candidate is null)
        {
            return Ok(Array.Empty<NotificationItemDto>());
        }

        return Ok(await BuildNotificationsAsync(candidate, ct));
    }

    /// <summary>GDPR-style JSON export of all personal profile, resume, application, and activity data.</summary>
    [HttpGet("me/export")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<IActionResult> ExportMyData(CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        var roles = User.FindAll(RecruitmentClaims.Role).Select(c => c.Value).Distinct().ToList();
        var account = new UserProfileDto(_currentUser.Username, user?.DisplayName ?? _currentUser.Name, roles, user?.CandidateId);

        CandidateDto? profile = null;
        IReadOnlyList<ResumeVersionDto> resumes = Array.Empty<ResumeVersionDto>();
        IReadOnlyList<JobApplicationDto> applications = Array.Empty<JobApplicationDto>();
        IReadOnlyList<Guid> savedJobIds = Array.Empty<Guid>();
        IReadOnlyList<NotificationItemDto> notifications = Array.Empty<NotificationItemDto>();

        if (user?.CandidateId is { } cid)
        {
            var candidate = await _repository.GetCandidateAsync(cid, ct);
            if (candidate is not null)
            {
                var latest = await _repository.GetLatestResumeForCandidateAsync(cid, ct);
                profile = candidate.ToDto(latest);
                resumes = (await _repository.ListResumesForCandidateAsync(cid, ct)).Select(r => r.ToVersionDto()).ToList();
                applications = (await _repository.ListApplicationsForCandidateAsync(cid, ct)).Select(a => a.ToDto()).ToList();
                savedJobIds = await _repository.ListSavedJobIdsAsync(cid, ct);
                notifications = await BuildNotificationsAsync(candidate, ct);
            }
        }

        var export = new CandidateDataExportDto(DateTimeOffset.UtcNow, account, profile, resumes, applications, savedJobIds, notifications);
        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(export, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        });

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "CandidateDataExported", nameof(Candidate), user?.CandidateId?.ToString(),
            "GDPR JSON export downloaded."), ct);

        return File(bytes, "application/json", "my-recruitment-data.json");
    }

    /// <summary>GDPR-style deletion of the signed-in candidate's profile, resumes, applications, bookmarks, and embedding.</summary>
    [HttpDelete("me")]
    [Authorize(Policy = RecruitmentPolicies.CandidatePortal)]
    public async Task<IActionResult> DeleteMyProfile(CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user?.CandidateId is not { } cid)
        {
            return NotFound(new { message = "No candidate profile found to delete." });
        }

        await _repository.DeleteCandidateDataAsync(cid, ct);
        await _vectorStore.DeleteAsync(cid.ToString("N"), ct);
        await _users.UnlinkCandidateAsync(_currentUser.Username, ct);

        await _audit.LogAsync(new AuditEntry(_currentUser.Name, "CandidateProfileDeleted", nameof(Candidate), cid.ToString(),
            "Candidate deleted profile, resumes, applications, and saved jobs."), ct);

        return Ok(new { message = "Your profile, resumes, and application data have been permanently deleted." });
    }

    private async Task<IReadOnlyList<NotificationItemDto>> BuildNotificationsAsync(Candidate candidate, CancellationToken ct)
    {
        var items = new List<NotificationItemDto>();

        // 1. High-match job alerts (>= 70%)
        var jobs = await _repository.ListJobDescriptionsAsync(ct);
        foreach (var job in jobs)
        {
            var score = SkillMatchingRules.CalculateFitScore(candidate, job);
            if (score.Value >= 70)
            {
                items.Add(new NotificationItemDto(
                    "Match",
                    $"Strong match: {score.Value:0}%",
                    $"You matched {score.Value:0}% for {job.Title}.",
                    job.CreatedAtUtc,
                    "/Portal/Jobs"));
            }
        }

        // 2. Application status transitions
        var apps = await _repository.ListApplicationsForCandidateAsync(candidate.Id, ct);
        foreach (var app in apps)
        {
            foreach (var h in app.StatusHistory)
            {
                var msg = h.Status == ApplicationStatus.Applied
                    ? $"You applied to {app.JobTitle}."
                    : $"Your application for {app.JobTitle} moved to {h.Status}.";
                items.Add(new NotificationItemDto("Application", $"Application: {h.Status}", msg, h.ChangedAtUtc, "/Portal/Applications"));
            }

            if (app.ScheduledInterview is { } iv)
            {
                items.Add(new NotificationItemDto(
                    "Interview",
                    $"Interview scheduled ({iv.Format})",
                    $"{app.JobTitle}: {iv.ScheduledAtUtc.ToLocalTime():g} ({iv.DurationMinutes} min). Download your .ics invite from My Applications.",
                    iv.ScheduledByUtc,
                    "/Portal/Applications"));
            }
        }

        // 3. Resume parse events
        var resumes = await _repository.ListResumesForCandidateAsync(candidate.Id, ct);
        foreach (var r in resumes)
        {
            items.Add(new NotificationItemDto(
                "Resume",
                r.Status == ResumeStatus.Failed ? "Resume processing issue" : "Resume parsed successfully",
                $"Resume '{r.FileName}' is {r.Status}{(r.IsActive ? " (Active)" : "")}.",
                r.CreatedAtUtc,
                "/Resume"));
        }

        return items.OrderByDescending(i => i.TimestampUtc).Take(25).ToList();
    }
}
