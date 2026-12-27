using Recruitment.Domain.Common;
using Recruitment.Domain.Enums;

namespace Recruitment.Domain.Entities;

/// <summary>External profile and portfolio links for a candidate.</summary>
public sealed record SocialLinks(
    string? GitHubUrl = null,
    string? LinkedInUrl = null,
    string? PortfolioUrl = null);

/// <summary>Candidate job-search preferences displayed on the profile and recruiter drawer.</summary>
public sealed record JobPreferences(
    WorkMode? PreferredWorkMode = null,
    string? TargetRoles = null,
    string? PreferredLocations = null,
    string? NoticePeriod = null,
    string? ExpectedSalaryRange = null,
    bool OpenToWork = false);

/// <summary>
/// A person under consideration for one or more roles. This is the aggregate root for
/// the structured profile parsed from a resume or edited inline by the candidate.
/// </summary>
public class Candidate : Entity
{
    private readonly List<Skill> _skills = new();
    private readonly List<Experience> _experiences = new();
    private readonly List<Education> _education = new();
    private readonly List<Certification> _certifications = new();

    public string FullName { get; private set; }
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public string? Location { get; private set; }
    public string? Headline { get; private set; }
    public double TotalYearsExperience { get; private set; }
    public SocialLinks SocialLinks { get; private set; } = new();
    public JobPreferences JobPreferences { get; private set; } = new();

    public IReadOnlyCollection<Skill> Skills => _skills;
    public IReadOnlyCollection<Experience> Experiences => _experiences;
    public IReadOnlyCollection<Education> Education => _education;
    public IReadOnlyCollection<Certification> Certifications => _certifications;

    public Candidate(string fullName, string? email = null, string? phone = null, string? location = null, string? headline = null)
    {
        FullName = string.IsNullOrWhiteSpace(fullName)
            ? throw new DomainException("Candidate must have a name.")
            : fullName.Trim();
        Email = email;
        Phone = phone;
        Location = location;
        Headline = headline;
    }

    private Candidate() => FullName = string.Empty;

    public void UpdateProfile(string fullName, string? email, string? phone, string? location, string? headline, double? totalYearsExperience = null)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new DomainException("Candidate must have a name.");
        }

        FullName = fullName.Trim();
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        Location = string.IsNullOrWhiteSpace(location) ? null : location.Trim();
        Headline = string.IsNullOrWhiteSpace(headline) ? null : headline.Trim();

        if (totalYearsExperience is { } yrs)
        {
            TotalYearsExperience = Math.Max(0, yrs);
        }
    }

    public void SetSocialLinks(SocialLinks? links)
    {
        SocialLinks = links is null
            ? new SocialLinks()
            : new SocialLinks(
                ValidateHttpUrl(links.GitHubUrl, "GitHub URL"),
                ValidateHttpUrl(links.LinkedInUrl, "LinkedIn URL"),
                ValidateHttpUrl(links.PortfolioUrl, "Portfolio URL"));
    }

    public void SetJobPreferences(JobPreferences? preferences)
    {
        JobPreferences = preferences is null
            ? new JobPreferences()
            : new JobPreferences(
                preferences.PreferredWorkMode,
                Clean(preferences.TargetRoles),
                Clean(preferences.PreferredLocations),
                Clean(preferences.NoticePeriod),
                Clean(preferences.ExpectedSalaryRange),
                preferences.OpenToWork);
    }

    public void UpdateContact(string? email, string? phone, string? location)
    {
        Email = email;
        Phone = phone;
        Location = location;
    }

    public void ReplaceSkills(IEnumerable<Skill> skills)
    {
        _skills.Clear();
        foreach (var s in skills)
        {
            AddSkill(s);
        }
    }

    public void ReplaceExperiences(IEnumerable<Experience> experiences, bool recalcTotalYears = false)
    {
        _experiences.Clear();
        _experiences.AddRange(experiences);
        if (recalcTotalYears && _experiences.Count > 0)
        {
            TotalYearsExperience = _experiences.Sum(e => Math.Max(0, e.Years));
        }
    }

    public void ReplaceEducation(IEnumerable<Education> education)
    {
        _education.Clear();
        _education.AddRange(education);
    }

    public void ReplaceCertifications(IEnumerable<Certification> certifications)
    {
        _certifications.Clear();
        _certifications.AddRange(certifications);
    }

    public void AddEducation(Education education) => _education.Add(education);

    public void AddCertification(Certification certification) => _certifications.Add(certification);

    public void SetTotalYearsExperience(double years)
    {
        if (years > TotalYearsExperience)
        {
            TotalYearsExperience = years;
        }
    }

    public void AddExperience(Experience experience)
    {
        _experiences.Add(experience);
        TotalYearsExperience = _experiences.Sum(e => e.Years);
    }

    public void AddSkill(Skill skill)
    {
        if (_skills.Any(s => s.NormalizedName == skill.NormalizedName))
        {
            return;
        }

        _skills.Add(skill);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ValidateHttpUrl(string? url, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainException($"{fieldName} must be a valid http:// or https:// URL.");
        }

        return uri.ToString();
    }
}
