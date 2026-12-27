using Recruitment.Application.DTOs;

namespace Recruitment.Web.Models;

public class DashboardViewModel
{
    public IReadOnlyList<CandidateDto> Candidates { get; set; } = Array.Empty<CandidateDto>();
    public IReadOnlyList<JobDescriptionDto> Jobs { get; set; } = Array.Empty<JobDescriptionDto>();
    public IReadOnlyList<JobApplicationDto> Applications { get; set; } = Array.Empty<JobApplicationDto>();
    public IReadOnlyList<CandidateEvaluationDto> Evaluations { get; set; } = Array.Empty<CandidateEvaluationDto>();
    public IReadOnlyList<ResumeLibraryItemDto> Resumes { get; set; } = Array.Empty<ResumeLibraryItemDto>();
    public IReadOnlyList<AuditEntryDto> RecentActivity { get; set; } = Array.Empty<AuditEntryDto>();
    public bool ApiReachable { get; set; }
    public string? Error { get; set; }
}

public class CandidateListViewModel
{
    public IReadOnlyList<CandidateDto> Candidates { get; set; } = Array.Empty<CandidateDto>();
    public IReadOnlyList<JobDescriptionDto> Jobs { get; set; } = Array.Empty<JobDescriptionDto>();
    public IReadOnlyList<RecruiterCandidateReviewDto> Reviews { get; set; } = Array.Empty<RecruiterCandidateReviewDto>();
}

public class JobDescriptionListViewModel
{
    public IReadOnlyList<JobDescriptionDto> Jobs { get; set; } = Array.Empty<JobDescriptionDto>();
    public Dictionary<Guid, JobDescriptionStatsDto> Stats { get; set; } = new();
}

public class ApplicationPipelineViewModel
{
    public IReadOnlyList<JobApplicationDto> Applications { get; set; } = Array.Empty<JobApplicationDto>();
    public IReadOnlyList<JobDescriptionDto> Jobs { get; set; } = Array.Empty<JobDescriptionDto>();
    public IReadOnlyList<CandidateDto> Candidates { get; set; } = Array.Empty<CandidateDto>();
    public IReadOnlyList<RecruiterCandidateReviewDto> Reviews { get; set; } = Array.Empty<RecruiterCandidateReviewDto>();
    public Guid? SelectedJobId { get; set; }
}

public class RankingViewModel
{
    public IReadOnlyList<JobDescriptionDto> Jobs { get; set; } = Array.Empty<JobDescriptionDto>();
    public Guid? SelectedJobId { get; set; }
    public bool AppliedOnly { get; set; }
    public bool LoadedFromSaved { get; set; }
    public RecruitmentEvaluationResultDto? Result { get; set; }
}

public class AuditExplorerViewModel
{
    public AuditQueryDto Query { get; set; } = new();
    public AuditPageDto Page { get; set; } = new(Array.Empty<AuditEntryDto>(), 0, 1, 50, 1, 0);
    public AuditPageDto ErrorsPage { get; set; } = new(Array.Empty<AuditEntryDto>(), 0, 1, 50, 1, 0);
    public AuditFacetsDto Facets { get; set; } = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<AuditEntityChipDto>());
    public string DateRange { get; set; } = "all";
    public string ActiveTab { get; set; } = "explorer";
}

public class EntityTraceViewModel
{
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Actor { get; set; }
    public IReadOnlyList<AuditEntryDto> Events { get; set; } = Array.Empty<AuditEntryDto>();
    public AuditFacetsDto Facets { get; set; } = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<AuditEntityChipDto>());
}

public class AdminUsersViewModel
{
    public string Search { get; set; } = string.Empty;
    public string ActiveTab { get; set; } = "all";
    public IReadOnlyList<AdminUserSummaryDto> AllUsers { get; set; } = Array.Empty<AdminUserSummaryDto>();
    public IReadOnlyList<AdminUserSummaryDto> Users { get; set; } = Array.Empty<AdminUserSummaryDto>();
    public IReadOnlyList<AuditEntryDto> SecurityEvents { get; set; } = Array.Empty<AuditEntryDto>();
}
