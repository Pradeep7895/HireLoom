using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Recruitment.Application.DTOs;

namespace Recruitment.Web.Services;

/// <summary>
/// Typed HTTP client the MVC frontend uses to talk to the ASP.NET Core Web API backend.
/// The signed-in user's JWT is read from the auth cookie and forwarded as a bearer token.
/// </summary>
public class RecruitmentApiClient
{
    public const string AccessTokenClaim = "access_token";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;
    private readonly ILogger<RecruitmentApiClient> _logger;

    public RecruitmentApiClient(HttpClient http, IHttpContextAccessor httpContext, ILogger<RecruitmentApiClient> logger)
    {
        _http = http;
        _logger = logger;

        var token = httpContext.HttpContext?.User.FindFirst(AccessTokenClaim)?.Value;
        if (!string.IsNullOrWhiteSpace(token))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    // ----- Authentication -----

    public async Task<(AuthResultDto? Result, string? Error)> LoginAsync(LoginRequestDto request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/auth/login", request, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions, ct), null);
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return (null, "Invalid username or password.");
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            return (null, await ReadErrorMessageAsync(response, "This account has been disabled. Contact an administrator.", ct));
        }

        response.EnsureSuccessStatusCode();
        return (null, "Sign-in failed.");
    }

    public async Task<(AuthResultDto? Result, string? Error)> RegisterAsync(RegisterRequestDto request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/auth/register", request, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Registration failed.", ct));
    }

    public async Task<(AuthResultDto? Result, string? Error)> CreateStaffAccountAsync(CreateStaffAccountRequestDto request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/auth/staff", request, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Staff account creation failed.", ct));
    }

    public async Task<(bool Success, string? Error)> ChangePasswordAsync(ChangePasswordRequestDto request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/auth/change-password", request, JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (true, null)
            : (false, await ReadErrorMessageAsync(response, "Could not change password.", ct));
    }

    // ----- Admin User Management -----

    public async Task<IReadOnlyList<AdminUserSummaryDto>> ListAdminUsersAsync(string? search = null, string? tab = null, CancellationToken ct = default)
    {
        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(search)) qs.Add($"search={Uri.EscapeDataString(search.Trim())}");
        if (!string.IsNullOrWhiteSpace(tab)) qs.Add($"tab={Uri.EscapeDataString(tab.Trim())}");
        var url = qs.Count > 0 ? $"api/admin/users?{string.Join("&", qs)}" : "api/admin/users";
        return await _http.GetFromJsonAsync<IReadOnlyList<AdminUserSummaryDto>>(url, JsonOptions, ct)
               ?? Array.Empty<AdminUserSummaryDto>();
    }

    public async Task<(bool Success, string? Error)> UpdateUserRolesAsync(string username, IReadOnlyList<string> roles, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/admin/users/{Uri.EscapeDataString(username)}/roles", new UpdateUserRolesRequestDto(roles), JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (true, null)
            : (false, await ReadErrorMessageAsync(response, "Could not update roles.", ct));
    }

    public async Task<(bool Success, string? Error)> SetUserStatusAsync(string username, bool isDisabled, CancellationToken ct = default)
    {
        var response = await _http.PatchAsJsonAsync($"api/admin/users/{Uri.EscapeDataString(username)}/status", new SetUserStatusRequestDto(isDisabled), JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (true, null)
            : (false, await ReadErrorMessageAsync(response, "Could not update account status.", ct));
    }

    public async Task<(bool Success, string? Error)> AdminResetPasswordAsync(string username, string newPassword, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/admin/users/{Uri.EscapeDataString(username)}/reset-password", new AdminResetPasswordRequestDto(newPassword), JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (true, null)
            : (false, await ReadErrorMessageAsync(response, "Could not reset password.", ct));
    }

    public async Task<IReadOnlyList<AuditEntryDto>> GetSecurityEventsAsync(int count = 40, CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<AuditEntryDto>>($"api/admin/users/security-events?count={count}", JsonOptions, ct)
        ?? Array.Empty<AuditEntryDto>();

    // ----- Admin System & AI Observability -----

    public async Task<SystemObservabilityOverviewDto?> GetSystemOverviewAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<SystemObservabilityOverviewDto>("api/admin/system/overview", JsonOptions, ct);

    public async Task<AiConnectionTestResultDto?> TestAiConnectionAsync(CancellationToken ct = default)
    {
        var response = await _http.PostAsync("api/admin/system/test-ai", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<AiConnectionTestResultDto>(JsonOptions, ct)
            : null;
    }

    public async Task<RebuildEmbeddingsResultDto?> RebuildEmbeddingsAsync(CancellationToken ct = default)
    {
        var response = await _http.PostAsync("api/admin/system/rebuild-embeddings", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<RebuildEmbeddingsResultDto>(JsonOptions, ct)
            : null;
    }

    public async Task<(byte[] Bytes, string FileName)?> DownloadDatabaseBackupAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/admin/system/backup", ct);
        if (!response.IsSuccessStatusCode) return null;

        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"recruitment-backup-{DateTime.UtcNow:yyyyMMdd}.db";
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return (bytes, fileName);
    }

    // ----- Resume -----

    public async Task<(ResumeUploadResultDto? Result, string? Error)> UploadResumeWithResultAsync(Stream file, string fileName, CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(file);
        content.Add(fileContent, "file", fileName);
        var response = await _http.PostAsync("api/resume/upload", content, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<ResumeUploadResultDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Resume upload failed.", ct));
    }

    public async Task<ResumeUploadResultDto?> UploadResumeAsync(Stream file, string fileName, CancellationToken ct = default)
    {
        var (result, error) = await UploadResumeWithResultAsync(file, fileName, ct);
        if (result is null)
        {
            throw new InvalidOperationException(error ?? "Resume upload failed.");
        }

        return result;
    }

    public async Task<IReadOnlyList<ResumeVersionDto>> GetMyResumesAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<ResumeVersionDto>>("api/resume/me", JsonOptions, ct)
        ?? Array.Empty<ResumeVersionDto>();

    public async Task<IReadOnlyList<ResumeLibraryItemDto>> ListAllResumesAsync(string? q = null, string? status = null, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(q)) query.Add($"q={Uri.EscapeDataString(q.Trim())}");
        if (!string.IsNullOrWhiteSpace(status)) query.Add($"status={Uri.EscapeDataString(status.Trim())}");
        var url = query.Count > 0 ? $"api/resume?{string.Join("&", query)}" : "api/resume";
        return await _http.GetFromJsonAsync<IReadOnlyList<ResumeLibraryItemDto>>(url, JsonOptions, ct)
               ?? Array.Empty<ResumeLibraryItemDto>();
    }

    public async Task<(ResumeUploadResultDto? Result, string? Error)> ReprocessResumeAsync(Guid resumeId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/resume/{resumeId}/reprocess", null, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<ResumeUploadResultDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not re-process resume.", ct));
    }

    public async Task<bool> ActivateResumeAsync(Guid resumeId, CancellationToken ct = default)
    {
        var response = await _http.PutAsync($"api/resume/{resumeId}/activate", null, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<(Stream Stream, string ContentType, string FileName)?> DownloadResumeAsync(Guid resumeId, bool inline = false, CancellationToken ct = default)
    {
        var url = inline ? $"api/resume/{resumeId}/download?inline=true" : $"api/resume/{resumeId}/download";
        var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"resume_{resumeId:N}";
        var stream = await response.Content.ReadAsStreamAsync(ct);
        return (stream, contentType, fileName);
    }

    // ----- Candidates -----

    public async Task<IReadOnlyList<CandidateDto>> GetCandidatesAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<CandidateDto>>("api/candidate", JsonOptions, ct) ?? Array.Empty<CandidateDto>();

    public async Task<IReadOnlyList<CandidateSearchHitDto>> SearchCandidatesAsync(string q, int topK = 10, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q)) return Array.Empty<CandidateSearchHitDto>();
        var url = $"api/candidate/search?q={Uri.EscapeDataString(q.Trim())}&topK={topK}";
        return await _http.GetFromJsonAsync<IReadOnlyList<CandidateSearchHitDto>>(url, JsonOptions, ct)
               ?? Array.Empty<CandidateSearchHitDto>();
    }

    public async Task<IReadOnlyList<RecruiterCandidateReviewDto>> GetAllRecruiterReviewsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<RecruiterCandidateReviewDto>>("api/candidate/reviews", JsonOptions, ct)
        ?? Array.Empty<RecruiterCandidateReviewDto>();

    public async Task<RecruiterCandidateReviewDto?> GetRecruiterReviewAsync(Guid candidateId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/candidate/{candidateId}/review", ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<RecruiterCandidateReviewDto>(JsonOptions, ct);
    }

    public async Task<(RecruiterCandidateReviewDto? Review, string? Error)> UpdateRecruiterReviewAsync(
        Guid candidateId,
        UpdateRecruiterReviewRequestDto dto,
        CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/candidate/{candidateId}/review", dto, JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<RecruiterCandidateReviewDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not save review.", ct));
    }

    public async Task<(RecruiterCandidateReviewDto? Review, string? Error)> AddRecruiterNoteAsync(
        Guid candidateId,
        string content,
        CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/candidate/{candidateId}/notes", new AddRecruiterNoteRequestDto(content), JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<RecruiterCandidateReviewDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not add note.", ct));
    }

    public async Task<(RecruiterCandidateReviewDto? Review, string? Error)> DeleteRecruiterNoteAsync(
        Guid candidateId,
        Guid noteId,
        CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/candidate/{candidateId}/notes/{noteId}", ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<RecruiterCandidateReviewDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not delete note.", ct));
    }

    public async Task<CandidateDto?> GetMyProfileAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/candidate/me", ct);
        if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<CandidateDto>(JsonOptions, ct);
    }

    public async Task<(CandidateDto? Profile, string? Error)> UpdateMyProfileAsync(UpdateCandidateProfileDto dto, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync("api/candidate/me", dto, JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<CandidateDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not update profile.", ct));
    }

    public async Task<IReadOnlyList<NotificationItemDto>> GetMyNotificationsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<NotificationItemDto>>("api/candidate/me/notifications", JsonOptions, ct)
        ?? Array.Empty<NotificationItemDto>();

    public async Task<byte[]?> ExportMyDataAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/candidate/me/export", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
    }

    public async Task<(bool Success, string? Error)> DeleteMyProfileAsync(CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync("api/candidate/me", ct);
        return response.IsSuccessStatusCode
            ? (true, null)
            : (false, await ReadErrorMessageAsync(response, "Could not delete profile.", ct));
    }

    public async Task<(bool Success, string? Error)> ToggleSaveJobAsync(Guid jobId, bool save, CancellationToken ct = default)
    {
        var response = save
            ? await _http.PostAsync($"api/jobdescription/{jobId}/save", null, ct)
            : await _http.DeleteAsync($"api/jobdescription/{jobId}/save", ct);
        return response.IsSuccessStatusCode
            ? (true, null)
            : (false, await ReadErrorMessageAsync(response, "Could not update bookmark.", ct));
    }

    // ----- Job descriptions -----

    public async Task<IReadOnlyList<JobDescriptionDto>> GetJobDescriptionsAsync(bool includeClosed = false, CancellationToken ct = default)
    {
        var url = includeClosed ? "api/jobdescription?includeClosed=true" : "api/jobdescription";
        return await _http.GetFromJsonAsync<IReadOnlyList<JobDescriptionDto>>(url, JsonOptions, ct) ?? Array.Empty<JobDescriptionDto>();
    }

    public async Task<JobDescriptionDto?> GetJobDescriptionAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/jobdescription/{id}", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions, ct) : null;
    }

    public async Task<IReadOnlyList<JobDescriptionStatsDto>> GetJobDescriptionStatsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<JobDescriptionStatsDto>>("api/jobdescription/stats", JsonOptions, ct)
        ?? Array.Empty<JobDescriptionStatsDto>();

    public async Task<IReadOnlyList<JobMatchPreviewDto>> GetJobMatchesAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<JobMatchPreviewDto>>("api/jobdescription/matches", JsonOptions, ct) ?? Array.Empty<JobMatchPreviewDto>();

    public async Task<JobDescriptionDto?> CreateJobDescriptionAsync(CreateJobDescriptionDto dto, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/jobdescription", dto, JsonOptions, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions, ct);
    }

    public async Task<(JobDescriptionDto? Job, string? Error)> UpdateJobDescriptionAsync(Guid id, UpdateJobDescriptionDto dto, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/jobdescription/{id}", dto, JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions, ct), null)
            : (null, await ReadErrorMessageAsync(response, "Could not update job description.", ct));
    }

    public async Task<(JobDescriptionDto? Job, string? Error)> SetJobStatusAsync(Guid id, bool isOpen, CancellationToken ct = default)
    {
        var response = await _http.PatchAsJsonAsync($"api/jobdescription/{id}/status", new SetJobStatusRequestDto(isOpen), JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions, ct), null)
            : (null, await ReadErrorMessageAsync(response, "Could not update job status.", ct));
    }

    public async Task<(bool Success, string? Error)> DeleteJobDescriptionAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/jobdescription/{id}", ct);
        return response.IsSuccessStatusCode
            ? (true, null)
            : (false, await ReadErrorMessageAsync(response, "Could not delete job description.", ct));
    }

    public async Task<(GenerateJobDescriptionResponseDto? Draft, string? Error)> GenerateJobDescriptionAsync(string prompt, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/jobdescription/generate", new GenerateJobDescriptionRequestDto(prompt), JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<GenerateJobDescriptionResponseDto>(JsonOptions, ct), null)
            : (null, await ReadErrorMessageAsync(response, "Could not generate job description.", ct));
    }

    // ----- Applications -----

    public async Task<(JobApplicationDto? Application, string? Error)> ApplyAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/application/apply", new ApplyJobRequestDto(jobId), JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not submit application.", ct));
    }

    public async Task<IReadOnlyList<JobApplicationDto>> GetMyApplicationsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<JobApplicationDto>>("api/application/me", JsonOptions, ct)
        ?? Array.Empty<JobApplicationDto>();

    public async Task<IReadOnlyList<JobApplicationDto>> GetAllApplicationsAsync(Guid? jobId = null, CancellationToken ct = default)
    {
        var url = jobId is { } id ? $"api/application?jobId={id}" : "api/application";
        return await _http.GetFromJsonAsync<IReadOnlyList<JobApplicationDto>>(url, JsonOptions, ct)
               ?? Array.Empty<JobApplicationDto>();
    }

    public async Task<(JobApplicationDto? Application, string? Error)> UpdateApplicationStatusAsync(Guid applicationId, UpdateApplicationStatusRequestDto dto, CancellationToken ct = default)
    {
        var response = await _http.PatchAsJsonAsync($"api/application/{applicationId}/status", dto, JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not update status.", ct));
    }

    public async Task<(IReadOnlyList<JobApplicationDto>? Applications, string? Error)> BulkUpdateApplicationStatusAsync(
        BulkUpdateApplicationStatusRequestDto dto,
        CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/application/bulk-status", dto, JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<IReadOnlyList<JobApplicationDto>>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not update applications.", ct));
    }

    public async Task<(JobApplicationDto? Application, string? Error)> ScheduleInterviewAsync(
        Guid applicationId,
        ScheduleInterviewRequestDto dto,
        CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/application/{applicationId}/interview", dto, JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not schedule interview.", ct));
    }

    public async Task<(JobApplicationDto? Application, string? Error)> CancelInterviewAsync(
        Guid applicationId,
        string? reason = null,
        CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(reason)
            ? $"api/application/{applicationId}/interview"
            : $"api/application/{applicationId}/interview?reason={Uri.EscapeDataString(reason)}";
        var response = await _http.DeleteAsync(url, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not cancel interview.", ct));
    }

    public async Task<(byte[] Bytes, string FileName)?> DownloadInterviewIcsAsync(Guid applicationId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/application/{applicationId}/interview.ics", ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? "interview.ics";
        return (bytes, fileName);
    }

    // ----- AI Career Coach -----

    public async Task<(ResumeTipsResultDto? Tips, string? Error)> GetResumeTipsAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/coach/resume-tips/{jobId}", null, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<ResumeTipsResultDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not generate resume tips.", ct));
    }

    public async Task<(InterviewKitDto? Kit, string? Error)> GeneratePracticeQuestionsAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/coach/interview-questions/{jobId}", null, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<InterviewKitDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not generate interview questions.", ct));
    }

    public async Task<(InterviewFeedbackResultDto? Feedback, string? Error)> GetInterviewFeedbackAsync(InterviewFeedbackRequestDto dto, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/coach/interview-feedback", dto, JsonOptions, ct);
        if (response.IsSuccessStatusCode)
        {
            return (await response.Content.ReadFromJsonAsync<InterviewFeedbackResultDto>(JsonOptions, ct), null);
        }

        return (null, await ReadErrorMessageAsync(response, "Could not evaluate answer.", ct));
    }

    // ----- Matching / ranking / interview -----

    public async Task<RecruitmentEvaluationResultDto?> EvaluateAsync(EvaluateCandidatesRequestDto request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/matching/evaluate", request, JsonOptions, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RecruitmentEvaluationResultDto>(JsonOptions, ct);
    }

    public async Task<CandidateRankingDto?> GetRankingAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/ranking/job/{jobId}", ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<CandidateRankingDto>(JsonOptions, ct);
    }

    public async Task<SavedRankingBundleDto?> GetRankingBundleAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/ranking/job/{jobId}/bundle", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<SavedRankingBundleDto>(JsonOptions, ct)
            : null;
    }

    public async Task<(IReadOnlyList<JobApplicationDto>? Applications, string? Error)> ShortlistTopCandidatesAsync(
        Guid jobId,
        int topN,
        CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/ranking/job/{jobId}/shortlist", new ShortlistTopCandidatesRequestDto(topN), JsonOptions, ct);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<IReadOnlyList<JobApplicationDto>>(JsonOptions, ct), null)
            : (null, await ReadErrorMessageAsync(response, "Could not shortlist candidates.", ct));
    }

    public async Task<(byte[] Bytes, string FileName)?> ExportRankingCsvAsync(Guid jobId, CancellationToken ct = default)
    {
        var response = await _http.GetAsync($"api/ranking/job/{jobId}/export", ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"ranking-{jobId:N}.csv";
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return (bytes, fileName);
    }

    public async Task<IReadOnlyList<CandidateEvaluationDto>> GetAllEvaluationsAsync(CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<IReadOnlyList<CandidateEvaluationDto>>("api/matching/evaluations", JsonOptions, ct)
                   ?? Array.Empty<CandidateEvaluationDto>();
        }
        catch (HttpRequestException)
        {
            return Array.Empty<CandidateEvaluationDto>();
        }
    }

    public async Task<IReadOnlyList<InterviewKitDto>> GetInterviewKitsAsync(Guid jobId, CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<IReadOnlyList<InterviewKitDto>>($"api/interview/job/{jobId}", JsonOptions, ct)
        ?? Array.Empty<InterviewKitDto>();

    // ----- Audit -----

    public async Task<IReadOnlyList<AuditEntryDto>> GetAuditAsync(int count = 50, CancellationToken ct = default)
    {
        try
        {
            return await _http.GetFromJsonAsync<IReadOnlyList<AuditEntryDto>>($"api/audit?count={count}", JsonOptions, ct)
                   ?? Array.Empty<AuditEntryDto>();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Audit trail unavailable.");
            return Array.Empty<AuditEntryDto>();
        }
    }

    public async Task<AuditPageDto> SearchAuditAsync(AuditQueryDto query, CancellationToken ct = default)
    {
        var url = $"api/audit/search{BuildAuditQueryString(query, includePaging: true)}";
        return await _http.GetFromJsonAsync<AuditPageDto>(url, JsonOptions, ct)
               ?? new AuditPageDto(Array.Empty<AuditEntryDto>(), 0, 1, query.PageSize, 1, 0);
    }

    public async Task<AuditFacetsDto> GetAuditFacetsAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<AuditFacetsDto>("api/audit/facets", JsonOptions, ct)
        ?? new AuditFacetsDto(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<AuditEntityChipDto>());

    public async Task<IReadOnlyList<AuditEntryDto>> GetAuditTraceAsync(
        string? entityType,
        string? entityId,
        string? actor,
        CancellationToken ct = default)
    {
        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(entityType)) qs.Add($"entityType={Uri.EscapeDataString(entityType.Trim())}");
        if (!string.IsNullOrWhiteSpace(entityId)) qs.Add($"entityId={Uri.EscapeDataString(entityId.Trim())}");
        if (!string.IsNullOrWhiteSpace(actor)) qs.Add($"actor={Uri.EscapeDataString(actor.Trim())}");
        if (qs.Count == 0) return Array.Empty<AuditEntryDto>();

        return await _http.GetFromJsonAsync<IReadOnlyList<AuditEntryDto>>($"api/audit/trace?{string.Join("&", qs)}", JsonOptions, ct)
               ?? Array.Empty<AuditEntryDto>();
    }

    public async Task<(byte[] Bytes, string ContentType, string FileName)?> ExportAuditAsync(
        string format,
        AuditQueryDto query,
        CancellationToken ct = default)
    {
        var qs = BuildAuditQueryString(query, includePaging: false);
        var sep = string.IsNullOrEmpty(qs) ? "?" : "&";
        var url = $"api/audit/export{qs}{sep}format={Uri.EscapeDataString(format)}";
        var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) return null;

        var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var fileName = string.Equals(format, "json", StringComparison.OrdinalIgnoreCase)
            ? "audit-trail.json"
            : "audit-trail.csv";
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return (bytes, contentType, fileName);
    }

    private static string BuildAuditQueryString(AuditQueryDto q, bool includePaging)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(q.Search)) parts.Add($"search={Uri.EscapeDataString(q.Search.Trim())}");
        if (!string.IsNullOrWhiteSpace(q.Action)) parts.Add($"action={Uri.EscapeDataString(q.Action.Trim())}");
        if (!string.IsNullOrWhiteSpace(q.EntityType)) parts.Add($"entityType={Uri.EscapeDataString(q.EntityType.Trim())}");
        if (!string.IsNullOrWhiteSpace(q.EntityId)) parts.Add($"entityId={Uri.EscapeDataString(q.EntityId.Trim())}");
        if (!string.IsNullOrWhiteSpace(q.Actor)) parts.Add($"actor={Uri.EscapeDataString(q.Actor.Trim())}");
        if (q.FromUtc is { } from) parts.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
        if (q.ToUtc is { } to) parts.Add($"toUtc={Uri.EscapeDataString(to.ToString("O"))}");
        if (q.FailuresOnly) parts.Add("failuresOnly=true");
        if (includePaging)
        {
            parts.Add($"page={Math.Max(1, q.Page)}");
            parts.Add($"pageSize={Math.Clamp(q.PageSize, 1, 200)}");
        }

        return parts.Count > 0 ? "?" + string.Join("&", parts) : string.Empty;
    }

    private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response, string fallback, CancellationToken ct)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<MessageResponse>(JsonOptions, ct);
            if (!string.IsNullOrWhiteSpace(problem?.Message))
            {
                return problem.Message;
            }
        }
        catch
        {
        }

        return fallback;
    }

    private record MessageResponse(string Message);
}
