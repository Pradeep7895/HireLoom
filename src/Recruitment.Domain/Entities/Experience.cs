namespace Recruitment.Domain.Entities;

/// <summary>One prior job entry parsed out of a candidate's resume.</summary>
public class Experience
{
    public string Company { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public double Years { get; init; }
    public string? Description { get; init; }
}
