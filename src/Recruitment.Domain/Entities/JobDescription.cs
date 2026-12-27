using Recruitment.Domain.Common;

namespace Recruitment.Domain.Entities;

/// <summary>
/// Describes an open role that candidates are scored against.
/// </summary>
public class JobDescription : Entity
{
    private readonly List<Skill> _requiredSkills = new();
    private readonly List<Skill> _preferredSkills = new();

    public string Title { get; private set; }
    public string? Department { get; private set; }
    public string RawText { get; private set; }
    public double MinYearsExperience { get; private set; }
    public string BlobPath { get; private set; } = string.Empty;
    public bool IsOpen { get; private set; } = true;

    public IReadOnlyCollection<Skill> RequiredSkills => _requiredSkills;
    public IReadOnlyCollection<Skill> PreferredSkills => _preferredSkills;

    public JobDescription(string title, string rawText, string? department = null, double minYearsExperience = 0)
    {
        Title = string.IsNullOrWhiteSpace(title)
            ? throw new DomainException("Job description must have a title.")
            : title.Trim();
        RawText = rawText ?? string.Empty;
        Department = department;
        MinYearsExperience = minYearsExperience < 0 ? 0 : minYearsExperience;
    }

    private JobDescription()
    {
        Title = string.Empty;
        RawText = string.Empty;
    }

    public void SetBlobPath(string path) => BlobPath = path;

    public void SetOpen(bool isOpen) => IsOpen = isOpen;

    public void UpdateDetails(
        string title,
        string rawText,
        string? department,
        double minYearsExperience,
        IEnumerable<string> requiredSkills,
        IEnumerable<string> preferredSkills)
    {
        Title = string.IsNullOrWhiteSpace(title)
            ? throw new DomainException("Job description must have a title.")
            : title.Trim();
        RawText = rawText ?? string.Empty;
        Department = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        MinYearsExperience = minYearsExperience < 0 ? 0 : minYearsExperience;

        _requiredSkills.Clear();
        foreach (var s in requiredSkills.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            AddRequiredSkill(new Skill(s.Trim()));
        }

        _preferredSkills.Clear();
        foreach (var s in preferredSkills.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            AddPreferredSkill(new Skill(s.Trim()));
        }
    }

    public void AddPreferredSkill(Skill skill)
    {
        if (_preferredSkills.All(s => s.NormalizedName != skill.NormalizedName))
        {
            _preferredSkills.Add(skill);
        }
    }

    public void AddRequiredSkill(Skill skill)
    {
        if (_requiredSkills.All(s => s.NormalizedName != skill.NormalizedName))
        {
            _requiredSkills.Add(skill);
        }
    }
}
