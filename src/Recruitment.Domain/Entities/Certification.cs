namespace Recruitment.Domain.Entities;

/// <summary>One professional certification parsed out of a candidate's resume.</summary>
public class Certification
{
    public string Name { get; init; } = string.Empty;
    public string? Issuer { get; init; }
    public int? Year { get; init; }
}
