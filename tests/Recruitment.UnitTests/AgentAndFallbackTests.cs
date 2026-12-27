using Microsoft.Extensions.Logging.Abstractions;
using Recruitment.Application.Abstractions.AI;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;
using Recruitment.Domain.Enums;
using Recruitment.Domain.ValueObjects;
using Recruitment.Infrastructure.Agents;
using Xunit;

namespace Recruitment.UnitTests;

public class AgentAndFallbackTests
{
    private sealed class StubLlm : ITextGenerationService
    {
        private readonly Func<string, string, string> _handler;
        public bool IsLive { get; }

        public StubLlm(bool isLive, Func<string, string, string> handler)
        {
            IsLive = isLive;
            _handler = handler;
        }

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
            => Task.FromResult(_handler(systemPrompt, userPrompt));
    }

    [Fact]
    public void AgentJson_ParsesMarkdownFencedJsonWithStringEnums()
    {
        var raw = "Here you go:\n```json\n{\"fullName\":\"Jane\",\"skills\":[{\"name\":\"C#\",\"category\":\"Technical\"}]}\n```";
        var parsed = AgentJson.TryDeserialize<ParsedResumeDto>(raw);

        Assert.NotNull(parsed);
        Assert.Equal("Jane", parsed!.FullName);
        Assert.Equal(SkillCategory.Technical, parsed.Skills[0].Category);
    }

    [Fact]
    public async Task ResumeParserAgent_ValidJson_DoesNotMarkFallback()
    {
        var tracker = new AiFallbackTracker();
        var llm = new StubLlm(true, (_, _) =>
            """{"fullName":"Maya","email":"maya@x.com","location":"Austin","totalYearsExperience":6,"skills":[{"name":"C#","category":"Technical"}]}""");
        var agent = new ResumeParserAgent(llm, tracker, NullLogger<ResumeParserAgent>.Instance);

        var result = await agent.ParseAsync("Maya resume");

        Assert.Equal("Maya", result.FullName);
        Assert.Equal("Austin", result.Location);
        Assert.False(tracker.AnyFallbackUsed);
    }

    [Fact]
    public async Task ResumeParserAgent_InvalidJson_MarksFallbackAndExtractsHeuristically()
    {
        var tracker = new AiFallbackTracker();
        var llm = new StubLlm(true, (_, _) => "not valid json");
        var agent = new ResumeParserAgent(llm, tracker, NullLogger<ResumeParserAgent>.Instance);

        var result = await agent.ParseAsync("Arjun Mehta\narjun@example.com\n5 years experience\nSkills: C#, SQL");

        Assert.True(tracker.AnyFallbackUsed);
        Assert.Contains(nameof(ResumeParserAgent), tracker.FallbackAgents);
        Assert.Equal("arjun@example.com", result.Email);
        Assert.Equal(5, result.TotalYearsExperience);
    }

    [Fact]
    public async Task InterviewAgent_TruncatedJson_MarksFallbackAndReturnsTemplateQuestions()
    {
        var tracker = new AiFallbackTracker();
        var llm = new StubLlm(true, (_, _) => "[{\"text\":\"cut off");
        var agent = new InterviewAgent(llm, tracker, NullLogger<InterviewAgent>.Instance);

        var candidate = new Candidate("Alice");
        candidate.AddSkill(new Skill("C#"));
        var job = new JobDescription("Dev", "Build APIs");
        job.AddRequiredSkill(new Skill("C#"));
        var eval = new CandidateEvaluation(candidate.Id, candidate.FullName, job.Id, new FitScore(80));

        var kit = await agent.GenerateAsync(candidate, job, eval);

        Assert.True(tracker.AnyFallbackUsed);
        Assert.Contains(nameof(InterviewAgent), tracker.FallbackAgents);
        Assert.True(kit.Questions.Count >= 3);
    }

    [Fact]
    public async Task JobMatchingAgent_LiveJson_UsesNarrativeWithoutFallback()
    {
        var tracker = new AiFallbackTracker();
        var llm = new StubLlm(true, (_, _) => """{"summary":"Great backend fit.","reasoning":"Matches C#."}""");
        var agent = new JobMatchingAgent(llm, tracker, NullLogger<JobMatchingAgent>.Instance);

        var candidate = new Candidate("Alice");
        candidate.AddSkill(new Skill("C#"));
        var job = new JobDescription("Dev", "Build APIs");
        job.AddRequiredSkill(new Skill("C#"));

        var eval = await agent.EvaluateAsync(candidate, job, Array.Empty<Citation>());

        Assert.Equal("Great backend fit.", eval.Summary);
        Assert.False(tracker.AnyFallbackUsed);
    }

    [Fact]
    public async Task ReviewerAgent_FlagsShortlistWithNoMatchedSkills()
    {
        var reviewer = new ReviewerAgent(NullLogger<ReviewerAgent>.Instance);
        var job = new JobDescription("Dev", "Build APIs");
        var eval = new CandidateEvaluation(Guid.NewGuid(), "Ghost", job.Id, new FitScore(90));
        eval.SetNarrative("Looks great.", "No proof.");

        var result = await reviewer.ReviewEvaluationAsync(eval, job);

        Assert.False(result.Approved);
        Assert.Contains("no matched skills", result.Notes, StringComparison.OrdinalIgnoreCase);
    }
}
