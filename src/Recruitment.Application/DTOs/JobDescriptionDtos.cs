namespace Recruitment.Application.DTOs;

/// <summary>Request to register a job description.</summary>
public record CreateJobDescriptionDto
{
    public string Title { get; init; } = string.Empty;
    public string? Department { get; init; }
    public string RawText { get; init; } = string.Empty;
    public double MinYearsExperience { get; init; }
    public List<string> RequiredSkills { get; init; } = new();
    public List<string> PreferredSkills { get; init; } = new();
}

public record UpdateJobDescriptionDto
{
    public string Title { get; init; } = string.Empty;
    public string? Department { get; init; }
    public string RawText { get; init; } = string.Empty;
    public double MinYearsExperience { get; init; }
    public List<string> RequiredSkills { get; init; } = new();
    public List<string> PreferredSkills { get; init; } = new();
}

public record SetJobStatusRequestDto(bool IsOpen);

public record JobDescriptionStatsDto(
    Guid JobId,
    int ApplicantCount,
    int SavedCount,
    bool IsRanked,
    double? TopScore);

public record GenerateJobDescriptionRequestDto(string Prompt);

public record GenerateJobDescriptionResponseDto(
    string Title,
    string? Department,
    double MinYearsExperience,
    List<string> RequiredSkills,
    List<string> PreferredSkills,
    string RawText,
    bool UsedAiFallback = false);

public record JobDescriptionDto(
    Guid Id,
    string Title,
    string? Department,
    double MinYearsExperience,
    IReadOnlyList<string> RequiredSkills,
    IReadOnlyList<string> PreferredSkills)
{
    public bool IsOpen { get; init; } = true;
    public string RawText { get; init; } = string.Empty;
}
