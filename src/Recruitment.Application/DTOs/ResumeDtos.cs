using Recruitment.Domain.Enums;

namespace Recruitment.Application.DTOs;

/// <summary>Structured output of the Resume Parser Agent (Extract step).</summary>
public record ParsedResumeDto
{
    public string FullName { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Location { get; init; }
    public double TotalYearsExperience { get; init; }
    public List<ParsedSkillDto> Skills { get; init; } = new();
    public List<ParsedExperienceDto> Experiences { get; init; } = new();
    public List<ParsedEducationDto> Education { get; init; } = new();
    public List<ParsedCertificationDto> Certifications { get; init; } = new();
}

public record ParsedSkillDto(string Name, SkillCategory Category = SkillCategory.Technical, int? YearsOfExperience = null);

public record ParsedExperienceDto(string Company, string Role, double Years, string? Description = null);

public record ParsedEducationDto(string Institution, string Degree, string? FieldOfStudy = null, int? GraduationYear = null);

public record ParsedCertificationDto(string Name, string? Issuer = null, int? Year = null);

/// <summary>Returned to the caller after a resume upload.</summary>
public record ResumeUploadResultDto(Guid ResumeId, Guid CandidateId, string CandidateName, ResumeStatus Status);

/// <summary>A version entry for a candidate's uploaded resumes.</summary>
public record ResumeVersionDto(
    Guid Id,
    string FileName,
    ResumeStatus Status,
    bool IsActive,
    DateTimeOffset CreatedAtUtc);

public record CandidateSkillDto(
    string Name,
    SkillCategory Category,
    int? YearsOfExperience,
    SkillProficiency Proficiency = SkillProficiency.Intermediate);

public record CandidateExperienceDto(string Company, string Role, double Years, string? Description);

public record CandidateEducationDto(string Institution, string Degree, string? FieldOfStudy, int? GraduationYear);

public record CandidateCertificationDto(string Name, string? Issuer, int? Year);

public record ProfileCompletenessItemDto(string Label, int Weight, bool Completed, string ActionUrl);

public record ProfileCompletenessDto(int Score, IReadOnlyList<ProfileCompletenessItemDto> Items);

/// <summary>
/// Request payload for inline candidate profile editing (PUT /api/candidate/me).
/// </summary>
public record UpdateCandidateProfileDto
{
    public string FullName { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Location { get; init; }
    public string? Headline { get; init; }
    public double TotalYearsExperience { get; init; }
    public List<CandidateSkillDto> Skills { get; init; } = new();
    public List<CandidateExperienceDto> Experiences { get; init; } = new();
    public List<CandidateEducationDto> Education { get; init; } = new();
    public List<CandidateCertificationDto> Certifications { get; init; } = new();
    public SocialLinksDto? SocialLinks { get; init; }
    public JobPreferencesDto? JobPreferences { get; init; }
}

/// <summary>
/// Rich candidate profile for both the candidate portal and recruiter detail drawer.
/// Retains flat <see cref="Skills"/> for backwards compatibility.
/// </summary>
public record CandidateDto(
    Guid Id,
    string FullName,
    string? Email,
    string? Location,
    double TotalYearsExperience,
    IReadOnlyList<string> Skills)
{
    public string? Phone { get; init; }
    public string? Headline { get; init; }
    public IReadOnlyList<CandidateSkillDto> SkillDetails { get; init; } = Array.Empty<CandidateSkillDto>();
    public IReadOnlyList<CandidateExperienceDto> Experiences { get; init; } = Array.Empty<CandidateExperienceDto>();
    public IReadOnlyList<CandidateEducationDto> Education { get; init; } = Array.Empty<CandidateEducationDto>();
    public IReadOnlyList<CandidateCertificationDto> Certifications { get; init; } = Array.Empty<CandidateCertificationDto>();
    public Guid? LatestResumeId { get; init; }
    public string? LatestResumeFileName { get; init; }
    public ProfileCompletenessDto? Completeness { get; init; }
    public SocialLinksDto SocialLinks { get; init; } = new();
    public JobPreferencesDto JobPreferences { get; init; } = new();
}

/// <summary>Real-time match preview for a candidate browsing open roles.</summary>
public record JobMatchPreviewDto
{
    public JobDescriptionDto Job { get; init; } = null!;
    public bool HasProfile { get; init; }
    public double? FitScore { get; init; }
    public RecommendationLevel? Recommendation { get; init; }
    public IReadOnlyList<string> MatchedSkills { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> MissingRequiredSkills { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> MissingPreferredSkills { get; init; } = Array.Empty<string>();
    public bool HasApplied { get; init; }
    public ApplicationStatus? ApplicationStatus { get; init; }
    public bool IsSaved { get; init; }
}
