using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.DTOs;

namespace Recruitment.Application.Services;

/// <summary>Generates structured Job Description drafts from a short recruiter prompt.</summary>
public interface IJobDescriptionGenerator
{
    Task<GenerateJobDescriptionResponseDto> GenerateAsync(string prompt, CancellationToken ct = default);
}

public class JobDescriptionGenerator : IJobDescriptionGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] KnownSkills =
    {
        "C#", ".NET", "ASP.NET Core", "SQL", "PostgreSQL", "SQLite", "Azure", "AWS", "GCP",
        "Docker", "Kubernetes", "React", "TypeScript", "JavaScript", "Angular", "Python",
        "Java", "Node.js", "GraphQL", "REST API", "Microservices", "CI/CD", "Git", "Redis",
        "Kafka", "Terraform", "Semantic Kernel", "OpenAI", "Machine Learning", "Entity Framework"
    };

    private readonly ITextGenerationService _llm;
    private readonly ILogger<JobDescriptionGenerator> _logger;

    public JobDescriptionGenerator(ITextGenerationService llm, ILogger<JobDescriptionGenerator> logger)
    {
        _llm = llm;
        _logger = logger;
    }

    public async Task<GenerateJobDescriptionResponseDto> GenerateAsync(string prompt, CancellationToken ct = default)
    {
        var trimmed = prompt?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("A prompt describing the role is required.", nameof(prompt));
        }

        if (_llm.IsLive)
        {
            try
            {
                const string systemPrompt = """
                    You are an expert technical recruiter. Generate a crisp, structured job description from the user's short prompt.
                    Respond ONLY with valid JSON (no markdown fences, no commentary) matching this schema:
                    {
                      "title": "string",
                      "department": "string",
                      "minYearsExperience": number,
                      "requiredSkills": ["string"],
                      "preferredSkills": ["string"],
                      "rawText": "Full structured job description with Summary, Responsibilities, Requirements, and Nice-to-Haves sections."
                    }
                    """;

                var raw = await _llm.CompleteAsync(systemPrompt, trimmed, ct);
                var parsed = TryParseResponse(raw);
                if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Title) && !string.IsNullOrWhiteSpace(parsed.RawText))
                {
                    return parsed with { UsedAiFallback = false };
                }

                _logger.LogWarning("AI JD generator returned unparseable JSON; using deterministic fallback.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AI JD generator failed; using deterministic fallback.");
            }
        }

        return BuildFallback(trimmed);
    }

    internal static GenerateJobDescriptionResponseDto? TryParseResponse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw.Trim();
        var fenceMatch = Regex.Match(cleaned, @"```(?:json)?\s*([\s\S]*?)```", RegexOptions.IgnoreCase);
        if (fenceMatch.Success)
        {
            cleaned = fenceMatch.Groups[1].Value.Trim();
        }
        else
        {
            var start = cleaned.IndexOf('{');
            var end = cleaned.LastIndexOf('}');
            if (start >= 0 && end > start)
            {
                cleaned = cleaned[start..(end + 1)];
            }
        }

        try
        {
            return JsonSerializer.Deserialize<GenerateJobDescriptionResponseDto>(cleaned, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static GenerateJobDescriptionResponseDto BuildFallback(string prompt)
    {
        var yrsMatch = Regex.Match(prompt, @"(\d+(?:\.\d+)?)\s*\+?\s*(?:years?|yrs?)", RegexOptions.IgnoreCase);
        var minYears = yrsMatch.Success && double.TryParse(yrsMatch.Groups[1].Value, out var parsedYrs) ? parsedYrs : 3;

        var matchedSkills = KnownSkills
            .Where(s => prompt.Contains(s, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (matchedSkills.Count == 0)
        {
            matchedSkills.AddRange(new[] { "Communication", "Problem Solving" });
        }

        var required = matchedSkills.Take(5).ToList();
        var preferred = matchedSkills.Skip(5).Take(4).ToList();
        if (preferred.Count == 0)
        {
            preferred.Add("CI/CD");
            preferred.Add("Cloud Architecture");
        }

        var title = prompt.Split(new[] { ',', '.', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        if (title.Length > 60) title = title[..60].Trim();
        if (string.IsNullOrWhiteSpace(title)) title = "Software Engineer";

        var rawText = $"""
            Role Summary
            We are looking for a motivated {title} to join our Engineering team and help build reliable, scalable solutions.

            Responsibilities
            - Design, build, and maintain production-grade systems and APIs.
            - Collaborate with product, design, and engineering peers across the delivery lifecycle.
            - Write clean, testable code and participate in code reviews and technical design.

            Required Qualifications
            - {minYears:0.#}+ years of relevant industry experience.
            - Hands-on proficiency with: {string.Join(", ", required)}.

            Preferred Qualifications
            - Experience with: {string.Join(", ", preferred)}.
            """;

        return new GenerateJobDescriptionResponseDto(
            title,
            "Engineering",
            minYears,
            required,
            preferred,
            rawText,
            UsedAiFallback: true);
    }
}
