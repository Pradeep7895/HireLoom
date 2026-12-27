namespace Recruitment.Domain.Entities;

/// <summary>One academic qualification parsed out of a candidate's resume.</summary>
public class Education
{
    public string Institution { get; init; } = string.Empty;
    public string Degree { get; init; } = string.Empty;
    public string? FieldOfStudy { get; init; }
    public int? GraduationYear { get; init; }
}
